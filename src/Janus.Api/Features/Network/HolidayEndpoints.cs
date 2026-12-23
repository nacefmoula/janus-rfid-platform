using System.Security.Claims;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Network;

/// <summary>
/// Calendrier des jours fériés d'une organisation (lot 7.1a, ADR-010 §2.4), tenu comme un journal en ajout seul.
/// Les fêtes religieuses tunisiennes suivent le calendrier lunaire et ne sont confirmées que quelques jours avant :
/// un jour férié futur peut être ajouté, déplacé ou retiré jusqu'à la veille ; la journée en cours ne change plus.
/// </summary>
public static class HolidayEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapHolidayEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/organizations/{organizationCode}/holidays", ListAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/organizations/{organizationCode}/holidays/events", ListEventsAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapPost("/api/organizations/{organizationCode}/holidays", AddAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapPost("/api/organizations/{organizationCode}/holidays/{day}/move", MoveAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapPost("/api/organizations/{organizationCode}/holidays/{day}/removal", RemoveAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        return endpoints;
    }

    private static async Task<IResult> AddAsync(
        string organizationCode,
        HolidayAddRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        if (request.Day is not { } day)
            return Results.BadRequest(new { error = "invalid_day", message = "day (yyyy-MM-dd service day) is required." });
        var name = NetworkCodes.NormalizeName(request.Name);
        if (name is null)
            return Results.BadRequest(new { error = "invalid_name", message = "Holiday name must be 1 to 120 characters, without control characters." });
        var reason = ReferentialTransaction.NormalizeReason(request.Reason);
        if (reason is null)
            return ReferentialTransaction.InvalidReason();
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var now = timeProvider.GetUtcNow();
            var current = await CurrentAsync(db, organization.Id, cancellationToken);
            if (HolidaySchedule.CheckAdd(day, clock.ServiceDayOf(now), current) is { } refusal)
                return ReferentialTransaction.Refused(refusal);

            var added = NewEvent(organization.Id, day, HolidayActions.Added, name, null, reason, actor, now);
            db.PublicHolidayEvents.Add(added);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/organizations/{organization.Code}/holidays", ToDto(added));
        }, cancellationToken);
    }

    private static async Task<IResult> MoveAsync(
        string organizationCode,
        string day,
        HolidayMoveRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        if (!ReferentialTransaction.TryParseDay(day, out var from))
            return Results.BadRequest(new { error = "invalid_day", message = "The holiday to move must be a service day yyyy-MM-dd." });
        if (request.To is not { } to)
            return Results.BadRequest(new { error = "invalid_day", message = "to (yyyy-MM-dd service day) is required." });
        var reason = ReferentialTransaction.NormalizeReason(request.Reason);
        if (reason is null)
            return ReferentialTransaction.InvalidReason();
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var now = timeProvider.GetUtcNow();
            var current = await CurrentAsync(db, organization.Id, cancellationToken);
            if (HolidaySchedule.CheckMove(from, to, clock.ServiceDayOf(now), current) is { } refusal)
                return ReferentialTransaction.Refused(refusal);

            // Un déplacement est un retrait et un ajout, écrits ensemble : le journal garde la date annoncée et la date confirmée.
            var name = current[from];
            db.PublicHolidayEvents.Add(NewEvent(organization.Id, from, HolidayActions.Removed, name, null, reason, actor, now));
            await db.SaveChangesAsync(cancellationToken);
            var added = NewEvent(organization.Id, to, HolidayActions.Added, name, from, reason, actor, now);
            db.PublicHolidayEvents.Add(added);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(ToDto(added));
        }, cancellationToken);
    }

    private static async Task<IResult> RemoveAsync(
        string organizationCode,
        string day,
        HolidayRemoveRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        if (!ReferentialTransaction.TryParseDay(day, out var target))
            return Results.BadRequest(new { error = "invalid_day", message = "The holiday to remove must be a service day yyyy-MM-dd." });
        var reason = ReferentialTransaction.NormalizeReason(request.Reason);
        if (reason is null)
            return ReferentialTransaction.InvalidReason();
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var now = timeProvider.GetUtcNow();
            var current = await CurrentAsync(db, organization.Id, cancellationToken);
            if (HolidaySchedule.CheckRemove(target, clock.ServiceDayOf(now), current) is { } refusal)
                return ReferentialTransaction.Refused(refusal);

            var removed = NewEvent(organization.Id, target, HolidayActions.Removed, current[target], null, reason, actor, now);
            db.PublicHolidayEvents.Add(removed);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(ToDto(removed));
        }, cancellationToken);
    }

    private static async Task<IResult> ListAsync(string organizationCode, string? from, string? to, JanusDbContext db, CancellationToken cancellationToken)
    {
        DateOnly? fromDay = null, toDay = null;
        if (from is not null)
        {
            if (!ReferentialTransaction.TryParseDay(from, out var parsed))
                return Results.BadRequest(new { error = "invalid_day", message = "from must be a service day yyyy-MM-dd." });
            fromDay = parsed;
        }
        if (to is not null)
        {
            if (!ReferentialTransaction.TryParseDay(to, out var parsed))
                return Results.BadRequest(new { error = "invalid_day", message = "to must be a service day yyyy-MM-dd." });
            toDay = parsed;
        }

        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;

        var holidays = (await CurrentAsync(db, organization.Id, cancellationToken))
            .Where(h => (fromDay is null || h.Key >= fromDay) && (toDay is null || h.Key <= toDay))
            .OrderBy(h => h.Key)
            .Select(h => new HolidayDto(h.Key, h.Value))
            .ToList();
        return Results.Ok(new HolidayCalendarDto(organization.Code, fromDay, toDay, holidays));
    }

    private static async Task<IResult> ListEventsAsync(string organizationCode, JanusDbContext db, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;

        var events = await db.PublicHolidayEvents.AsNoTracking()
            .Where(e => e.OrganizationId == organization.Id)
            .OrderBy(e => e.Id)
            .ToListAsync(cancellationToken);
        return Results.Ok(events.Select(ToDto).ToList());
    }

    private static async Task<IReadOnlyDictionary<DateOnly, string>> CurrentAsync(JanusDbContext db, int organizationId, CancellationToken cancellationToken) =>
        HolidaySchedule.Current(await db.PublicHolidayEvents.AsNoTracking()
            .Where(e => e.OrganizationId == organizationId)
            .ToListAsync(cancellationToken));

    private static PublicHolidayEvent NewEvent(int organizationId, DateOnly day, string action, string name, DateOnly? movedFrom, string reason, string actor, DateTimeOffset now) => new()
    {
        OrganizationId = organizationId,
        Day = day,
        Action = action,
        Name = name,
        MovedFrom = movedFrom,
        Reason = reason,
        CreatedBy = actor,
        CreatedAt = now
    };

    private static HolidayEventDto ToDto(PublicHolidayEvent e) =>
        new(e.Id, e.Day, e.Action, e.Name, e.MovedFrom, e.Reason, e.CreatedBy, e.CreatedAt);
}
