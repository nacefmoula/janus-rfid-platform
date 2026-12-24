using System.Security.Claims;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Network;

/// <summary>Nom arabe à enregistrer ; vide pour le retirer.</summary>
/// <param name="Name">Nom français du référentiel.</param>
/// <param name="ArabicName">Nom arabe.</param>
public sealed record ArabicNameRequest(string? Name, string? ArabicName);

/// <summary>Nom du référentiel et son nom arabe.</summary>
/// <param name="Kind">Où il sert d'abord : <c>STOP</c>, <c>PRODUCT</c>, <c>PROFILE</c> ou <c>HOLIDAY</c>.</param>
/// <param name="Name">Nom français.</param>
/// <param name="ArabicName">Nom arabe ; null s'il manque.</param>
public sealed record ArabicNameView(string Kind, string Name, string? ArabicName);

/// <summary>
/// Noms arabes montrés par l'application du voyageur. Un nom sans traduction s'affiche en français : rien ne s'arrête.
/// </summary>
public static class ArabicNameEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapArabicNameEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/organizations/{organizationCode}/arabic-names", ListAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapPut("/api/organizations/{organizationCode}/arabic-names", SaveAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    /// <summary>Noms arabes en vigueur d'une organisation, par nom français.</summary>
    internal static async Task<IReadOnlyDictionary<string, string>> ReadAsync(JanusDbContext db, int organizationId, CancellationToken cancellationToken) =>
        ArabicNameRules.Current(await db.ArabicNames.AsNoTracking().Where(n => n.OrganizationId == organizationId).ToListAsync(cancellationToken));

    private static async Task<IResult> ListAsync(
        string organizationCode, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var arabic = await ReadAsync(db, organization.Id, cancellationToken);
        var names = await NamesInUseAsync(db, organization.Id, clock.ServiceDayOf(timeProvider.GetUtcNow()), cancellationToken);
        return Results.Ok(names.Select(n => new ArabicNameView(n.Kind, n.Name, arabic.GetValueOrDefault(n.Name))).ToList());
    }

    private static async Task<IResult> SaveAsync(
        string organizationCode, ArabicNameRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (NetworkCodes.NormalizeName(request?.Name) is not { } name)
            return Results.BadRequest(new { error = "invalid_name", message = "name must be the French name of a stop, a product, a profile or a holiday." });
        var removed = string.IsNullOrWhiteSpace(request!.ArabicName);
        var arabic = ArabicNameRules.Normalize(request.ArabicName);
        if (!removed && arabic is null)
            return Results.BadRequest(new { error = "invalid_arabic_name", message = "arabicName must be 1 to 120 characters with Arabic letters, without invisible characters." });

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var now = timeProvider.GetUtcNow();
            var known = (await NamesInUseAsync(db, organization.Id, clock.ServiceDayOf(now), cancellationToken)).FirstOrDefault(n => n.Name == name);
            if (known is null)
                return Results.NotFound(new { error = "name_not_found", message = "This name is not used by the organization." });
            var current = (await ReadAsync(db, organization.Id, cancellationToken)).GetValueOrDefault(name);
            // Enregistrer deux fois la même chose n'ajoute rien au journal.
            if (current != arabic)
            {
                db.ArabicNames.Add(new ArabicName { OrganizationId = organization.Id, Name = name, Arabic = arabic, CreatedBy = ReferentialTransaction.ActorOf(user), CreatedAt = now });
                await db.SaveChangesAsync(cancellationToken);
            }
            return Results.Ok(new ArabicNameView(known.Kind, name, arabic));
        }, cancellationToken);
    }

    private sealed record NameInUse(string Kind, string Name);

    /// <summary>
    /// Noms que l'application peut montrer : arrêts des lignes en vigueur ou à venir, produits, profils et jours fériés à venir. Un nom
    /// n'apparaît qu'une fois, même s'il sert à plusieurs endroits.
    /// </summary>
    private static async Task<IReadOnlyList<NameInUse>> NamesInUseAsync(JanusDbContext db, int organizationId, DateOnly today, CancellationToken cancellationToken)
    {
        var lines = await db.NetworkLineVersions.AsNoTracking().Include(v => v.Sections).Where(v => v.OrganizationId == organizationId).ToListAsync(cancellationToken);
        var stops = lines.GroupBy(v => v.LineId)
            .SelectMany(g => g.Where(v => v.EffectiveFrom > today || v == VersionSchedule.InEffect(g, today)))
            .SelectMany(v => v.Sections).Select(s => s.Name);
        var products = await db.Products.AsNoTracking().Where(p => p.OrganizationId == organizationId).Select(p => p.Name).ToListAsync(cancellationToken);
        var profiles = await db.ProfileVersions.AsNoTracking().Where(v => v.OrganizationId == organizationId).Select(v => v.Name).ToListAsync(cancellationToken);
        var holidays = HolidaySchedule.Current(await db.PublicHolidayEvents.AsNoTracking().Where(h => h.OrganizationId == organizationId).ToListAsync(cancellationToken));
        return
        [
            .. new (string Kind, IEnumerable<string> Names)[]
                {
                    ("STOP", stops), ("PRODUCT", products), ("PROFILE", profiles), ("HOLIDAY", holidays.Where(h => h.Key >= today).Select(h => h.Value))
                }
                .SelectMany(kind => kind.Names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(name => new NameInUse(kind.Kind, name)))
                .DistinctBy(n => n.Name, StringComparer.Ordinal)
        ];
    }
}
