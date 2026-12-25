using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Features.OnlineSales;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Network;
using Janus.Domain.OnlineSales;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Passes;

/// <summary>Blocage d'un titre.</summary>
public sealed record PassBlockRequest(string? Reason);

/// <summary>Bus à ajouter, ou changement de sa ligne habituelle.</summary>
public sealed record VehicleRequest(string? Code, string? LineCode);

/// <summary>Bus et montées du jour.</summary>
/// <param name="Sticker">Texte du code à imprimer.</param>
public sealed record VehicleView(string Code, string? LineCode, string Sticker, int BoardingsToday, DateTimeOffset? LastBoardingAt);

/// <summary>Titres et bus, côté société : bloquer un titre, l'imprimer, préparer les autocollants.</summary>
public static class PassAdministrationEndpoints
{
    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapPassAdministrationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var passes = endpoints.MapGroup("/api/organizations/{organizationCode}/passes/{passId:long}").RequireAuthorization(AccountPermissions.HoldersManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        passes.MapPost("/block", BlockAsync);
        passes.MapPost("/paper", PrintAsync);
        var vehicles = endpoints.MapGroup("/api/organizations/{organizationCode}/vehicles").RequireAuthorization(AccountPermissions.EquipmentManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        vehicles.MapGet("/", VehiclesAsync);
        vehicles.MapPost("/", AddVehicleAsync);
        vehicles.MapPut("/{vehicleCode}/line", ChangeLineAsync);
        return endpoints;
    }

    private static Task<IResult> BlockAsync(
        string organizationCode, long passId, PassBlockRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, PassIssuer issuer, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        OnPassAsync(organizationCode, passId, db, configuration, issuer, async pass =>
        {
            if (ReferentialTransaction.NormalizeReason(request?.Reason) is not { } reason)
                return ReferentialTransaction.InvalidReason();
            if (pass.BlockedAt is null)
            {
                var (now, actor) = (timeProvider.GetUtcNow(), ReferentialTransaction.ActorOf(user));
                (pass.BlockedAt, pass.BlockedBy, pass.BlockReason) = (now, actor, reason);
                await db.PassCredentials.Where(c => c.PassId == pass.Id && c.RevokedAt == null).ExecuteUpdateAsync(c => c.SetProperty(x => x.RevokedAt, now), cancellationToken);
                await LogAsync(db, pass, ApplicationEventTypes.PassBlocked, actor, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }
            return Results.NoContent();
        }, cancellationToken);

    private static Task<IResult> PrintAsync(
        string organizationCode, long passId, HttpContext http, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, PassIssuer issuer, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken) =>
        OnPassAsync(organizationCode, passId, db, configuration, issuer, async pass =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var (now, actor) = (timeProvider.GetUtcNow(), ReferentialTransaction.ActorOf(user));
            if (pass.BlockedAt is not null || clock.ServiceDayOf(now) > pass.LastServiceDay)
                return Results.Conflict(new { error = "pass_not_usable", message = "A blocked or ended pass is not printed." });
            var ticket = await issuer.ToPaperAsync(pass, actor, now, cancellationToken);
            await LogAsync(db, pass, ApplicationEventTypes.PaperPrinted, actor, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(ticket);
        }, cancellationToken);

    private static async Task<IResult> OnPassAsync(
        string organizationCode, long passId, JanusDbContext db, IConfiguration configuration, PassIssuer issuer, Func<DigitalPass, Task<IResult>> action, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        return await OnlineTransaction.RunAsync(db, configuration, async () =>
            await issuer.LockAsync(passId, cancellationToken) is { } pass && pass.OrganizationId == organization.Id
                ? await action(pass)
                : Results.NotFound(new { error = "pass_not_found" }), cancellationToken);
    }

    private static async Task LogAsync(JanusDbContext db, DigitalPass pass, string type, string actor, DateTimeOffset now, CancellationToken cancellationToken) =>
        ApplicationStore.Log(db, await db.SubscriptionApplications.AsNoTracking().SingleAsync(a => a.Id == pass.ApplicationId, cancellationToken), type, actor, now);

    private static async Task<IResult> VehiclesAsync(string organizationCode, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var today = clock.ServiceDayOf(timeProvider.GetUtcNow());
        var rows = await db.Vehicles.AsNoTracking().Where(v => v.OrganizationId == organization.Id).OrderBy(v => v.Code)
            .Select(v => new { v.Code, v.LineCode, Today = db.Boardings.Count(b => b.VehicleId == v.Id && b.ServiceDay == today), Last = db.Boardings.Where(b => b.VehicleId == v.Id).Max(b => (DateTimeOffset?)b.BoardedAt) })
            .ToListAsync(cancellationToken);
        return Results.Ok(rows.Select(v => new VehicleView(v.Code, v.LineCode, VehicleSticker.Write(organization.Code, v.Code), v.Today, v.Last)));
    }

    private static async Task<IResult> AddVehicleAsync(string organizationCode, VehicleRequest? request, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var code = NetworkCodes.Normalize(request?.Code);
        if (!NetworkCodes.IsValid(code))
            return Results.BadRequest(new { error = "invalid_vehicle_code", message = $"code must be 1 to {JanusSchemaLimits.NetworkCodeMaxLength} characters: A-Z, 0-9 and '-'." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var (line, lineError) = await ReadLineAsync(db, organization.Id, request!.LineCode, cancellationToken);
        if (lineError is not null)
            return lineError;
        var (vehicle, created) = await db.InsertOrFindAsync(
            new Vehicle { OrganizationId = organization.Id, Code = code!, LineCode = line, CreatedAt = timeProvider.GetUtcNow(), CreatedBy = ReferentialTransaction.ActorOf(user) },
            () => db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v => v.OrganizationId == organization.Id && v.Code == code, CancellationToken.None));
        return created
            ? Results.Json(new VehicleView(vehicle.Code, vehicle.LineCode, VehicleSticker.Write(organization.Code, vehicle.Code), 0, null), statusCode: StatusCodes.Status201Created)
            : Results.Conflict(new { error = "vehicle_exists", message = "This vehicle already has its sticker." });
    }

    private static async Task<IResult> ChangeLineAsync(string organizationCode, string vehicleCode, VehicleRequest? request, JanusDbContext db, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var (line, lineError) = await ReadLineAsync(db, organization.Id, request?.LineCode, cancellationToken);
        if (lineError is not null)
            return lineError;
        var code = NetworkCodes.Normalize(vehicleCode);
        return await db.Vehicles.Where(v => v.OrganizationId == organization.Id && v.Code == code).ExecuteUpdateAsync(v => v.SetProperty(x => x.LineCode, line), cancellationToken) == 1
            ? Results.NoContent()
            : Results.NotFound(new { error = "vehicle_not_found" });
    }

    // Une ligne vide est permise : le bus change de ligne dans la journée.
    private static async Task<(string? Line, IResult? Error)> ReadLineAsync(JanusDbContext db, int organizationId, string? lineCode, CancellationToken cancellationToken)
    {
        var line = NetworkCodes.Normalize(lineCode);
        return line is null || await db.NetworkLines.AnyAsync(l => l.OrganizationId == organizationId && l.Code == line, cancellationToken)
            ? (line, null)
            : (null, Results.BadRequest(new { error = "line_not_found", message = "This line does not exist." }));
    }
}
