using System.Globalization;
using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Observability;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain;
using Janus.Domain.Cards;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Cards;

/// <summary>Déclaration de perte ou de vol (corps de <c>POST /api/cards/{uid}/loss-declarations</c>).</summary>
/// <param name="Reason">LOST ou STOLEN.</param>
/// <param name="RequestId">Identifiant de la demande, généré par le client (idempotence).</param>
public sealed record CardLossDeclarationRequest(string? Reason, Guid RequestId);

/// <summary>Déclaration enregistrée, avec le plan de reconstitution du jour.</summary>
public sealed record CardLossDeclarationResponse(
    string CardUid,
    string Reason,
    Guid RequestId,
    DateTimeOffset DeclaredAt,
    DateOnly ServiceDay,
    bool Duplicate,
    ReplacementPlanDto Plan);

/// <summary>
/// Perte et vol (lot 7.2b-2, ADR-010 §2.7, décisions H7 à H10 et H14) : l'administrateur seul déclare une carte perdue ou
/// volée. La déclaration met la carte en opposition, sans toucher au porte-monnaie, et rend l'opposition irréversible ; elle
/// renvoie le plan de reconstitution, aussi consultable ensuite.
/// </summary>
public static class CardLossEndpoints
{
    private const string OperationName = "card_loss_declaration";
    private const int ActorMaxLength = 64; // CardAuditLogs.Actor et CardLossDeclarations.Actor

    private static readonly FinancialOperationMessages Messages = new(
        Busy: "The card record is temporarily locked by a concurrent operation. Please retry with the same requestId.",
        TransientConflictPersisted: "Temporary transactional conflict persisted after retries. Please retry with the same requestId.",
        RetriesExhausted: "Unable to record the declaration after bounded retries. Please retry with the same requestId.",
        CommitNotPersisted: "The declaration could not be committed. Please retry with the same requestId.",
        ReconciliationFailed: "The declaration commit state is ambiguous. Please retry with the same requestId.");

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapCardLossEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/cards/{uid}/loss-declarations", DeclareAsync)
            .RequireAuthorization(AccountPermissions.CardsServe)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet("/api/cards/{uid}/replacement-plan", PlanAsync)
            .RequireAuthorization(AccountPermissions.CardsServe)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet("/api/organizations/{organizationCode}/replacements/incomplete", IncompleteAsync)
            .RequireAuthorization(AccountPermissions.CardsServe)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    /// <summary>Déclare une carte visible par l'appelant ; la route du voyageur l'appelle après avoir vérifié que la carte est la sienne.</summary>
    internal static async Task<IResult> DeclareAsync(
        string uid,
        CardLossDeclarationRequest? request,
        ClaimsPrincipal user,
        FinancialTransactionRunner runner,
        ServiceDayClock clock,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
    {
        if (NormalizeUid(uid) is not { } normalized)
            return Results.BadRequest(new { error = "invalid_uid", message = "Valid card UID is required." });
        if (request is null || request.RequestId == Guid.Empty)
            return Results.BadRequest(new { error = "invalid_request_id", message = "A client-generated requestId (UUID) is required." });
        var reason = request.Reason?.Trim().ToUpperInvariant();
        if (reason is null || !CardLossReasons.All.Contains(reason))
            return Results.BadRequest(new { error = "invalid_reason", message = "reason must be LOST or STOLEN." });

        var actor = user.Identity?.Name ?? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "ADMIN";
        if (actor.Length > ActorMaxLength)
            actor = actor[..ActorMaxLength];
        var logger = loggerFactory.CreateLogger(typeof(CardLossEndpoints));
        var requestId = request.RequestId;

        // Rejeu : même requestId sur la même carte avec le même motif → réponse d'origine ; autre carte ou autre motif → 409.
        async Task<IResult?> FindCommittedAsync(JanusDbContext db)
        {
            var card = await db.Cards.AsNoTracking().VisibleTo(user).Where(c => c.Uid == normalized).Select(c => new { c.Id, c.OrganizationId }).SingleOrDefaultAsync();
            if (card is null)
                return null;
            var stored = await db.CardLossDeclarations.AsNoTracking()
                .SingleOrDefaultAsync(d => d.OrganizationId == card.OrganizationId && d.RequestId == requestId);
            if (stored is null)
                return null;
            if (stored.CardId != card.Id || stored.Reason != reason)
                return Results.Conflict(new { error = "idempotency_conflict", message = "requestId already used with a different declaration." });
            var plan = await ReplacementPlans.LoadAsync(db, card.OrganizationId, card.Id, clock.ServiceDayOf(timeProvider.GetUtcNow()), CancellationToken.None);
            return Results.Ok(new CardLossDeclarationResponse(normalized, stored.Reason, stored.RequestId, stored.DeclaredAt, stored.ServiceDay, Duplicate: true, plan!));
        }

        return await runner.ExecuteAsync(new FinancialOperation
        {
            Name = OperationName,
            CorrelationKey = $"requestId={requestId}",
            Messages = Messages,
            FindCommittedAsync = FindCommittedAsync,
            ExecuteAsync = async (db, attempt) =>
            {
                // H14 : verrou de la ligne de la carte ; l'index unique (CardId) reste le dernier rempart. Une déclaration
                // concurrente sur la même carte (ou sous le même requestId) est rejouée une fois et relit sous verrou.
                attempt.RetryOnceOnUniqueViolation = true;
                var card = await db.Cards.FromSqlInterpolated($"SELECT * FROM \"Cards\" WHERE \"Uid\" = {normalized} FOR UPDATE").SingleOrDefaultAsync();
                if (card is null || !JanusClaims.CanSee(user, card.OrganizationId))
                    return FinancialStep.Abort(Results.NotFound(new { error = "card_not_found" }));

                var existing = await db.CardLossDeclarations.AsNoTracking().SingleOrDefaultAsync(d => d.CardId == card.Id);
                if (existing is not null && existing.RequestId != requestId)
                    return FinancialStep.Abort(Results.Conflict(new { error = "card_already_declared", message = "This card is already declared lost or stolen." }));
                if (existing is not null || await db.CardLossDeclarations.AsNoTracking().AnyAsync(d => d.OrganizationId == card.OrganizationId && d.RequestId == requestId))
                    return FinancialStep.Abort((await FindCommittedAsync(db))!);

                var now = timeProvider.GetUtcNow();
                var serviceDay = clock.ServiceDayOf(now);
                var previousStatus = card.Status;
                card.Status = CardStatus.Revoked;
                db.CardLossDeclarations.Add(new CardLossDeclaration
                {
                    OrganizationId = card.OrganizationId,
                    CardId = card.Id,
                    Reason = reason,
                    RequestId = requestId,
                    DeclaredAt = now,
                    ServiceDay = serviceDay,
                    Actor = actor,
                });
                // Audit de la carte : opposition, solde inchangé (le porte-monnaie n'est pas touché).
                db.CardAuditLogs.Add(new CardAuditLog
                {
                    OrganizationId = card.OrganizationId,
                    CardUid = card.Uid,
                    Action = CardLossAuditActions.Declared,
                    PreviousBalanceMillimes = card.BalanceMillimes,
                    NewBalanceMillimes = card.BalanceMillimes,
                    PreviousStatus = previousStatus.ToString(),
                    NewStatus = card.Status.ToString(),
                    Reason = reason,
                    Actor = actor,
                    CreatedAt = now,
                });
                await db.SaveChangesAsync();
                var plan = await ReplacementPlans.LoadAsync(db, card.OrganizationId, card.Id, serviceDay, CancellationToken.None);

                return FinancialStep.Commit(() =>
                {
                    CardLossMetrics.RecordOpposition(reason);
                    // Sans UID de carte (donnée pseudonyme, README §16, risque 14) : le requestId retrouve la déclaration.
                    if (logger.IsEnabled(LogLevel.Information))
                        logger.LogInformation("Card declared lost or stolen: reason={Reason}, requestId={RequestId}, actor={Actor}", reason, requestId, actor);
                    return Results.Created($"/api/cards/{normalized}/replacement-plan",
                        new CardLossDeclarationResponse(normalized, reason, requestId, now, serviceDay, Duplicate: false, plan!));
                });
            },
            ReconcileAmbiguousCommitAsync = async (db, _) =>
            {
                var committed = await FindCommittedAsync(db);
                if (committed is not null)
                    JanusMetrics.RecordDbTransactionEvent(OperationName, "ambiguous_commit_recovered");
                return committed;
            },
        });
    }

    private static async Task<IResult> PlanAsync(string uid, ClaimsPrincipal user, JanusDbContext db, ServiceDayClock clock, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (NormalizeUid(uid) is not { } normalized)
            return Results.BadRequest(new { error = "invalid_uid", message = "Valid card UID is required." });
        var card = await db.Cards.AsNoTracking().VisibleTo(user).Where(c => c.Uid == normalized).Select(c => new { c.Id, c.OrganizationId }).SingleOrDefaultAsync(cancellationToken);
        if (card is null)
            return Results.NotFound(new { error = "card_not_found" });
        var plan = await ReplacementPlans.LoadAsync(db, card.OrganizationId, card.Id, clock.ServiceDayOf(timeProvider.GetUtcNow()), cancellationToken);
        return plan is null
            ? Results.Conflict(new { error = "card_not_declared", message = "A replacement plan exists only for a card declared lost or stolen." })
            : Results.Ok(plan);
    }

    // Guichet guidé 1b-2 : le client suit nextAfter jusqu'à null, même après une page vide.
    private static async Task<IResult> IncompleteAsync(string organizationCode, string? after, JanusDbContext db, ServiceDayClock clock, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var cursor = 0L;
        if (!string.IsNullOrEmpty(after) && (!long.TryParse(after, NumberStyles.None, CultureInfo.InvariantCulture, out cursor) || cursor < 1))
            return Results.BadRequest(new { error = "invalid_after", message = "after must be a positive identifier." });
        return Results.Ok(await ReplacementPlans.IncompleteAsync(db, organization.Id, cursor, clock.ServiceDayOf(timeProvider.GetUtcNow()), cancellationToken));
    }

    /// <summary>UID normalisé (majuscules, sans espaces), ou null s'il est vide ou trop long.</summary>
    internal static string? NormalizeUid(string? uid) =>
        string.IsNullOrWhiteSpace(uid) || uid.Trim().Length > JanusSchemaLimits.CardUidMaxLength ? null : uid.Trim().ToUpperInvariant();
}

/// <summary>Métrique des oppositions (H15) : label borné au motif (LOST, STOLEN), jamais de carte.</summary>
public static class CardLossMetrics
{
    private static readonly System.Diagnostics.Metrics.Counter<long> Oppositions = JanusMetrics.Meter.CreateCounter<long>(
        "janus_card_oppositions_total", unit: "{card}", description: "Cartes déclarées perdues ou volées, par motif");

    /// <summary>Compte une déclaration nouvellement enregistrée.</summary>
    public static void RecordOpposition(string reason)
    {
        if (CardLossReasons.All.Contains(reason))
            Oppositions.Add(1, new KeyValuePair<string, object?>("reason", reason));
    }
}
