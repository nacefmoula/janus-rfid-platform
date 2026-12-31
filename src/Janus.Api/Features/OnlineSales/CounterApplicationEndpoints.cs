using Janus.Api.Features.Network;
using Janus.Api.Features.OnlineSales.Photos;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Holders;
using Janus.Domain.OnlineSales;
using Janus.Domain.Organizations;
using Janus.Domain.Sales;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using static Janus.Api.Features.OnlineSales.ApplicationEditor;

namespace Janus.Api.Features.OnlineSales;

/// <summary>Choix d'un abonnement au guichet.</summary>
/// <param name="RequestId">Clé d'idempotence générée par le site.</param>
/// <param name="ProductCode">Produit.</param>
/// <param name="ProfileCode">Tarif.</param>
/// <param name="FirstServiceDay">Premier jour souhaité.</param>
/// <param name="GuardianName">Parent ou tuteur présent, pour un mineur.</param>
/// <param name="Consent">L'agent a dit à quoi sert la photo, et la personne accepte.</param>
/// <param name="ProofId">Document vu par l'agent, pour un tarif réduit.</param>
public sealed record CounterApplicationRequest(Guid RequestId, string? ProductCode, string? ProfileCode, DateOnly? FirstServiceDay, string? GuardianName, bool Consent, long? ProofId);

/// <summary>Titre d'un client, vu au guichet.</summary>
public sealed record CounterPassView(long Id, long ApplicationId, string ProductName, string ProfileName, DateOnly FirstServiceDay, DateOnly LastServiceDay, bool Blocked);

/// <summary>Ce qu'un agent trouve en ouvrant un client.</summary>
/// <param name="Application">Dossier ouvert, au guichet ou en ligne ; null s'il n'y en a pas.</param>
/// <param name="Passes">Titres en cours ou à venir.</param>
/// <param name="PreviousPhoto">La photo d'un titre précédent peut être reprise.</param>
/// <param name="Minor">Le client a moins de 18 ans : un parent ou un tuteur est présent.</param>
/// <param name="Catalog">Tarifs, abonnements et prix du jour ; null si aucune grille n'est en vigueur.</param>
public sealed record CounterApplicationState(ApplicationView? Application, IReadOnlyList<CounterPassView> Passes, bool PreviousPhoto, bool Minor, object? Catalog);

/// <summary>
/// Dossier préparé par un agent pour la personne devant lui (ADR-020). Le document est vu, jamais photographié ; la photo passe par la même
/// analyse que sur le site.
/// </summary>
public static class CounterApplicationEndpoints
{
    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapCounterApplicationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/organizations/{organizationCode}/holders/{holderId:long}/application").RequireAuthorization(AccountPermissions.HoldersManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("/", StateAsync);
        group.MapPut("/", SaveAsync);
        group.MapPut("/photo", UploadPhotoAsync).WithMetadata(new RequestSizeLimitAttribute(ImageRewriter.MaxUploadBytes));
        group.MapPost("/photo/previous", ReusePhotoAsync);
        group.MapPost("/cancellation", CancelAsync);
        return endpoints;
    }

    private static Task<IResult> StateAsync(string organizationCode, long holderId, [AsParameters] ApplicationServices services, CancellationToken cancellationToken) =>
        WithHolderAsync(organizationCode, holderId, services, async holder =>
        {
            var db = services.Db;
            var now = services.TimeProvider.GetUtcNow();
            var today = services.Clock.ServiceDayOf(now);
            var application = await LatestAsync(db, holder.Id, cancellationToken);
            var passes = await db.DigitalPasses.AsNoTracking().Where(p => p.HolderId == holder.Id && p.LastServiceDay >= today).OrderBy(p => p.FirstServiceDay).ThenBy(p => p.Id)
                .Select(p => new CounterPassView(p.Id, p.ApplicationId,
                    db.Products.Where(x => x.OrganizationId == p.OrganizationId && x.Code == p.ProductCode).Select(x => x.Name).First(),
                    db.ProfileVersions.Where(v => db.Profiles.Any(f => f.Id == v.ProfileId && f.OrganizationId == p.OrganizationId && f.Code == p.ProfileCode)).OrderByDescending(v => v.Version).Select(v => v.Name).First(),
                    p.FirstServiceDay, p.LastServiceDay, p.BlockedAt != null)).ToListAsync(cancellationToken);
            var catalog = await OnlineCatalog.ReadAsync(db, holder.OrganizationId, today, cancellationToken);
            return Results.Ok(new CounterApplicationState(
                application is not null && ApplicationStatuses.IsOpen(application.Status) ? await ViewAsync(services, application, cancellationToken) : null,
                passes, await Reusable(db, holder.Id, now).AnyAsync(cancellationToken), holder.BirthDate is { } birth && ApplicationRules.IsMinor(birth, today),
                catalog is null ? null : await catalog.PresentAsync(db, holder.OrganizationId, today, cancellationToken)));
        }, cancellationToken);

    private static Task<IResult> SaveAsync(
        string organizationCode, long holderId, CounterApplicationRequest? request, [AsParameters] ApplicationServices services, CancellationToken cancellationToken) =>
        WithHolderAsync(organizationCode, holderId, services, holder => ApplicationEditor.SaveAsync(services, holder,
            request is null ? null : new ApplicationRequest(request.RequestId, request.ProductCode, request.ProfileCode, request.FirstServiceDay, request.GuardianName, request.Consent),
            new SeenProof(request?.ProofId), cancellationToken), cancellationToken);

    private static Task<IResult> UploadPhotoAsync(
        string organizationCode, long holderId, HttpContext http, IPhotoAnalyzer analyzer, ImageGate gate, [AsParameters] ApplicationServices services, CancellationToken cancellationToken) =>
        WithHolderAsync(organizationCode, holderId, services, holder => ApplicationEditor.UploadPhotoAsync(services, holder, http, analyzer, gate, null, ActorOf(services.User), cancellationToken), cancellationToken);

    /// <summary>Reprend la photo d'un titre précédent : un renouvellement ne refait pas tout.</summary>
    private static Task<IResult> ReusePhotoAsync(string organizationCode, long holderId, [AsParameters] ApplicationServices services, CancellationToken cancellationToken) =>
        ChangeAsync(organizationCode, holderId, services, async (application, now) =>
        {
            var db = services.Db;
            var known = await Reusable(db, holderId, now).OrderByDescending(f => f.Id).FirstOrDefaultAsync(cancellationToken);
            if (known is null || services.Protector.Unprotect(known.Content, known.ApplicationId) is not { } jpeg)
                return Results.Conflict(new { error = "no_previous_photo", message = "There is no recent photo to use again." });
            await ApplicationStore.EraseFilesAsync(db, application.Id, now, cancellationToken, ApplicationFileKinds.Photo);
            // Elle garde sa date : reprise de titre en titre, elle finit par être trop ancienne.
            db.ApplicationFiles.Add(new ApplicationFile
            {
                OrganizationId = application.OrganizationId, ApplicationId = application.Id, Kind = ApplicationFileKinds.Photo, Content = services.Protector.Protect(jpeg, application.Id),
                Verdict = known.Verdict, Issues = known.Issues, CreatedAt = known.CreatedAt
            });
            ApplicationStore.Log(db, application, ApplicationEventTypes.PhotoReused, ActorOf(services.User), now);
            return null;
        }, cancellationToken);

    /// <summary>La personne renonce : sa photo est effacée tout de suite.</summary>
    private static Task<IResult> CancelAsync(string organizationCode, long holderId, [AsParameters] ApplicationServices services, CancellationToken cancellationToken) =>
        ChangeAsync(organizationCode, holderId, services, async (application, now) =>
        {
            await ApplicationStore.CloseAsync(services.Db, application, ApplicationStatuses.Cancelled, ApplicationEventTypes.Cancelled, ActorOf(services.User), now, cancellationToken);
            return null;
        }, cancellationToken);

    // Photo d'un titre délivré, encore gardée et pas trop ancienne.
    private static IQueryable<ApplicationFile> Reusable(JanusDbContext db, long holderId, DateTimeOffset now) =>
        db.ApplicationFiles.AsNoTracking().Where(f => f.Kind == ApplicationFileKinds.Photo && f.Content != null && f.CreatedAt > now - ApplicationRules.PhotoReusableFor
            && db.SubscriptionApplications.Any(a => a.Id == f.ApplicationId && a.HolderId == holderId && a.Status == ApplicationStatuses.Issued));

    /// <summary>Change le dossier en préparation, sous son verrou ; <paramref name="change"/> rend un refus, ou null.</summary>
    private static Task<IResult> ChangeAsync(
        string organizationCode, long holderId, ApplicationServices services, Func<SubscriptionApplication, DateTimeOffset, Task<IResult?>> change, CancellationToken cancellationToken) =>
        WithHolderAsync(organizationCode, holderId, services, holder => OnlineTransaction.RunAsync(services.Db, services.Configuration, async () =>
        {
            if (await LockCurrentAsync(services.Db, holder.Id, cancellationToken) is not { } application || !ApplicationStatuses.IsEditable(application.Status))
                return NotEditable();
            if (await change(application, services.TimeProvider.GetUtcNow()) is { } refusal)
                return refusal;
            await services.Db.SaveChangesAsync(cancellationToken);
            return Results.Ok(await ViewAsync(services, application, cancellationToken));
        }, cancellationToken), cancellationToken);

    private static async Task<IResult> WithHolderAsync(string organizationCode, long holderId, ApplicationServices services, Func<Holder, Task<IResult>> action, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(services.Db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        if (organization.Status == OrganizationStatus.Suspended)
            return Results.Conflict(new { error = "organization_suspended", message = "A suspended organization sells nothing." });
        return await services.Db.Holders.AsNoTracking().SingleOrDefaultAsync(h => h.Id == holderId && h.OrganizationId == organization.Id, cancellationToken) switch
        {
            null => Results.NotFound(new { error = "holder_not_found" }),
            { ErasedAt: not null } => Results.Conflict(new { error = "holder_erased", message = "This holder was erased." }),
            { } holder => await action(holder)
        };
    }
}
