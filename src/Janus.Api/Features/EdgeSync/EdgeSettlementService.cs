using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.EdgeSync;
using Janus.Domain.Wallet;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.EdgeSync;

/// <summary>Bilan du règlement d'une carte.</summary>
/// <param name="Settled">Le règlement a abouti (éventuellement sans rien à écrire).</param>
/// <param name="Outcomes">Résultats écrits (<see cref="EdgeSettlementOutcomes"/>).</param>
/// <param name="WaitingForCounter">Compteur manquant encore attendu, ou null.</param>
public sealed record EdgeCardSettlement(bool Settled, IReadOnlyList<string> Outcomes, long? WaitingForCounter);

/// <summary>
/// Règlement des écritures carte sur le compte miroir (lot 6A.2, ADR-009 §3.1, décisions S1 à S9). Une
/// transaction par carte, sous <c>SELECT … FOR NO KEY UPDATE</c> de la carte : deux lots de la même carte reçus en
/// même temps par deux bornes se règlent l'un après l'autre, et le second relit la suite après le verrou.
/// Le calcul est fait par <see cref="EdgeSettlementPlanner"/> ; ce service charge et écrit.
/// </summary>
public sealed class EdgeSettlementService(
    IServiceScopeFactory scopeFactory,
    EdgeSyncSettings settings,
    TimeProvider timeProvider,
    ILogger<EdgeSettlementService> logger)
{
    /// <summary>Acteur des ajustements et crédits écrits par le règlement (les débits portent le code de la borne).</summary>
    public const string Actor = "EDGE_SETTLEMENT";

    /// <summary>Nombre maximal de cartes réglées par passage de la tâche périodique.</summary>
    public const int MaxCardsPerSweep = 1000;

    private const string OperationName = "edge_settlement";
    private const string Confirmed = "CONFIRMED";
    private const string Valid = "VALID";

    private static readonly FinancialOperationMessages Messages = new(
        Busy: "Card is locked by a concurrent operation; the settlement will be retried.",
        TransientConflictPersisted: "Temporary transactional conflict persisted; the settlement will be retried.",
        RetriesExhausted: "Unable to settle the card after bounded retries; the settlement will be retried.");

    /// <summary>Règle les cartes touchées par un lot (S1). Un échec ne fait pas échouer le lot : la tâche périodique reprend.</summary>
    public async Task SettleBatchAsync(string terminalId, Guid batchId)
    {
        List<int> cardIds;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
            cardIds = await Settleable(db)
                .Where(p => p.TerminalId == terminalId && p.BatchId == batchId)
                .Select(p => p.CardId!.Value)
                .Distinct()
                .OrderBy(id => id)
                .ToListAsync();
        }
        foreach (var cardId in cardIds)
            await SettleCardAsync(cardId);
    }

    /// <summary>
    /// Tâche périodique (S7) : règle toutes les cartes qui ont des écritures en attente, ce qui comble les trous
    /// arrivés à échéance et rattrape les règlements interrompus. Retourne le nombre de cartes examinées.
    /// </summary>
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        List<int> cardIds;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
            cardIds = await Settleable(db)
                .Select(p => p.CardId!.Value)
                .Distinct()
                .OrderBy(id => id)
                .Take(MaxCardsPerSweep)
                .ToListAsync(cancellationToken);
        }
        foreach (var cardId in cardIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SettleCardAsync(cardId);
        }
        return cardIds.Count;
    }

    /// <summary>Règle une carte : toutes ses écritures en attente, dans l'ordre de son compteur.</summary>
    public async Task<EdgeCardSettlement> SettleCardAsync(int cardId)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var runner = scope.ServiceProvider.GetRequiredService<FinancialTransactionRunner>();
            var response = await runner.ExecuteAsync(new FinancialOperation
            {
                Name = OperationName,
                CorrelationKey = $"cardId={cardId}",
                Messages = Messages,
                ExecuteAsync = (db, _) => ExecuteAsync(db, cardId),
            });
            if (response is SettlementResult result)
                return result.Settlement;
            logger.LogWarning("Edge settlement deferred: cardId={CardId}, the periodic task will retry.", cardId);
        }
#pragma warning disable CA1031 // Le règlement ne fait jamais échouer la réception : la tâche périodique reprend.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Edge settlement failed: cardId={CardId}, the periodic task will retry.", cardId);
        }
        return new EdgeCardSettlement(false, [], null);
    }

    private async Task<FinancialStep> ExecuteAsync(JanusDbContext db, int cardId)
    {
        // FOR NO KEY UPDATE : sérialise les règlements de la carte entre eux et avec les opérations en ligne (FOR UPDATE),
        // sans bloquer l'enregistrement concurrent de ses passages (clé étrangère EdgePassages -> Cards, verrou KEY SHARE).
        var card = await db.Cards.FromSqlInterpolated($"SELECT * FROM \"Cards\" WHERE \"Id\" = {cardId} FOR NO KEY UPDATE").SingleOrDefaultAsync();
        if (card is null)
            return FinancialStep.Abort(new SettlementResult(new EdgeCardSettlement(true, [], null)));

        // Lus après le verrou : un règlement concurrent de la même carte est déjà engagé et visible.
        var candidates = await Settleable(db)
            .Where(p => p.CardId == cardId)
            .Select(p => new SettlementCandidate
            {
                EdgePassageId = p.Id,
                TerminalId = p.TerminalId,
                EventId = p.EventId,
                Counter = p.CardTransactionCounter!.Value,
                WalletBeforeMillimes = p.WalletBeforeMillimes!.Value,
                WalletAfterMillimes = p.WalletAfterMillimes!.Value,
                DebitMillimes = p.DebitMillimes,
                HasAppliedActions = p.AppliedActionNumbers.Length > 0,
                ReceivedAt = p.ReceivedAt,
            })
            .ToListAsync();
        if (candidates.Count == 0)
            return FinancialStep.Abort(new SettlementResult(new EdgeCardSettlement(true, [], null)));

        var settlements = db.EdgeSettlements.AsNoTracking().Where(s => s.CardId == cardId);
        var head = await settlements
            .Where(s => s.Outcome == EdgeSettlementOutcomes.Posted || s.Outcome == EdgeSettlementOutcomes.GapClosed)
            .MaxAsync(s => (long?)s.Counter) ?? 0;
        var counters = candidates.Select(c => c.Counter).Distinct().ToList();
        var occupied = await settlements
            .Where(s => (s.Outcome == EdgeSettlementOutcomes.Posted || s.Outcome == EdgeSettlementOutcomes.LateAfterGap) && counters.Contains(s.Counter))
            .Select(s => s.Counter)
            .ToListAsync();
        var drift = await DriftOriginAsync(db, cardId, settlements);

        var now = timeProvider.GetUtcNow();
        var plan = EdgeSettlementPlanner.Plan(cardId, new SettlementChainState(head, card.BalanceMillimes, occupied.ToHashSet(), drift),
            candidates, now, settings.CounterGapDeadline);
        if (plan.Steps.Count == 0)
            return FinancialStep.Abort(new SettlementResult(new EdgeCardSettlement(true, [], plan.WaitingForCounter)));

        var rows = new List<EdgeSettlement>();
        foreach (var step in plan.Steps)
        {
            foreach (var movement in step.Movements)
                Write(db, card, step.Passage, movement, now);
            rows.Add(new EdgeSettlement
            {
                OrganizationId = card.OrganizationId,
                CardId = card.Id,
                CardUid = card.Uid,
                Outcome = step.Outcome,
                Counter = step.Counter,
                GapFromCounter = step.GapFromCounter,
                EdgePassageId = step.Outcome == EdgeSettlementOutcomes.GapClosed ? null : step.Passage.EdgePassageId,
                DebitMillimes = step.DebitMillimes,
                CreditMillimes = step.CreditMillimes,
                AdjustmentMillimes = step.AdjustmentMillimes,
                AdjustmentReason = step.AdjustmentReason,
                MirrorBeforeMillimes = step.MirrorBeforeMillimes,
                MirrorAfterMillimes = step.MirrorAfterMillimes,
                SettledAt = now,
            });
            if (step.AnomalyType is { } type)
            {
                db.EdgeAnomalies.Add(new EdgeAnomaly
                {
                    OrganizationId = card.OrganizationId,
                    Type = type,
                    TerminalId = step.Passage.TerminalId,
                    EdgePassageId = step.Passage.EdgePassageId,
                    EventId = step.Passage.EventId,
                    CardUid = card.Uid,
                    Detail = step.AnomalyDetail,
                    DetectedAt = now,
                });
            }
        }
        if (card.BalanceMillimes != plan.MirrorMillimes)
            throw new InvalidOperationException("The settlement plan and the written movements disagree on the mirror balance.");

        await db.SaveChangesAsync();
        // Repère du journal : toute écriture de la carte au-delà vient d'ailleurs (mouvement en ligne, S5 §5).
        var watermark = await db.WalletLedgerEntries.Where(l => l.CardId == cardId).MaxAsync(l => (long?)l.Id) ?? 0;
        foreach (var row in rows)
            row.LedgerWatermark = watermark;
        db.EdgeSettlements.AddRange(rows);

        var outcomes = plan.Steps.Select(s => s.Outcome).ToList();
        var anomalies = plan.Steps.Where(s => s.AnomalyType is not null).Select(s => s.AnomalyType!).ToList();
        return FinancialStep.Commit(() =>
        {
            foreach (var outcome in outcomes)
                EdgeSyncMetrics.RecordSettlement(outcome);
            foreach (var type in anomalies)
                EdgeSyncMetrics.RecordAnomaly(type);
            return new SettlementResult(new EdgeCardSettlement(true, outcomes, plan.WaitingForCounter));
        });
    }

    private static void Write(JanusDbContext db, Janus.Domain.Cards.TransitCard card, SettlementCandidate passage, SettlementMovement movement, DateTimeOffset now)
    {
        card.ApplyMirrorMovement(movement.AmountMillimes);
        var isFare = movement.EntryType == LedgerEntryTypes.FareDebit;
        db.WalletLedgerEntries.Add(new WalletLedgerEntry
        {
            OrganizationId = card.OrganizationId,
            CardId = card.Id,
            CardUid = card.Uid,
            EntryType = movement.EntryType,
            AmountMillimes = movement.AmountMillimes,
            BalanceAfterMillimes = card.BalanceMillimes,
            IdempotencyKey = movement.IdempotencyKey,
            Actor = isFare ? passage.TerminalId : Actor,
            Reason = movement.Reason,
            CreatedAt = now,
        });
        if (isFare)
        {
            db.FareTransactions.Add(new FareTransaction
            {
                OrganizationId = card.OrganizationId,
                CardId = card.Id,
                CardUid = card.Uid,
                TerminalId = passage.TerminalId,
                EventId = passage.EventId,
                AmountMillimes = -movement.AmountMillimes,
                BalanceAfterMillimes = card.BalanceMillimes,
                CreatedAt = now,
            });
        }
    }

    // Mouvements du miroir depuis le dernier règlement : un crédit en ligne n'est pas sur la carte (risque connu jusqu'au 6B).
    private static async Task<MirrorDriftOrigin> DriftOriginAsync(JanusDbContext db, int cardId, IQueryable<EdgeSettlement> settlements)
    {
        var watermark = await settlements.MaxAsync(s => (long?)s.LedgerWatermark) ?? 0;
        var types = await db.WalletLedgerEntries.AsNoTracking()
            .Where(l => l.CardId == cardId && l.Id > watermark && l.EntryType != LedgerEntryTypes.OpeningBalance)
            .Select(l => l.EntryType)
            .Distinct()
            .ToListAsync();
        return types.Contains(LedgerEntryTypes.AdminCredit) ? MirrorDriftOrigin.OnlineCredit
            : types.Count > 0 ? MirrorDriftOrigin.OnlineOperation
            : MirrorDriftOrigin.None;
    }

    // S2 : seules les écritures confirmées, au sceau valide, d'une carte connue entrent dans la suite, une seule fois.
    private static IQueryable<EdgePassage> Settleable(JanusDbContext db) => db.EdgePassages.AsNoTracking()
        .Where(p => p.CardId != null && p.Status == Confirmed && p.MacStatus == Valid
            && !db.EdgeSettlements.Any(s => s.EdgePassageId == p.Id));

    /// <summary>Résultat typé transporté par <see cref="FinancialTransactionRunner"/> ; jamais écrit dans une réponse HTTP.</summary>
    private sealed record SettlementResult(EdgeCardSettlement Settlement) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext) =>
            throw new InvalidOperationException("A settlement result is internal, never written to a response.");
    }
}

/// <summary>
/// Tâche périodique du règlement (S7) : comble les trous arrivés à échéance et rattrape les règlements
/// interrompus. Intervalle <c>EdgeSettlement:SweepIntervalMinutes</c> (60 par défaut, 0 la désactive).
/// Sûre avec plusieurs instances de l'API : verrou de la carte et index uniques.
/// </summary>
public sealed class EdgeSettlementSweeper(EdgeSettlementService settlement, IConfiguration configuration, ILogger<EdgeSettlementSweeper> logger)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = ConfigurationReader.GetClampedInt(configuration, "EdgeSettlement:SweepIntervalMinutes", "EDGE_SETTLEMENT_SWEEP_INTERVAL_MINUTES", 60, 0, 1440);
        if (minutes == 0)
        {
            logger.LogInformation("Edge settlement sweeper disabled.");
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var cards = await settlement.SweepAsync(stoppingToken);
                if (logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("Edge settlement sweep: {Cards} card(s) examined.", cards);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Une erreur ponctuelle (base indisponible) n'arrête pas la tâche : prochain passage.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Edge settlement sweep failed; next attempt at the next interval.");
            }
        }
    }
}
