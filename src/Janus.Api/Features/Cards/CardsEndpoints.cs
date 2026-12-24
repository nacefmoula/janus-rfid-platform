using System.Security.Claims;
using Janus.Api.Common;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Observability;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Cards;
using Janus.Domain.Organizations;
using Janus.Domain.Wallet;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Cards;

/// <summary>Administration des cartes : inventaire, détail, audit et mise à jour du statut et du libellé (PUT).</summary>
public static class CardsEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapCardsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // PAG-01: Endpoint administratif paginé pour l'inventaire des cartes (avec filtres recherche et statut, tri déterministe)
        endpoints.MapGet("/api/cards", async (HttpRequest http, ClaimsPrincipal user, JanusDbContext db) =>
        {
            var paging = PageRequest.FromQuery(http.Query);
            var query = db.Cards.AsNoTracking().VisibleTo(user);

            if (http.Query.TryGetValue("status", out var statusStr) && !string.IsNullOrWhiteSpace(statusStr))
            {
                var statusVal = statusStr.ToString().Trim();
                if (!statusVal.Equals("ALL", StringComparison.OrdinalIgnoreCase))
                {
                    if (Enum.TryParse<CardStatus>(statusVal, true, out var parsedStatus))
                    {
                        query = query.Where(c => c.Status == parsedStatus);
                    }
                    else
                    {
                        return Results.BadRequest(new { error = "invalid_status", message = "Invalid status filter. Allowed values: Active, Revoked, ALL." });
                    }
                }
            }

            if (http.Query.TryGetValue("q", out var qStr) && !string.IsNullOrWhiteSpace(qStr))
            {
                if (!ShortText.TryRead(qStr.ToString(), JanusSchemaLimits.CardLabelMaxLength, out var text) || text is null)
                    return Results.BadRequest(new { error = "invalid_search", message = $"q must be 1 to {JanusSchemaLimits.CardLabelMaxLength} visible characters." });
                // Le texte cherché est pris tel quel : « % » et « _ » n'y sont pas des jokers.
                var pattern = $"%{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
                query = query.Where(c => EF.Functions.ILike(c.Uid, pattern, "\\") || EF.Functions.ILike(c.Label, pattern, "\\"));
            }

            var totalCount = await query.CountAsync();

            var items = await query
                .OrderBy(c => c.Uid)
                .Skip(paging.Offset)
                .Take(paging.PageSize)
                .Select(c => new AdminTransitCardDto(
                    c.Uid,
                    c.Status.ToString(),
                    c.Label
                ))
                .ToListAsync();

            return Results.Ok(paging.ToResult(items, totalCount));
        })
            .RequireAuthorization(AccountPermissions.CardsManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/cards/{uid}", async (string uid, HttpRequest http, ClaimsPrincipal user, JanusDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(uid) || uid.Length > JanusSchemaLimits.CardUidMaxLength)
                return Results.BadRequest(new { error = "invalid_uid", message = "Valid card UID is required." });

            var normalized = uid.Trim().ToUpperInvariant();
            var card = await db.Cards.AsNoTracking().VisibleTo(user).SingleOrDefaultAsync(c => c.Uid == normalized);
            if (card is null) return Results.NotFound(new { error = "card_not_found" });

            var (limit, offset) = OffsetRequest.FromQuery(http.Query, defaultLimit: 50, maxLimit: 100);

            // Lot 2a : la fiche lit ensuite le client et les ventes de la carte par société, même pour une carte sans nom.
            var organizationCode = await db.Organizations.AsNoTracking().Where(o => o.Id == card.OrganizationId).Select(o => o.Code).SingleAsync();

            var totalTxs = await db.FareTransactions.AsNoTracking().CountAsync(t => t.CardId == card.Id);

            var txs = await db.FareTransactions.AsNoTracking()
                .Where(t => t.CardId == card.Id)
                .OrderByDescending(t => t.CreatedAt)
                .ThenByDescending(t => t.Id)
                .Skip(offset)
                .Take(limit)
                .Select(t => new { t.Id, t.TerminalId, t.EventId, t.AmountMillimes, t.BalanceAfterMillimes, t.CreatedAt })
                .ToListAsync();

            return Results.Ok(new
            {
                card.Uid,
                organizationCode,
                status = card.Status.ToString(),
                card.Label,
                card.BalanceMillimes,
                transactionsCount = totalTxs,
                limit,
                offset,
                transactions = txs
            });
            // JANUS-SEC-002: L'accès aux détails financiers et à l'historique complet est strictement restreint aux administrateurs
        }).RequireAuthorization(AccountPermissions.CardsServe).RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/cards/{uid}/audit", async (string uid, HttpRequest http, ClaimsPrincipal user, JanusDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(uid) || uid.Length > JanusSchemaLimits.CardUidMaxLength)
                return Results.BadRequest(new { error = "invalid_uid", message = "Valid card UID is required." });

            var normalized = uid.Trim().ToUpperInvariant();
            var card = await db.Cards.AsNoTracking().VisibleTo(user).SingleOrDefaultAsync(c => c.Uid == normalized);
            if (card is null) return Results.NotFound(new { error = "card_not_found" });

            var paging = PageRequest.FromQuery(http.Query);

            var totalAudits = await db.CardAuditLogs.AsNoTracking().CountAsync(a => a.CardUid == normalized);

            var audits = await db.CardAuditLogs.AsNoTracking()
                .Where(a => a.CardUid == normalized)
                .OrderByDescending(a => a.CreatedAt)
                .ThenByDescending(a => a.Id)
                .Skip(paging.Offset)
                .Take(paging.PageSize)
                .Select(a => new CardAuditLogDto(
                    a.Id,
                    a.Action,
                    a.PreviousBalanceMillimes,
                    a.NewBalanceMillimes,
                    a.PreviousStatus,
                    a.NewStatus,
                    a.Reason,
                    a.Actor,
                    a.CreatedAt
                ))
                .ToListAsync();

            return Results.Ok(new
            {
                cardUid = normalized,
                items = audits,
                page = paging.Page,
                pageSize = paging.PageSize,
                totalCount = totalAudits,
                totalPages = paging.TotalPages(totalAudits)
            });
        }).RequireAuthorization(AccountPermissions.AuditRead).RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapPut("/api/cards/{uid}", UpdateCardAsync)
            .RequireAuthorization(AccountPermissions.CardsManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        return endpoints;
    }

    private static readonly FinancialOperationMessages UpdateMessages = new(
        Busy: "The card record is temporarily locked by a concurrent operation. Please retry.",
        TransientConflictPersisted: "Temporary transactional conflict persisted after retries. Please retry.",
        RetriesExhausted: "Unable to complete card update after bounded retries.");

    /// <summary>
    /// Lot 7.3b (ADR-010, R2) : statut, libellé et motif d'une carte existante. Plus de solde (400 wallet_removed) ni de
    /// création (404 card_not_found) : une carte ne naît que d'une vente CARD_ISSUE au guichet.
    /// </summary>
    private static async Task<IResult> UpdateCardAsync(
        string uid,
        CardUpdateRequest request,
        ClaimsPrincipal user,
        FinancialTransactionRunner runner,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger(typeof(CardsEndpoints));

        if (string.IsNullOrWhiteSpace(uid) || uid.Length > JanusSchemaLimits.CardUidMaxLength)
            return Results.BadRequest(new { error = "invalid_uid", message = "Valid card UID is required." });

        if (request.BalanceMillimes is not null || request.ExpectedBalanceMillimes is not null)
        {
            return Results.BadRequest(new
            {
                error = "wallet_removed",
                message = "Cards no longer carry money: balanceMillimes and expectedBalanceMillimes are not accepted. Only status, label and reason can change."
            });
        }

        // LOT-3A / INP-01 : bornes alignées sur le schéma (Cards.Label varchar(120), CardAuditLogs.Reason varchar(256)).
        // Sans ce contrôle, PostgreSQL lève 22001 (string_data_right_truncation) et l'API répond 500 au lieu de 400.
        if (!ShortText.TryRead(request.Label, JanusSchemaLimits.CardLabelMaxLength, out _))
            return Results.BadRequest(new { error = "invalid_label", message = $"Label must not exceed {JanusSchemaLimits.CardLabelMaxLength} visible characters." });

        if (request.Reason is not null && request.Reason.Trim().Length > JanusSchemaLimits.AuditReasonMaxLength)
            return Results.BadRequest(new { error = "invalid_reason", message = $"Reason must not exceed {JanusSchemaLimits.AuditReasonMaxLength} characters." });

        // Validation stricte du statut si fourni (uniquement Active ou Revoked, insensible à la casse)
        CardStatus? requestedStatus = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var s = request.Status.Trim();
            if (s.Equals("Active", StringComparison.OrdinalIgnoreCase))
                requestedStatus = CardStatus.Active;
            else if (s.Equals("Revoked", StringComparison.OrdinalIgnoreCase))
                requestedStatus = CardStatus.Revoked;
            else
                return Results.BadRequest(new { error = "invalid_status", message = "Status must be 'Active' or 'Revoked'." });
        }

        // LOT-5A : organisation émettrice (format validé avant toute transaction).
        var requestedOrganizationCode = OrganizationCodes.Normalize(request.OrganizationCode);
        if (requestedOrganizationCode is not null && !OrganizationCodes.IsValidOrganizationCode(requestedOrganizationCode))
            return Results.BadRequest(new { error = "invalid_organization_code", message = "Invalid organization code." });

        var normalized = uid.Trim().ToUpperInvariant();
        var actor = user.Identity?.Name ?? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "ADMIN";

        return await runner.ExecuteAsync(new FinancialOperation
        {
            Name = "card_update",
            CorrelationKey = $"card={normalized}",
            Messages = UpdateMessages,
            ExecuteAsync = async (db, _) =>
            {
                var card = await db.Cards.FromSqlInterpolated($"SELECT * FROM \"Cards\" WHERE \"Uid\" = {normalized} FOR UPDATE").SingleOrDefaultAsync();
                if (card is null || !JanusClaims.CanSee(user, card.OrganizationId))
                {
                    return FinancialStep.Abort(Results.NotFound(new
                    {
                        error = "card_not_found",
                        message = "Unknown card. A card is issued only by a CARD_ISSUE sale at a counter."
                    }));
                }

                // LOT-5A : une carte existante ne change jamais d'organisation.
                int? requestedOrganizationId = null;
                if (requestedOrganizationCode is not null)
                {
                    requestedOrganizationId = await db.Organizations.AsNoTracking().Where(o => o.Code == requestedOrganizationCode).Select(o => (int?)o.Id).SingleOrDefaultAsync();
                    if (requestedOrganizationId is null)
                        return FinancialStep.Abort(Results.NotFound(new { error = "organization_not_found" }));
                }

                // Un compte rattaché à une société n'arrive jamais ici pour la carte d'une autre : il a déjà reçu 404 (ADR-011).
                if (CardOrganizationPolicy.ValidateForExistingCard(requestedOrganizationId, card.OrganizationId) == CardOrganizationRejection.OrganizationMismatch)
                    return FinancialStep.Abort(Results.Conflict(new { error = "organization_mismatch", message = "A card never changes organization." }));

                // LOT-7.2b-2 (H9) : une carte déclarée perdue ou volée reste en opposition (trigger en base) ; sans ce contrôle,
                // le trigger lèverait 23000 et l'API répondrait 500.
                if (requestedStatus == CardStatus.Active && await db.CardLossDeclarations.AsNoTracking().AnyAsync(d => d.CardId == card.Id))
                {
                    return FinancialStep.Abort(Results.Conflict(new
                    {
                        error = "card_declared_lost",
                        message = "This card is declared lost or stolen: it stays revoked. Issue a replacement card at a counter."
                    }));
                }

                var prevStatus = card.Status.ToString();
                card.Status = requestedStatus ?? card.Status;
                if (!string.IsNullOrEmpty(request.Label))
                    card.Label = request.Label;

                var auditReason = string.IsNullOrWhiteSpace(request.Reason) ? "Admin status/label update" : request.Reason.Trim();

                // Traçabilité d'audit avec identité réelle persistée (SEC-06). Les colonnes de solde de l'audit sont obligatoires :
                // elles recopient le solde historique figé (lot 7.3b), jamais modifié.
                db.CardAuditLogs.Add(new CardAuditLog
                {
                    OrganizationId = card.OrganizationId,
                    CardUid = normalized,
                    Action = "ADMIN_CARD_UPDATED",
                    PreviousBalanceMillimes = card.BalanceMillimes,
                    NewBalanceMillimes = card.BalanceMillimes,
                    PreviousStatus = prevStatus,
                    NewStatus = card.Status.ToString(),
                    Reason = auditReason,
                    Actor = actor,
                    CreatedAt = timeProvider.GetUtcNow()
                });

                return FinancialStep.Commit(() =>
                {
                    // Journalisation sans secrets ni UID de carte (donnée pseudonyme depuis le lien carte-porteur,
                    // REGLES_METIER §8.9) : la carte se retrouve par CardAuditLogs, écrit dans la même transaction.
                    if (logger.IsEnabled(LogLevel.Information))
                    {
                        logger.LogInformation("Admin card update: status={OldStat}->{NewStat}, reason={Reason}, actor={Actor}",
                            prevStatus, card.Status, auditReason, actor);
                    }

                    return Results.Ok(new
                    {
                        card.Uid,
                        status = card.Status.ToString(),
                        card.Label
                    });
                });
            }
        });
    }
}
