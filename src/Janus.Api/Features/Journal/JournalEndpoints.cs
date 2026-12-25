using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Passes;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Journal;

/// <summary>Ligne du journal de la société.</summary>
/// <param name="Id">Rang dans son registre ; absent pour le référentiel, tenu dans plusieurs tables.</param>
/// <param name="At">Heure.</param>
/// <param name="Action">Code de l'action.</param>
/// <param name="Subject">Ce qui a changé : carte, équipement, identifiant de compte, numéro de client ou code du référentiel.</param>
/// <param name="Actor">Auteur.</param>
/// <param name="Reason">Motif, s'il y en a un.</param>
/// <param name="ReceivedAt">Heure de réception d'un acte fait sans réseau et envoyé plus tard ; absente sinon.</param>
public sealed record JournalEntry(long? Id, DateTimeOffset At, string Action, string Subject, string Actor, string? Reason, DateTimeOffset? ReceivedAt = null);

/// <summary>
/// Journal de la société, registre par registre, du plus récent au plus ancien. Un client n'y figure que par son numéro : son nom
/// n'est écrit dans aucun registre.
/// </summary>
public static class JournalEndpoints
{
    /// <summary>Taille de page maximale.</summary>
    public const int MaxLimit = 100;
    private const int DefaultLimit = 50;

    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapJournalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/organizations/{organizationCode}/journal/{register}", ReadAsync)
            .RequireAuthorization(AccountPermissions.AuditRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> ReadAsync(string organizationCode, string register, int? limit, long? afterId, JanusDbContext db, CancellationToken cancellationToken)
    {
        var size = limit ?? DefaultLimit;
        if (size is < 1 or > MaxLimit)
            return Results.BadRequest(new { error = "invalid_limit", message = $"limit must be between 1 and {MaxLimit}." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var before = afterId ?? long.MaxValue;
        var entries = register switch
        {
            "cards" => db.CardAuditLogs.AsNoTracking().Where(a => a.OrganizationId == organization.Id && a.Id < before)
                .OrderByDescending(a => a.Id).Select(a => new JournalEntry(a.Id, a.CreatedAt, a.Action, a.CardUid, a.Actor, a.Reason, null)),
            "holders" => db.HolderAuditLogs.AsNoTracking().Where(a => a.OrganizationId == organization.Id && a.Id < before)
                .OrderByDescending(a => a.Id).Select(a => new JournalEntry(a.Id, a.CreatedAt, a.Action, a.HolderId.ToString(), a.CreatedBy, a.ReasonCode, null)),
            "equipment" => db.TerminalAuditLogs.AsNoTracking().Where(a => a.OrganizationId == organization.Id && a.Id < before)
                .OrderByDescending(a => a.Id).Select(a => new JournalEntry(a.Id, a.CreatedAt, a.Action, a.TerminalCode, a.Actor, a.Reason, null)),
            "accounts" => db.AccountAuditLogs.AsNoTracking().Where(a => a.OrganizationId == organization.Id && a.Id < before)
                .OrderByDescending(a => a.Id).Select(a => new JournalEntry(a.Id, a.CreatedAt, a.Action, db.Accounts.Where(x => x.Id == a.AccountId).Select(x => x.Login).Single(), a.Actor, a.Reason, null)),
            // Une carte contrôlée n'est désignée que par la fin de son numéro : ce registre suit les contrôleurs, pas les voyageurs.
            "inspections" => db.InspectionChecks.AsNoTracking().Where(c => c.OrganizationId == organization.Id && c.Id < before)
                .OrderByDescending(c => c.Id).Select(c => new JournalEntry(c.Id, c.CheckedAt, c.Accepted ? "CHECK_ACCEPTED" : "CHECK_REFUSED",
                    c.CardUid.Substring(c.CardUid.Length > 4 ? c.CardUid.Length - 4 : 0) + " " + c.LineCode + " " + c.SectionCode,
                    db.Accounts.Where(a => a.Id == c.AccountId).Select(a => a.Login).Single(), c.Reason, c.ReceivedAt)),
            "pass-inspections" => db.PassChecks.AsNoTracking().Where(c => c.OrganizationId == organization.Id && c.Id < before)
                .OrderByDescending(c => c.Id).Select(c => new JournalEntry(c.Id, c.CheckedAt, c.Reason == PassReasons.Valid ? "CHECK_ACCEPTED" : "CHECK_REFUSED",
                    (c.PassId == null ? "?" : c.PassId.ToString()) + " " + c.LineCode + " " + c.SectionCode, db.Accounts.Where(a => a.Id == c.AccountId).Select(a => a.Login).Single(), c.Reason, c.ReceivedAt)),
            "referential" => Referential(db, organization.Id),
            _ => null
        };
        if (entries is null)
            return Results.NotFound(new { error = "register_not_found", message = "register must be cards, holders, equipment, accounts, inspections or referential." });
        var items = await entries.Take(size + 1).ToListAsync(cancellationToken);
        var hasMore = items.Count > size;
        if (hasMore)
            items.RemoveAt(items.Count - 1);
        return Results.Ok(new { items, limit = size, nextAfterId = hasMore ? items[^1].Id : null });
    }

    /// <summary>Publications récentes du référentiel, toutes tables confondues.</summary>
    private static IQueryable<JournalEntry> Referential(JanusDbContext db, int organizationId) =>
        db.NetworkLineVersions.Where(v => v.OrganizationId == organizationId)
            .Select(v => new { At = v.CreatedAt, Action = "LINE_PUBLISHED", Subject = db.NetworkLines.Where(l => l.Id == v.LineId).Select(l => l.Code).Single(), Actor = v.CreatedBy, v.Reason })
            .Concat(db.ProfileVersions.Where(v => v.OrganizationId == organizationId)
                .Select(v => new { At = v.CreatedAt, Action = "PROFILE_PUBLISHED", Subject = db.Profiles.Where(p => p.Id == v.ProfileId).Select(p => p.Code).Single(), Actor = v.CreatedBy, v.Reason }))
            .Concat(db.Products.Where(p => p.OrganizationId == organizationId)
                .Select(p => new { At = p.CreatedAt, Action = "PRODUCT_CREATED", Subject = p.Code, Actor = p.CreatedBy, p.Reason }))
            .Concat(db.PriceGrids.Where(g => g.OrganizationId == organizationId)
                .Select(g => new { At = g.CreatedAt, Action = "PRICE_GRID_PUBLISHED", Subject = g.Version.ToString(), Actor = g.CreatedBy, g.Reason }))
            .Concat(db.PublicHolidayEvents.Where(h => h.OrganizationId == organizationId)
                .Select(h => new { At = h.CreatedAt, Action = "HOLIDAY_" + h.Action, Subject = h.Name, Actor = h.CreatedBy, h.Reason }))
            .Concat(db.ArabicNames.Where(n => n.OrganizationId == organizationId)
                .Select(n => new { At = n.CreatedAt, Action = n.Arabic == null ? "ARABIC_NAME_REMOVED" : "ARABIC_NAME_SAVED", Subject = n.Name, Actor = n.CreatedBy, Reason = n.Arabic ?? "" }))
            .OrderByDescending(e => e.At).ThenBy(e => e.Subject)
            .Select(e => new JournalEntry(null, e.At, e.Action, e.Subject, e.Actor, e.Reason, null));
}
