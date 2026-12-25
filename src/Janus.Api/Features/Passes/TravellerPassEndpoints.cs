using System.Security.Claims;
using Janus.Api.Features.Accounts;
using Janus.Api.Features.Network;
using Janus.Api.Features.OnlineSales;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Field;
using Janus.Domain.Network;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Passes;

/// <summary>Titre numérique du voyageur.</summary>
/// <param name="PhoneSince">Remise au téléphone qui le porte ; null si aucun.</param>
/// <param name="OnThisPhone">C'est le téléphone qui demande.</param>
public sealed record TravellerPass(
    long Id, string ProductName, string? ProductArabicName, string ProfileName, string? ProfileArabicName, string ProfileNature, string Variant, bool WholeNetwork, IReadOnlyList<string> Lines,
    DateOnly FirstServiceDay, DateOnly LastServiceDay, bool Blocked, DateTimeOffset? PhoneSince, bool OnThisPhone);

/// <summary>Montées à envoyer.</summary>
public sealed record BoardingUpload(IReadOnlyList<BoardingItem>? Items);

/// <summary>Montée notée par le téléphone.</summary>
/// <param name="RequestId">Clé d'idempotence générée par le téléphone.</param>
/// <param name="PassId">Titre.</param>
/// <param name="VehicleCode">Numéro lu sur l'autocollant.</param>
/// <param name="BoardedAt">Heure de la montée.</param>
public sealed record BoardingItem(Guid RequestId, long PassId, string? VehicleCode, DateTimeOffset BoardedAt);

/// <summary>Titres numériques du voyageur connecté (ADR-017). Le client vient du compte, jamais de la demande.</summary>
public static class TravellerPassEndpoints
{
    /// <summary>Montées acceptées en un envoi.</summary>
    public const int MaxBoardings = 50;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapTravellerPassEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/traveller/passes").RequireAuthorization(AccountPermissions.TravellerSelf).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("/", ListAsync);
        group.MapPost("/{passId:long}/release", ReleaseAsync);
        // Le téléphone prouve sa clé à chaque demande : le titre est écrit pour elle, et pour elle seule.
        group.MapPost("/{passId:long}/phone", ToPhoneAsync).RequireMobileSession();
        endpoints.MapPost("/api/traveller/boardings", BoardAsync).RequireAuthorization(AccountPermissions.TravellerSelf).RequireRateLimiting(JanusRateLimitPolicies.Admin).RequireMobileSession();
        return endpoints;
    }

    private static async Task<IResult> ListAsync(HttpContext http, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (await HolderIdAsync(user, db, cancellationToken) is not { } holderId)
            return NoHolder();
        var today = clock.ServiceDayOf(timeProvider.GetUtcNow());
        var key = DeviceKeyOf(http);
        var passes = await db.DigitalPasses.AsNoTracking().Where(p => p.HolderId == holderId && p.LastServiceDay >= today.AddDays(-30)).OrderBy(p => p.FirstServiceDay).ToListAsync(cancellationToken);
        if (passes.Count == 0)
            return Results.Ok(passes);
        long[] ids = [.. passes.Select(p => p.Id)];
        var phones = await db.PassCredentials.AsNoTracking().Where(c => ids.Contains(c.PassId) && c.Kind == PassKinds.Mobile && c.RevokedAt == null).ToDictionaryAsync(c => c.PassId, cancellationToken);
        var organizationId = passes[0].OrganizationId;
        var products = await db.Products.AsNoTracking().Where(p => p.OrganizationId == organizationId).ToDictionaryAsync(p => p.Code, p => p.Name, cancellationToken);
        var profiles = (await db.ProfileVersions.AsNoTracking().Where(v => v.OrganizationId == organizationId && v.EffectiveFrom <= today)
                .Join(db.Profiles, v => v.ProfileId, p => p.Id, (v, p) => new { p.Code, v.Version, v.Name }).ToListAsync(cancellationToken))
            .GroupBy(p => p.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.MaxBy(p => p.Version)!.Name, StringComparer.Ordinal);
        var arabic = await ArabicNameEndpoints.ReadAsync(db, organizationId, cancellationToken);
        return Results.Ok(passes.Select(p =>
        {
            var (product, profile) = (products.GetValueOrDefault(p.ProductCode, p.ProductCode), profiles.GetValueOrDefault(p.ProfileCode, p.ProfileCode));
            var phone = phones.GetValueOrDefault(p.Id);
            return new TravellerPass(p.Id, product, arabic.GetValueOrDefault(product), profile, arabic.GetValueOrDefault(profile), p.ProfileNature, p.Variant, p.Perimeter == PassPerimeter.WholeNetwork,
                p.Perimeter == PassPerimeter.WholeNetwork ? [] : [.. p.Perimeter.Split(';').Select(l => l.Split(':')[0])], p.FirstServiceDay, p.LastServiceDay, p.BlockedAt is not null,
                phone?.IssuedAt, phone is not null && phone.DeviceKey == key);
        }));
    }

    private static async Task<IResult> ToPhoneAsync(
        long passId, HttpContext http, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, PassIssuer issuer, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await HolderIdAsync(user, db, cancellationToken) is not { } holderId)
            return NoHolder();
        if (DeviceKeyOf(http) is not { } key)
            return Results.BadRequest(new { error = "invalid_proof", message = "The key of this phone is required." });
        return await OnlineTransaction.RunAsync(db, configuration, async () =>
        {
            var pass = await issuer.LockAsync(passId, cancellationToken);
            if (pass is null || pass.HolderId != holderId)
                return PassNotFound();
            if (pass.BlockedAt is not null)
                return Results.Conflict(new { error = "pass_blocked", message = "This pass is blocked. Ask the transport company." });
            var now = timeProvider.GetUtcNow();
            if (clock.ServiceDayOf(now) > pass.LastServiceDay)
                return Results.Conflict(new { error = "pass_ended", message = "This pass has ended." });
            return await issuer.ToPhoneAsync(pass, key, ReferentialTransaction.ActorOf(user), now, cancellationToken) is { } ticket
                ? Results.Ok(ticket)
                : Results.Conflict(new { error = "too_many_phones", message = $"A pass moves to another phone at most {PassCredentialRules.MaxDeviceChanges} times in {PassCredentialRules.DeviceChangePeriod.Days} days." });
        }, cancellationToken);
    }

    /// <summary>Retire le titre du téléphone qui le porte, depuis le site par exemple, après une perte.</summary>
    private static async Task<IResult> ReleaseAsync(long passId, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (await HolderIdAsync(user, db, cancellationToken) is not { } holderId)
            return NoHolder();
        if (!await db.DigitalPasses.AnyAsync(p => p.Id == passId && p.HolderId == holderId, cancellationToken))
            return PassNotFound();
        var now = timeProvider.GetUtcNow();
        await db.PassCredentials.Where(c => c.PassId == passId && c.Kind == PassKinds.Mobile && c.RevokedAt == null).ExecuteUpdateAsync(c => c.SetProperty(x => x.RevokedAt, now), cancellationToken);
        return Results.NoContent();
    }

    // Chaque montée a sa réponse : une seule illisible ne retient pas les autres dans le téléphone.
    private static async Task<IResult> BoardAsync(BoardingUpload? upload, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (await HolderIdAsync(user, db, cancellationToken) is not { } holderId)
            return NoHolder();
        if (upload?.Items is not { Count: > 0 and <= MaxBoardings } items || items.Any(i => i is null || i.RequestId == Guid.Empty))
            return Results.BadRequest(new { error = "invalid_boardings", message = $"Send 1 to {MaxBoardings} boardings, each with its requestId." });
        var now = timeProvider.GetUtcNow();
        var passes = await db.DigitalPasses.AsNoTracking().Where(p => p.HolderId == holderId).ToDictionaryAsync(p => p.Id, cancellationToken);
        var results = new List<object>(items.Count);
        foreach (var item in items)
            results.Add(new { item.RequestId, result = await BoardOneAsync(item, passes, db, clock, now, cancellationToken) });
        return Results.Ok(new { results });
    }

    private static async Task<string> BoardOneAsync(BoardingItem item, Dictionary<long, DigitalPass> passes, JanusDbContext db, ServiceDayClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!passes.TryGetValue(item.PassId, out var pass) || FieldTime.Resolve(item.BoardedAt, now) is not { } at)
            return "REFUSED";
        var code = NetworkCodes.Normalize(item.VehicleCode);
        if (await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v => v.OrganizationId == pass.OrganizationId && v.Code == code, cancellationToken) is not { } vehicle)
            return "UNKNOWN_VEHICLE";
        var (_, created) = await db.InsertOrFindAsync(new Boarding
        {
            OrganizationId = pass.OrganizationId, PassId = pass.Id, RequestId = item.RequestId, VehicleId = vehicle.Id, LineCode = vehicle.LineCode, BoardedAt = at, ServiceDay = clock.ServiceDayOf(at), ReceivedAt = now
        }, () => db.Boardings.AsNoTracking().SingleOrDefaultAsync(b => b.PassId == pass.Id && b.RequestId == item.RequestId, CancellationToken.None));
        return created ? "RECORDED" : "DUPLICATE";
    }

    private static string? DeviceKeyOf(HttpContext http) => DeviceProof.PublicPointOf(http.Request.Headers[DeviceProof.Header].ToString());

    private static async Task<long?> HolderIdAsync(ClaimsPrincipal user, JanusDbContext db, CancellationToken cancellationToken) =>
        JanusClaims.GetAccountId(user) is { } accountId ? await db.Accounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => a.HolderId).SingleOrDefaultAsync(cancellationToken) : null;

    private static IResult PassNotFound() => Results.NotFound(new { error = "pass_not_found", message = "You have no such pass." });

    private static IResult NoHolder() =>
        Results.Json(new { error = "traveller_account_required", message = "This page needs a traveller account." }, statusCode: StatusCodes.Status403Forbidden);
}
