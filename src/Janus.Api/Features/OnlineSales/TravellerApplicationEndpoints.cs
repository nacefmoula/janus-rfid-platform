using System.Security.Claims;
using Janus.Api.Configuration;
using Janus.Api.Features.OnlineSales.Payments;
using Janus.Api.Features.OnlineSales.Photos;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.OnlineSales;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales;

/// <summary>Services des routes d'un dossier, liés en une fois par <c>[AsParameters]</c>.</summary>
internal readonly record struct ApplicationServices(
    JanusDbContext Db, IConfiguration Configuration, OnlineSalesSettings Settings, FileProtector Protector, TimeProvider TimeProvider, ServiceDayClock Clock, ClaimsPrincipal User);

/// <summary>
/// Dossier d'abonnement du voyageur connecté (ADR-018). Le client vient du compte, jamais de la demande : il n'existe aucun numéro de
/// dossier dans ces adresses, donc aucun dossier d'un autre à deviner.
/// </summary>
public static class TravellerApplicationEndpoints
{
    /// <summary>Version du texte de consentement montré par le site.</summary>
    public const string ConsentVersion = "CONSENT-2026-12";
    private const int GuardianNameMaxLength = JanusSchemaLimits.HolderNameMaxLength * 2;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapTravellerApplicationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/traveller/application").RequireAuthorization(AccountPermissions.TravellerSelf).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("/", CurrentAsync);
        group.MapPut("/", SaveAsync);
        group.MapGet("/photo", PhotoAsync);
        group.MapPut("/photo", UploadPhotoAsync).WithMetadata(new RequestSizeLimitAttribute(ImageRewriter.MaxUploadBytes));
        group.MapPost("/proofs", UploadProofAsync).WithMetadata(new RequestSizeLimitAttribute(ImageRewriter.MaxUploadBytes));
        group.MapPost("/proofs/{proofId:long}/removal", RemoveProofAsync);
        group.MapPost("/submission", SubmitAsync);
        group.MapPost("/cancellation", CancelAsync);
        group.MapPost("/payment", StartPaymentAsync);
        group.MapPost("/payment/check", CheckPaymentAsync);
        return endpoints;
    }

    private static async Task<IResult> CurrentAsync([AsParameters] ApplicationServices services, CancellationToken cancellationToken)
    {
        if (await HolderOfAsync(services, cancellationToken) is not { } holder)
            return NoHolder();
        var application = await LatestAsync(services.Db, holder.Id, cancellationToken);
        return application is null ? Results.NoContent() : Results.Ok(await ViewAsync(services, application, cancellationToken));
    }

    private static async Task<IResult> SaveAsync(ApplicationRequest? request, [AsParameters] ApplicationServices services, CancellationToken cancellationToken)
    {
        if (await HolderOfAsync(services, cancellationToken) is not { } holder)
            return NoHolder();
        var db = services.Db;
        if (await SignUpEndpoints.SellerAsync(db, services.Settings, cancellationToken) is not { } organization || organization.Id != holder.OrganizationId)
            return SignUpEndpoints.Closed();
        if (request is null || request.RequestId == Guid.Empty)
            return Invalid("invalid_request_id", "A client-generated requestId (UUID) is required.");
        if (!request.Consent)
            return Invalid("consent_required", "The traveller must accept the use of the photo and documents.");
        if (!ShortText.TryRead(request.GuardianName, GuardianNameMaxLength, out var guardian))
            return Invalid("invalid_guardian", $"guardianName has at most {GuardianNameMaxLength} characters.");
        var now = services.TimeProvider.GetUtcNow();
        var today = services.Clock.ServiceDayOf(now);
        var catalog = await OnlineCatalog.ReadAsync(db, organization.Id, today, cancellationToken);
        var product = catalog?.Products.FirstOrDefault(p => p.Code == NetworkCodes.Normalize(request.ProductCode));
        var profile = catalog?.Profiles.FirstOrDefault(p => p.Code == NetworkCodes.Normalize(request.ProfileCode));
        if (product is null || profile is null || catalog!.PriceOf(product.Id, profile.Id) is null)
            return Invalid("not_sold", "This subscription is not sold online at this fare.");
        if (request.FirstServiceDay is not { } first || !SaleRules.IsStartAllowed(today, first))
            return Invalid("invalid_first_day", $"firstServiceDay must be from today to {SaleRules.MaxStartDelayDays} days later.");

        return await OnlineTransaction.RunAsync(db, services.Configuration, async () =>
        {
            // La fiche est verrouillée : deux dossiers ne s'ouvrent pas en même temps.
            await HolderLock(db, holder, cancellationToken);
            var current = await LockCurrentAsync(db, holder.Id, cancellationToken);
            if (current is not null && !ApplicationStatuses.IsEditable(current.Status))
                return NotEditable();
            if (current is null)
            {
                current = new SubscriptionApplication
                {
                    OrganizationId = organization.Id, HolderId = holder.Id, RequestId = request.RequestId, ProductId = product.Id, ProfileId = profile.Id, RequestedFirstDay = first,
                    GuardianName = guardian, Status = ApplicationStatuses.Draft, CreatedAt = now
                };
                db.SubscriptionApplications.Add(current);
                await db.SaveChangesAsync(cancellationToken);
                ApplicationStore.Log(db, current, ApplicationEventTypes.Created, ActorOf(services.User), now, ConsentVersion);
            }
            else
            {
                // Un autre tarif demande d'autres documents : les précédents n'ont plus de raison d'être gardés.
                if (current.ProfileId != profile.Id)
                    await ApplicationStore.EraseFilesAsync(db, current.Id, now, cancellationToken, ApplicationFileKinds.Proof);
                (current.ProductId, current.ProfileId, current.RequestedFirstDay, current.GuardianName) = (product.Id, profile.Id, first, guardian);
                ApplicationStore.Log(db, current, ApplicationEventTypes.Changed, ActorOf(services.User), now);
            }
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(await ViewAsync(services, current, cancellationToken));
        }, cancellationToken);
    }

    private static async Task<IResult> UploadPhotoAsync(HttpContext http, IPhotoAnalyzer analyzer, ImageGate gate, [AsParameters] ApplicationServices services, CancellationToken cancellationToken)
    {
        if (await HolderOfAsync(services, cancellationToken) is not { } holder)
            return NoHolder();
        var db = services.Db;
        var now = services.TimeProvider.GetUtcNow();
        // Ces refus viennent avant l'analyse, qui coûte cher.
        if (await LatestAsync(db, holder.Id, cancellationToken) is not { } known || !ApplicationStatuses.IsEditable(known.Status))
            return NotEditable();
        if (await ApplicationStore.PhotosTriedAsync(db, holder.Id, now, cancellationToken) >= ApplicationRules.MaxPhotosPerDay)
            return TooManyPhotos();
        if (await gate.RunAsync(http, async content => content is null ? null : await analyzer.AnalyzeAsync(content, cancellationToken), cancellationToken) is not { } photo)
            return NotAnImage();

        return await OnlineTransaction.RunAsync(db, services.Configuration, async () =>
        {
            var application = (await ApplicationStore.LockAsync(db, known.Id, cancellationToken))!;
            if (!ApplicationStatuses.IsEditable(application.Status))
                return NotEditable();
            // Compté de nouveau sous le verrou : dix envois partis ensemble ne passent pas tous.
            if (await ApplicationStore.PhotosTriedAsync(db, holder.Id, now, cancellationToken) >= ApplicationRules.MaxPhotosPerDay)
                return TooManyPhotos();
            // Une photo refusée ne remplace pas la bonne photo d'avant, et son image n'est pas gardée.
            if (photo.Jpeg is not null)
                await ApplicationStore.EraseFilesAsync(db, application.Id, now, cancellationToken, ApplicationFileKinds.Photo);
            db.ApplicationFiles.Add(new ApplicationFile
            {
                OrganizationId = application.OrganizationId, ApplicationId = application.Id, Kind = ApplicationFileKinds.Photo,
                Content = photo.Jpeg is null ? null : services.Protector.Protect(photo.Jpeg, application.Id), ErasedAt = photo.Jpeg is null ? now : null,
                Verdict = photo.Assessment.Verdict, Issues = string.Join(',', photo.Assessment.Issues), CreatedAt = now
            });
            ApplicationStore.Log(db, application, ApplicationEventTypes.PhotoChecked, ApplicationRules.AutomaticActor, now, string.Join(',', [photo.Assessment.Verdict, .. photo.Assessment.Issues]));
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new PhotoUploadResult(photo.Assessment.Verdict, photo.Assessment.Issues, await ViewAsync(services, application, cancellationToken)));
        }, cancellationToken);
    }

    private static async Task<IResult> UploadProofAsync(string? documentType, HttpContext http, ImageGate gate, [AsParameters] ApplicationServices services, CancellationToken cancellationToken)
    {
        if (await HolderOfAsync(services, cancellationToken) is not { } holder)
            return NoHolder();
        var db = services.Db;
        if (await LatestAsync(db, holder.Id, cancellationToken) is not { } known || !ApplicationStatuses.IsEditable(known.Status))
            return NotEditable();
        var nature = await db.Profiles.Where(p => p.Id == known.ProfileId).Select(p => p.Nature).SingleAsync(cancellationToken);
        if (documentType is null || !ProofDocumentTypes.For(nature).Contains(documentType))
            return Invalid("invalid_document_type", "This document does not open the chosen fare.");
        if (await ProofsTodayAsync(db, holder.Id, services.TimeProvider.GetUtcNow(), cancellationToken) >= ApplicationRules.MaxProofsPerDay)
            return Results.Json(new { error = "too_many_documents", message = $"At most {ApplicationRules.MaxProofsPerDay} document pictures can be sent in a day." }, statusCode: StatusCodes.Status429TooManyRequests);
        if (await gate.RunAsync(http, content => Task.Run(() => Rewrite(content), cancellationToken), cancellationToken) is not { } jpeg)
            return NotAnImage();

        return await OnlineTransaction.RunAsync(db, services.Configuration, async () =>
        {
            var application = (await ApplicationStore.LockAsync(db, known.Id, cancellationToken))!;
            if (!ApplicationStatuses.IsEditable(application.Status) || application.ProfileId != known.ProfileId)
                return NotEditable();
            if (await db.ApplicationFiles.CountAsync(f => f.ApplicationId == application.Id && f.Kind == ApplicationFileKinds.Proof && f.Content != null, cancellationToken) >= ApplicationRules.MaxProofs)
                return Results.Conflict(new { error = "too_many_proofs", message = $"At most {ApplicationRules.MaxProofs} document pictures are kept." });
            var now = services.TimeProvider.GetUtcNow();
            db.ApplicationFiles.Add(new ApplicationFile
            {
                OrganizationId = application.OrganizationId, ApplicationId = application.Id, Kind = ApplicationFileKinds.Proof, DocumentType = documentType,
                Content = services.Protector.Protect(jpeg, application.Id), CreatedAt = now
            });
            ApplicationStore.Log(db, application, ApplicationEventTypes.ProofAdded, ActorOf(services.User), now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(await ViewAsync(services, application, cancellationToken));
        }, cancellationToken);
    }

    private static Task<int> ProofsTodayAsync(JanusDbContext db, long holderId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.ApplicationFiles.CountAsync(f => f.Kind == ApplicationFileKinds.Proof && f.CreatedAt > now.AddDays(-1)
            && db.SubscriptionApplications.Any(a => a.Id == f.ApplicationId && a.HolderId == holderId), cancellationToken);

    private static byte[]? Rewrite(byte[]? content)
    {
        using var image = content is null ? null : ImageRewriter.Decode(content, ImageRewriter.DocumentSide);
        return image is null ? null : ImageRewriter.Encode(image);
    }

    private static Task<IResult> RemoveProofAsync(long proofId, [AsParameters] ApplicationServices services, CancellationToken cancellationToken) =>
        ChangeAsync(services, async (application, now) =>
        {
            if (!ApplicationStatuses.IsEditable(application.Status))
                return NotEditable();
            var removed = await services.Db.ApplicationFiles
                .Where(f => f.Id == proofId && f.ApplicationId == application.Id && f.Kind == ApplicationFileKinds.Proof && f.Content != null)
                .ExecuteUpdateAsync(f => f.SetProperty(x => x.Content, (byte[]?)null).SetProperty(x => x.ErasedAt, now), cancellationToken);
            if (removed == 0)
                return Results.NotFound(new { error = "proof_not_found", message = "This document is not in your application." });
            ApplicationStore.Log(services.Db, application, ApplicationEventTypes.ProofRemoved, ActorOf(services.User), now);
            return null;
        }, cancellationToken);

    private static Task<IResult> SubmitAsync([AsParameters] ApplicationServices services, CancellationToken cancellationToken) =>
        ChangeAsync(services, async (application, now) =>
        {
            var db = services.Db;
            if (!ApplicationStatuses.IsEditable(application.Status))
                return NotEditable();
            var view = await ViewAsync(services, application, cancellationToken);
            if (view.Missing is { } missing)
                return Results.Conflict(new { error = missing, message = "The application is not complete." });
            if (view.LastServiceDay is null)
                return Results.Conflict(new { error = "period_not_possible", message = "The fare ends before the chosen first day." });
            application.SubmittedAt = now;
            ApplicationStore.Log(db, application, ApplicationEventTypes.Submitted, ActorOf(services.User), now);
            if (!ApplicationRules.IsAutomatic(view.ProfileNature, view.Photo!.Verdict, view.Minor))
            {
                application.Status = ApplicationStatuses.Submitted;
                return null;
            }
            var today = services.Clock.ServiceDayOf(now);
            return await OnlineCatalog.ReadAsync(db, application.OrganizationId, today, cancellationToken) is { } catalog
                && await ApplicationStore.ApproveAsync(db, application, catalog, today, ApplicationRules.AutomaticActor, now, cancellationToken)
                    ? null
                    : Invalid("not_sold", "This subscription is not sold online at this fare.");
        }, cancellationToken);

    private static Task<IResult> CancelAsync([AsParameters] ApplicationServices services, CancellationToken cancellationToken) =>
        ChangeAsync(services, async (application, now) =>
        {
            if (!ApplicationStatuses.IsOpen(application.Status))
                return NotEditable();
            await ApplicationStore.CloseAsync(services.Db, application, ApplicationStatuses.Cancelled, ApplicationEventTypes.Cancelled, ActorOf(services.User), now, cancellationToken);
            return null;
        }, cancellationToken);

    private static async Task<IResult> StartPaymentAsync(IPaymentGateway gateway, PaymentSettlement settlement, [AsParameters] ApplicationServices services, CancellationToken cancellationToken)
    {
        if (await HolderOfAsync(services, cancellationToken) is not { } holder)
            return NoHolder();
        var db = services.Db;
        var now = services.TimeProvider.GetUtcNow();
        if (await LatestAsync(db, holder.Id, cancellationToken) is not { Status: ApplicationStatuses.Approved } known)
            return NothingToPay();
        if ((await ViewAsync(services, known, cancellationToken)).LastServiceDay is null)
            return Results.Conflict(new { error = "period_not_possible", message = "The fare ends before the chosen first day." });
        try
        {
            // Une page encore ouverte est rouverte : deux pages feraient deux paiements.
            var open = await db.OnlinePayments.AsNoTracking().Where(p => p.ApplicationId == known.Id && p.Status == PaymentStatuses.Pending).OrderByDescending(p => p.Id).FirstOrDefaultAsync(cancellationToken);
            if (open is not null)
            {
                var status = await settlement.SettleAsync(open.Id, cancellationToken);
                if (status == PaymentStatuses.Paid)
                    return NothingToPay();
                if (status == PaymentStatuses.Pending && open.ExpiresAt > now.AddMinutes(1))
                    return Results.Ok(new PaymentStart(open.PaymentUrl));
            }
            var reference = Guid.NewGuid();
            var page = await gateway.OpenAsync(reference, known.PriceMillimes!.Value, cancellationToken);
            return await OnlineTransaction.RunAsync(db, services.Configuration, async () =>
            {
                var application = (await ApplicationStore.LockAsync(db, known.Id, cancellationToken))!;
                if (application.Status != ApplicationStatuses.Approved || application.PriceMillimes != known.PriceMillimes)
                    return NothingToPay();
                // Un autre onglet vient d'ouvrir une page : la même sert aux deux, celle-ci ne sera jamais montrée.
                if (await db.OnlinePayments.AsNoTracking().Where(p => p.ApplicationId == application.Id && p.Status == PaymentStatuses.Pending && p.ExpiresAt > now.AddMinutes(1))
                        .Select(p => p.PaymentUrl).FirstOrDefaultAsync(cancellationToken) is { } first)
                    return Results.Ok(new PaymentStart(first));
                db.OnlinePayments.Add(new OnlinePayment
                {
                    OrganizationId = application.OrganizationId, ApplicationId = application.Id, Reference = reference, Provider = gateway.Provider, ProviderPaymentId = page.PaymentId,
                    PaymentUrl = page.Url, AmountMillimes = application.PriceMillimes!.Value, Status = PaymentStatuses.Pending, CreatedAt = now, ExpiresAt = page.ExpiresAt
                });
                await db.SaveChangesAsync(cancellationToken);
                return Results.Ok(new PaymentStart(page.Url));
            }, cancellationToken);
        }
        catch (PaymentGatewayException)
        {
            return PaymentEndpoints.ProviderUnavailable();
        }
    }

    private static async Task<IResult> CheckPaymentAsync(PaymentSettlement settlement, [AsParameters] ApplicationServices services, CancellationToken cancellationToken)
    {
        if (await HolderOfAsync(services, cancellationToken) is not { } holder)
            return NoHolder();
        if (await LatestAsync(services.Db, holder.Id, cancellationToken) is not { } application)
            return NothingToPay();
        try
        {
            foreach (var id in await services.Db.OnlinePayments.Where(p => p.ApplicationId == application.Id && p.Status == PaymentStatuses.Pending).Select(p => p.Id).ToListAsync(cancellationToken))
                await settlement.SettleAsync(id, cancellationToken);
        }
        catch (PaymentGatewayException)
        {
            return PaymentEndpoints.ProviderUnavailable();
        }
        services.Db.ChangeTracker.Clear();
        return Results.Ok(await ViewAsync(services, (await LatestAsync(services.Db, holder.Id, cancellationToken))!, cancellationToken));
    }

    private static async Task<IResult> PhotoAsync(HttpContext http, [AsParameters] ApplicationServices services, CancellationToken cancellationToken)
    {
        if (await HolderOfAsync(services, cancellationToken) is not { } holder)
            return NoHolder();
        var photo = await services.Db.ApplicationFiles.AsNoTracking()
            .Where(f => f.Kind == ApplicationFileKinds.Photo && f.Content != null && services.Db.SubscriptionApplications.Any(a => a.Id == f.ApplicationId && a.HolderId == holder.Id))
            .OrderByDescending(f => f.Id).FirstOrDefaultAsync(cancellationToken);
        return Image(http, services.Protector, photo);
    }

    /// <summary>Rend une image déchiffrée, jamais gardée par le navigateur.</summary>
    internal static IResult Image(HttpContext http, FileProtector protector, ApplicationFile? file)
    {
        http.Response.Headers.CacheControl = "no-store";
        return file is not null && protector.Unprotect(file.Content, file.ApplicationId) is { } jpeg
            ? Results.Bytes(jpeg, "image/jpeg")
            : Results.NotFound(new { error = "file_not_found", message = "This picture does not exist or was erased." });
    }

    /// <summary>Modifie le dossier en cours sous son verrou ; <paramref name="change"/> rend un refus, ou null.</summary>
    private static async Task<IResult> ChangeAsync(ApplicationServices services, Func<SubscriptionApplication, DateTimeOffset, Task<IResult?>> change, CancellationToken cancellationToken)
    {
        if (await HolderOfAsync(services, cancellationToken) is not { } holder)
            return NoHolder();
        return await OnlineTransaction.RunAsync(services.Db, services.Configuration, async () =>
        {
            if (await LockCurrentAsync(services.Db, holder.Id, cancellationToken) is not { } application)
                return NotEditable();
            if (await change(application, services.TimeProvider.GetUtcNow()) is { } refusal)
                return refusal;
            await services.Db.SaveChangesAsync(cancellationToken);
            return Results.Ok(await ViewAsync(services, application, cancellationToken));
        }, cancellationToken);
    }

    // Dossier ouvert du client, verrouillé ; null s'il n'y en a pas.
    private static async Task<SubscriptionApplication?> LockCurrentAsync(JanusDbContext db, long holderId, CancellationToken cancellationToken)
    {
        var id = await db.SubscriptionApplications.AsNoTracking().Where(a => a.HolderId == holderId && ApplicationStatuses.Open.Contains(a.Status)).Select(a => (long?)a.Id).SingleOrDefaultAsync(cancellationToken);
        return id is { } known ? await ApplicationStore.LockAsync(db, known, cancellationToken) : null;
    }

    private static Task<int> HolderLock(JanusDbContext db, Holder holder, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Holders\" WHERE \"Id\" = {holder.Id} FOR NO KEY UPDATE", cancellationToken);

    private static Task<SubscriptionApplication?> LatestAsync(JanusDbContext db, long holderId, CancellationToken cancellationToken) =>
        db.SubscriptionApplications.AsNoTracking().Where(a => a.HolderId == holderId).OrderByDescending(a => a.Id).FirstOrDefaultAsync(cancellationToken);

    private static Task<ApplicationView> ViewAsync(ApplicationServices services, SubscriptionApplication application, CancellationToken cancellationToken)
    {
        var now = services.TimeProvider.GetUtcNow();
        return ApplicationStore.ViewAsync(services.Db, application, services.Clock.ServiceDayOf(now), now, cancellationToken);
    }

    private static async Task<Holder?> HolderOfAsync(ApplicationServices services, CancellationToken cancellationToken) =>
        JanusClaims.GetAccountId(services.User) is { } accountId
            ? await services.Db.Accounts.AsNoTracking().Where(a => a.Id == accountId && a.HolderId != null)
                .Join(services.Db.Holders.AsNoTracking(), a => a.HolderId, h => (long?)h.Id, (a, h) => h).SingleOrDefaultAsync(h => h.ErasedAt == null, cancellationToken)
            : null;

    private static string ActorOf(ClaimsPrincipal user) => Network.ReferentialTransaction.ActorOf(user);

    private static IResult Invalid(string error, string message) => Results.BadRequest(new { error, message });

    private static IResult NotAnImage() => Invalid("invalid_image", "Send a readable JPEG or PNG picture, at least 240 pixels wide, at most 16 megapixels and 8 MB.");

    private static IResult TooManyPhotos() =>
        Results.Json(new { error = "too_many_photos", message = $"At most {ApplicationRules.MaxPhotosPerDay} photos can be tried in a day." }, statusCode: StatusCodes.Status429TooManyRequests);

    private static IResult NotEditable() => Results.Conflict(new { error = "application_not_editable", message = "This application cannot change in its current state." });

    private static IResult NothingToPay() => Results.Conflict(new { error = "nothing_to_pay", message = "No application waits for a payment." });

    private static IResult NoHolder() =>
        Results.Json(new { error = "traveller_account_required", message = "This page needs a traveller account." }, statusCode: StatusCodes.Status403Forbidden);
}
