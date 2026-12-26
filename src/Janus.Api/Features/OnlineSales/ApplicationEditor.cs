using System.Security.Claims;
using Janus.Api.Configuration;
using Janus.Api.Features.Network;
using Janus.Api.Features.OnlineSales.Photos;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.OnlineSales;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales;

/// <summary>Services des routes d'un dossier, liés en une fois par <c>[AsParameters]</c>.</summary>
internal readonly record struct ApplicationServices(
    JanusDbContext Db, IConfiguration Configuration, OnlineSalesSettings Settings, FileProtector Protector, TimeProvider TimeProvider, ServiceDayClock Clock, ClaimsPrincipal User);

/// <summary>Document vu par un agent au guichet ; <paramref name="Id"/> est null quand le tarif n'en demande pas.</summary>
internal sealed record SeenProof(long? Id);

/// <summary>
/// Préparation d'un dossier, par le voyageur sur le site ou par un agent au guichet (ADR-018 et ADR-020) : mêmes règles, même analyse de
/// la photo. L'appelant a déjà vérifié à qui est le dossier.
/// </summary>
internal static class ApplicationEditor
{
    /// <summary>Version du texte de consentement, montré par le site ou dit par l'agent.</summary>
    public const string ConsentVersion = "CONSENT-2026-12";
    private const int GuardianNameMaxLength = JanusSchemaLimits.HolderNameMaxLength * 2;

    /// <summary>Ouvre un dossier, ou change le choix de celui qui est en préparation.</summary>
    /// <param name="services">Services de la requête.</param>
    /// <param name="holder">Client.</param>
    /// <param name="request">Choix.</param>
    /// <param name="proof">Document vu au guichet ; null si la demande vient du voyageur, qui n'y touche pas.</param>
    /// <param name="cancellationToken">Annulation.</param>
    public static async Task<IResult> SaveAsync(ApplicationServices services, Holder holder, ApplicationRequest? request, SeenProof? proof, CancellationToken cancellationToken)
    {
        var db = services.Db;
        if (request is null || request.RequestId == Guid.Empty)
            return Invalid("invalid_request_id", "A client-generated requestId (UUID) is required.");
        if (!request.Consent)
            return Invalid("consent_required", "The traveller must accept the use of the photo and documents.");
        if (!ShortText.TryRead(request.GuardianName, GuardianNameMaxLength, out var guardian))
            return Invalid("invalid_guardian", $"guardianName has at most {GuardianNameMaxLength} characters.");
        var now = services.TimeProvider.GetUtcNow();
        var today = services.Clock.ServiceDayOf(now);
        var catalog = await OnlineCatalog.ReadAsync(db, holder.OrganizationId, today, cancellationToken);
        var product = catalog?.Products.FirstOrDefault(p => p.Code == NetworkCodes.Normalize(request.ProductCode));
        var profile = catalog?.Profiles.FirstOrDefault(p => p.Code == NetworkCodes.Normalize(request.ProfileCode));
        if (product is null || profile is null || catalog!.PriceOf(product.Id, profile.Id) is null)
            return Invalid("not_sold", "This subscription is not sold at this fare.");
        if (request.FirstServiceDay is not { } first || !SaleRules.IsStartAllowed(today, first))
            return Invalid("invalid_first_day", $"firstServiceDay must be from today to {SaleRules.MaxStartDelayDays} days later.");

        if (proof is { Id: { } proofId } && !await IsUsableAsync(db, proofId, holder.Id, profile.Id, today, cancellationToken))
            return Invalid("invalid_proof", "This document does not open this fare today.");

        return await OnlineTransaction.RunAsync(db, services.Configuration, async () =>
        {
            // La fiche est verrouillée : deux dossiers ne s'ouvrent pas en même temps.
            await HolderLock(db, holder.Id, cancellationToken);
            if (await db.Holders.AnyAsync(h => h.Id == holder.Id && h.ErasedAt != null, cancellationToken))
                return Results.Conflict(new { error = "holder_erased", message = "This holder was erased." });
            var current = await LockCurrentAsync(db, holder.Id, cancellationToken);
            if (current is not null && !ApplicationStatuses.IsEditable(current.Status))
                return NotEditable();
            if (current is null)
            {
                current = new SubscriptionApplication
                {
                    OrganizationId = holder.OrganizationId, HolderId = holder.Id, RequestId = request.RequestId, ProductId = product.Id, ProfileId = profile.Id, RequestedFirstDay = first,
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
                {
                    await ApplicationStore.EraseFilesAsync(db, current.Id, now, cancellationToken, ApplicationFileKinds.Proof);
                    current.ProofId = null;
                }
                (current.ProductId, current.ProfileId, current.RequestedFirstDay, current.GuardianName) = (product.Id, profile.Id, first, guardian);
                ApplicationStore.Log(db, current, ApplicationEventTypes.Changed, ActorOf(services.User), now);
            }
            if (proof is not null)
                current.ProofId = proof.Id;
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(await ViewAsync(services, current, cancellationToken));
        }, cancellationToken);
    }

    /// <summary>Analyse une photo et la garde dans le dossier en préparation. Une photo refusée n'est pas gardée.</summary>
    /// <param name="services">Services de la requête.</param>
    /// <param name="holder">Client.</param>
    /// <param name="http">Requête qui porte l'image.</param>
    /// <param name="analyzer">Analyse.</param>
    /// <param name="gate">File d'attente des images.</param>
    /// <param name="maxPerDay">Essais par jour ; null au guichet, où vient justement qui les a tous faits.</param>
    /// <param name="actor">Qui l'a prise : l'agent, ou l'analyse elle-même en ligne.</param>
    /// <param name="cancellationToken">Annulation.</param>
    public static async Task<IResult> UploadPhotoAsync(
        ApplicationServices services, Holder holder, HttpContext http, IPhotoAnalyzer analyzer, ImageGate gate, int? maxPerDay, string actor, CancellationToken cancellationToken)
    {
        var db = services.Db;
        var now = services.TimeProvider.GetUtcNow();
        // Ces refus viennent avant l'analyse, qui coûte cher.
        if (await LatestAsync(db, holder.Id, cancellationToken) is not { } known || !ApplicationStatuses.IsEditable(known.Status))
            return NotEditable();
        if (maxPerDay is { } most && await ApplicationStore.PhotosTriedAsync(db, holder.Id, now, cancellationToken) >= most)
            return TooManyPhotos();
        if (await gate.RunAsync(http, async content => content is null ? null : await analyzer.AnalyzeAsync(content, cancellationToken), cancellationToken) is not { } photo)
            return NotAnImage();

        return await OnlineTransaction.RunAsync(db, services.Configuration, async () =>
        {
            var application = (await ApplicationStore.LockAsync(db, known.Id, cancellationToken))!;
            if (!ApplicationStatuses.IsEditable(application.Status))
                return NotEditable();
            // Compté de nouveau sous le verrou : dix envois partis ensemble ne passent pas tous.
            if (maxPerDay is { } limit && await ApplicationStore.PhotosTriedAsync(db, holder.Id, now, cancellationToken) >= limit)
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
            ApplicationStore.Log(db, application, ApplicationEventTypes.PhotoChecked, actor, now, string.Join(',', [photo.Assessment.Verdict, .. photo.Assessment.Issues]));
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new PhotoUploadResult(photo.Assessment.Verdict, photo.Assessment.Issues, await ViewAsync(services, application, cancellationToken)));
        }, cancellationToken);
    }

    private static Task<bool> IsUsableAsync(JanusDbContext db, long proofId, long holderId, int profileId, DateOnly today, CancellationToken cancellationToken) =>
        db.HolderProofs.AnyAsync(p => p.Id == proofId && p.HolderId == holderId && p.ProfileId == profileId && p.LastValidDay >= today
            && !db.HolderProofWithdrawals.Any(w => w.ProofId == proofId), cancellationToken);

    // Dossier ouvert du client, verrouillé ; null s'il n'y en a pas.
    public static async Task<SubscriptionApplication?> LockCurrentAsync(JanusDbContext db, long holderId, CancellationToken cancellationToken)
    {
        var id = await db.SubscriptionApplications.AsNoTracking().Where(a => a.HolderId == holderId && ApplicationStatuses.Open.Contains(a.Status)).Select(a => (long?)a.Id).SingleOrDefaultAsync(cancellationToken);
        return id is { } known ? await ApplicationStore.LockAsync(db, known, cancellationToken) : null;
    }

    public static Task<int> HolderLock(JanusDbContext db, long holderId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Holders\" WHERE \"Id\" = {holderId} FOR NO KEY UPDATE", cancellationToken);

    public static Task<SubscriptionApplication?> LatestAsync(JanusDbContext db, long holderId, CancellationToken cancellationToken) =>
        db.SubscriptionApplications.AsNoTracking().Where(a => a.HolderId == holderId).OrderByDescending(a => a.Id).FirstOrDefaultAsync(cancellationToken);

    public static Task<ApplicationView> ViewAsync(ApplicationServices services, SubscriptionApplication application, CancellationToken cancellationToken)
    {
        var now = services.TimeProvider.GetUtcNow();
        return ApplicationStore.ViewAsync(services.Db, application, services.Clock.ServiceDayOf(now), now, cancellationToken);
    }

    public static string ActorOf(ClaimsPrincipal user) => ReferentialTransaction.ActorOf(user);

    public static IResult Invalid(string error, string message) => Results.BadRequest(new { error, message });

    public static IResult NotAnImage() => Invalid("invalid_image", "Send a readable JPEG or PNG picture, at least 240 pixels wide, at most 16 megapixels and 8 MB.");

    public static IResult TooManyPhotos() =>
        Results.Json(new { error = "too_many_photos", message = $"At most {ApplicationRules.MaxPhotosPerDay} photos can be tried in a day." }, statusCode: StatusCodes.Status429TooManyRequests);

    public static IResult NotEditable() => Results.Conflict(new { error = "application_not_editable", message = "This application cannot change in its current state." });
}
