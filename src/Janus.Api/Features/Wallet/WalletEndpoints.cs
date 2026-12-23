using System.Security.Claims;
using Janus.Api.Common;
using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Observability;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Cards;
using Janus.Domain.Wallet;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Wallet;

/// <summary>
/// Journal comptable historique du porte-monnaie retiré au lot 7.3b (ADR-010, R1 et R3) : consultation seule. La recharge
/// (POST /api/cards/{uid}/credits) n'existe plus ; le journal et le solde de la carte sont figés en base (FreezeLegacyWallet).
/// </summary>
public static class WalletEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapWalletEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // LOT-3B / FIN-09 : consultation paginée du journal comptable d'une carte, avec contrôle de réconciliation
        // (isBalanced = somme des mouvements == solde figé). Noms des champs inchangés depuis le lot 7.3b (R3).
        endpoints.MapGet("/api/cards/{uid}/ledger", async (string uid, HttpRequest http, ClaimsPrincipal user, JanusDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(uid) || uid.Length > JanusSchemaLimits.CardUidMaxLength)
                return Results.BadRequest(new { error = "invalid_uid", message = "Valid card UID is required." });

            var normalized = uid.Trim().ToUpperInvariant();
            var card = await db.Cards.AsNoTracking().VisibleTo(user).SingleOrDefaultAsync(c => c.Uid == normalized);
            if (card is null) return Results.NotFound(new { error = "card_not_found" });

            var paging = PageRequest.FromQuery(http.Query);
            var entries = db.WalletLedgerEntries.AsNoTracking().Where(e => e.CardId == card.Id);
            var totalCount = await entries.CountAsync();
            var ledgerSum = await entries.SumAsync(e => (long)e.AmountMillimes);

            var items = await entries
                .OrderByDescending(e => e.Id)
                .Skip(paging.Offset)
                .Take(paging.PageSize)
                .Select(e => new LedgerEntryDto(e.Id, e.EntryType, e.AmountMillimes, e.BalanceAfterMillimes, e.Actor, e.Reason, e.CreatedAt))
                .ToListAsync();

            return Results.Ok(new
            {
                cardUid = card.Uid,
                balanceMillimes = card.BalanceMillimes,
                ledgerSumMillimes = ledgerSum,
                isBalanced = ledgerSum == card.BalanceMillimes,
                items,
                page = paging.Page,
                pageSize = paging.PageSize,
                totalCount,
                totalPages = paging.TotalPages(totalCount)
            });
        }).RequireAuthorization(AccountPermissions.CardsManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);

        return endpoints;
    }
}
