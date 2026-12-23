using System.Security.Claims;
using Janus.Api.Features.Cards;
using Janus.Api.Features.Passages;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Cards;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Travellers;

/// <summary>
/// Espace du voyageur. Le client vient du compte, jamais de la demande : un voyageur ne lit que ses cartes, et une carte qui n'est
/// pas la sienne répond comme une carte qui n'existe pas. Il n'achète rien ici.
/// </summary>
public static class TravellerEndpoints
{
    /// <summary>Trajets rendus au plus.</summary>
    public const int MaxTrips = 60;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapTravellerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/traveller").RequireAuthorization(AccountPermissions.TravellerSelf).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("/cards", CardsAsync);
        group.MapGet("/trips", TripsAsync);
        group.MapGet("/network", NetworkAsync);
        group.MapPost("/loss-declarations", DeclareLossAsync);
        return endpoints;
    }

    private static async Task<IResult> CardsAsync(ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (await FindHolderAsync(user, db, cancellationToken) is not { } holder)
            return NoHolder();
        var today = clock.ServiceDayOf(timeProvider.GetUtcNow());
        var cards = await db.CardHolders.AsNoTracking()
            .Where(l => l.HolderId == holder.HolderId && l.OrganizationId == holder.OrganizationId)
            .Join(db.Cards, l => l.CardId, c => c.Id, (l, c) => new { c.Id, c.Uid, c.Status, l.LinkedAt })
            .OrderByDescending(c => c.LinkedAt).ToListAsync(cancellationToken);
        int[] ids = [.. cards.Select(c => c.Id)];
        var losses = await db.CardLossDeclarations.AsNoTracking().Where(d => ids.Contains(d.CardId))
            .ToDictionaryAsync(d => d.CardId, d => new CardLossFact(d.Reason, d.DeclaredAt), cancellationToken);
        var issued = await ReplacementPlans.IssuedAsync(db, holder.OrganizationId, [.. cards.Select(c => c.Uid)], cancellationToken);
        var profiles = await db.ProfileVersions.AsNoTracking()
            .Where(v => v.OrganizationId == holder.OrganizationId && v.EffectiveFrom <= today)
            .Join(db.Profiles, v => v.ProfileId, p => p.Id, (v, p) => new { p.Code, p.Nature, v.Version, v.Name })
            .ToListAsync(cancellationToken);
        var names = profiles.GroupBy(p => p.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.MaxBy(p => p.Version)!, StringComparer.Ordinal);

        var result = new List<TravellerCard>();
        foreach (var card in cards)
        {
            var contents = await CardContents.ReadAsync(db, holder.OrganizationId, card.Uid, cancellationToken);
            var loss = losses.GetValueOrDefault(card.Id);
            var state = CardBlockRules.StateAt(DateTimeOffset.MaxValue, [new CardStatusChange(DateTimeOffset.MinValue, 0, card.Status == CardStatus.Revoked)], loss);
            var profile = contents.ProfileCode is { } code ? names.GetValueOrDefault(code) : null;
            result.Add(new TravellerCard(card.Uid, state, loss?.DeclaredAt, issued.GetValueOrDefault(card.Uid)?.CardUid, contents.ProfileCode,
                profile?.Name, profile?.Nature, contents.ProfileLastServiceDay, contents.CardLastServiceDay,
                [.. contents.Contracts.Where(c => c.LastServiceDay >= today.AddDays(-90))]));
        }
        return Results.Ok(new TravellerCardsResponse(today, holder.FirstName, result));
    }

    private static async Task<IResult> TripsAsync(ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (await FindHolderAsync(user, db, cancellationToken) is not { } holder)
            return NoHolder();
        var trips = await db.EdgePassages.AsNoTracking().Accepted()
            .Where(p => p.OrganizationId == holder.OrganizationId && p.ServiceDay != null && p.SectionId != null
                        && db.CardHolders.Any(l => l.HolderId == holder.HolderId && l.CardId == p.CardId))
            .OrderByDescending(p => p.CorrectedOccurredAt ?? p.OccurredAt).ThenByDescending(p => p.Id).Take(MaxTrips)
            .Select(p => new TravellerTrip(p.CorrectedOccurredAt ?? p.OccurredAt, p.ServiceDay!.Value, p.LineId, p.SectionId!, p.CardUid.Substring(p.CardUid.Length > 4 ? p.CardUid.Length - 4 : 0)))
            .ToListAsync(cancellationToken);
        return Results.Ok(new TravellerTripsResponse(timeProvider.GetUtcNow(), trips));
    }

    private static async Task<IResult> NetworkAsync(ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (await FindHolderAsync(user, db, cancellationToken) is not { } holder)
            return NoHolder();
        var today = clock.ServiceDayOf(timeProvider.GetUtcNow());
        var versions = await db.NetworkLineVersions.AsNoTracking().Include(v => v.Sections)
            .Where(v => v.OrganizationId == holder.OrganizationId && v.EffectiveFrom <= today)
            .Join(db.NetworkLines, v => v.LineId, l => l.Id, (v, l) => new { l.Code, Version = v })
            .ToListAsync(cancellationToken);
        var lines = versions.GroupBy(v => v.Code, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, Version: VersionSchedule.InEffect(g.Select(x => x.Version), today)))
            .Where(l => l.Version is { Status: LineStatuses.Active })
            .Select(l => new TravellerLine(l.Key, l.Version!.Name, l.Version.Mode, l.Version.Color, [.. l.Version.Sections.OrderBy(s => s.Position).Select(s => new TravellerStop(s.Code, s.Name))]))
            .ToList();
        var holidays = HolidaySchedule.Current(await db.PublicHolidayEvents.AsNoTracking().Where(h => h.OrganizationId == holder.OrganizationId).OrderBy(h => h.Id).ToListAsync(cancellationToken));
        var next = holidays.Where(h => h.Key >= today).OrderBy(h => h.Key).Select(h => new TravellerHoliday(h.Key, h.Value)).FirstOrDefault();
        return Results.Ok(new TravellerNetworkResponse(today, lines, next));
    }

    private static async Task<IResult> DeclareLossAsync(
        TravellerLossRequest? request, ClaimsPrincipal user, JanusDbContext db, FinancialTransactionRunner runner,
        ServiceDayClock clock, TimeProvider timeProvider, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        if (await FindHolderAsync(user, db, cancellationToken) is not { } holder)
            return NoHolder();
        var normalized = CardLossEndpoints.NormalizeUid(request?.CardUid);
        var owned = await db.CardHolders.AsNoTracking().AnyAsync(l => l.HolderId == holder.HolderId && db.Cards.Any(c => c.Id == l.CardId && c.Uid == normalized), cancellationToken);
        return owned
            ? await CardLossEndpoints.DeclareAsync(normalized!, new CardLossDeclarationRequest(request!.Reason, request.RequestId), user, runner, clock, timeProvider, loggerFactory)
            : Results.NotFound(new { error = "card_not_found", message = "You have no card with this UID." });
    }

    private sealed record OwnHolder(int OrganizationId, long HolderId, string? FirstName);

    private static async Task<OwnHolder?> FindHolderAsync(ClaimsPrincipal user, JanusDbContext db, CancellationToken cancellationToken) =>
        JanusClaims.GetAccountId(user) is { } accountId
            ? await db.Accounts.AsNoTracking().Where(a => a.Id == accountId && a.HolderId != null)
                .Join(db.Holders, a => a.HolderId, h => (long?)h.Id, (a, h) => new OwnHolder(h.OrganizationId, h.Id, h.FirstName))
                .SingleOrDefaultAsync(cancellationToken)
            : null;

    private static IResult NoHolder() =>
        Results.Json(new { error = "traveller_account_required", message = "This page needs a traveller account." }, statusCode: StatusCodes.Status403Forbidden);
}
