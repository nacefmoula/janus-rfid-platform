using Janus.Domain.EdgeSync;
using Janus.Domain.Wallet;

namespace Janus.Domain.Tests;

/// <summary>Lot 6A.2 : règlement des écritures carte sur le compte miroir (ADR-009 §3.1, D5, S1 à S9).</summary>
public class EdgeSettlementPlannerTests
{
    private const int CardId = 7;
    private const string Terminal = "BORNE-A";
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Deadline = TimeSpan.FromDays(7);
    private static long _nextId;

    private static SettlementCandidate Write(long counter, int before, int after, int debit, bool actions = false, DateTimeOffset? receivedAt = null) => new()
    {
        EdgePassageId = Interlocked.Increment(ref _nextId),
        TerminalId = Terminal,
        EventId = Guid.NewGuid(),
        Counter = counter,
        WalletBeforeMillimes = before,
        WalletAfterMillimes = after,
        DebitMillimes = debit,
        HasAppliedActions = actions,
        ReceivedAt = receivedAt ?? T0,
    };

    private static SettlementChainState Chain(long head, int mirror, MirrorDriftOrigin drift = MirrorDriftOrigin.None, params long[] occupied) =>
        new(head, mirror, occupied.ToHashSet(), drift);

    private static SettlementPlan Plan(SettlementChainState chain, DateTimeOffset now, params SettlementCandidate[] candidates) =>
        EdgeSettlementPlanner.Plan(CardId, chain, candidates, now, Deadline);

    private static SettlementPlan Plan(SettlementChainState chain, params SettlementCandidate[] candidates) => Plan(chain, T0, candidates);

    private static (string Type, int Amount)[] Movements(SettlementStep step) => [.. step.Movements.Select(m => (m.EntryType, m.AmountMillimes))];

    // ---------------------------------------------------------------- suite des compteurs

    [Fact]
    public void Writes_AreSettledInCounterOrder_FromZero_WhateverTheirArrivalOrder()
    {
        var second = Write(2, 8_500, 7_000, 1_500);
        var first = Write(1, 10_000, 8_500, 1_500);

        var plan = Plan(Chain(0, 10_000), second, first);

        Assert.Equal([1L, 2L], plan.Steps.Select(s => s.Counter));
        Assert.All(plan.Steps, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        Assert.All(plan.Steps, s => Assert.Null(s.AnomalyType));
        Assert.Equal([(LedgerEntryTypes.FareDebit, -1_500)], Movements(plan.Steps[0]));
        Assert.Equal(LedgerIdempotencyKeys.FareDebit(Terminal, first.EventId), plan.Steps[0].Movements[0].IdempotencyKey);
        Assert.Equal((2L, 7_000, (long?)null), (plan.HeadCounter, plan.MirrorMillimes, plan.WaitingForCounter));
    }

    [Fact]
    public void K12_ARefusedCardWithAnAppliedAction_IsSettledInTheChain_WithItsCreditAndNoDebit()
    {
        var plan = Plan(Chain(0, 10_000),
            Write(1, 10_000, 8_500, 1_500),
            Write(2, 8_500, 9_500, 0, actions: true),
            Write(3, 9_500, 8_000, 1_500));

        Assert.Equal([1L, 2L, 3L], plan.Steps.Select(s => s.Counter));
        Assert.All(plan.Steps, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        Assert.All(plan.Steps, s => Assert.Null(s.AnomalyType));
        Assert.Equal([(LedgerEntryTypes.ActionCredit, 1_000)], Movements(plan.Steps[1]));
        Assert.Equal("edge-credit:7:2", plan.Steps[1].Movements[0].IdempotencyKey);
        Assert.Equal((0, 1_000), (plan.Steps[1].DebitMillimes, plan.Steps[1].CreditMillimes));
        Assert.Equal(8_000, plan.MirrorMillimes);
    }

    [Fact]
    public void K12_Missing_LeavesAGap_SoItsCounterMustBeSettled()
    {
        var plan = Plan(Chain(0, 10_000), Write(1, 10_000, 8_500, 1_500), Write(3, 9_500, 8_000, 1_500));

        Assert.Equal([1L], plan.Steps.Select(s => s.Counter));
        Assert.Equal(2L, plan.WaitingForCounter);
        Assert.Equal(8_500, plan.MirrorMillimes);
    }

    [Fact]
    public void AnAcceptedPassage_ThatAlsoAppliesAnAction_WritesTheCreditBeforeTheDebit()
    {
        // Solde 500, action de 2 000 appliquée (étape 5), puis débit de 1 500 : 1 000 sur la carte.
        var plan = Plan(Chain(0, 500), Write(1, 500, 1_000, 1_500, actions: true));

        Assert.Equal([(LedgerEntryTypes.ActionCredit, 2_000), (LedgerEntryTypes.FareDebit, -1_500)], Movements(plan.Steps[0]));
        Assert.Equal(1_000, plan.MirrorMillimes);
    }

    // ---------------------------------------------------------------- écart avec le miroir

    [Theory]
    [InlineData(MirrorDriftOrigin.OnlineCredit, EdgeAdjustmentReasons.OnlineCreditNotOnCard)]
    [InlineData(MirrorDriftOrigin.OnlineOperation, EdgeAdjustmentReasons.OnlineOperationNotOnCard)]
    [InlineData(MirrorDriftOrigin.None, EdgeAdjustmentReasons.CardMirrorDrift)]
    public void AMirrorMismatch_IsAlignedOnTheCard_WithAnExplicitReason(MirrorDriftOrigin drift, string reason)
    {
        // Le miroir a 15 000 (crédit en ligne de 5 000 jamais inscrit), la carte 10 000.
        var plan = Plan(Chain(0, 15_000, drift), Write(1, 10_000, 8_500, 1_500), Write(2, 8_500, 7_000, 1_500));

        var first = plan.Steps[0];
        Assert.Equal(EdgeAnomalyTypes.MirrorMismatch, first.AnomalyType);
        Assert.Equal(reason, first.AdjustmentReason);
        Assert.Contains($"reason={reason}", first.AnomalyDetail, StringComparison.Ordinal);
        Assert.Equal([(LedgerEntryTypes.ReconciliationAdjustment, -5_000), (LedgerEntryTypes.FareDebit, -1_500)], Movements(first));
        Assert.Equal(("edge-adjust:7:1", reason), (first.Movements[0].IdempotencyKey, first.Movements[0].Reason));
        // L'écart est consommé : le passage suivant est réglé sans anomalie.
        Assert.Null(plan.Steps[1].AnomalyType);
        Assert.Equal(7_000, plan.MirrorMillimes);
    }

    [Fact]
    public void IncoherentAmounts_WriteOnlyTheSealedNet_WithAMirrorMismatch()
    {
        // Crédit de 1 000 sans aucune action appliquée : la ventilation déclarée est incohérente.
        var plan = Plan(Chain(0, 1_000), Write(1, 1_000, 2_000, 0));

        var step = plan.Steps[0];
        Assert.Equal(EdgeSettlementOutcomes.Posted, step.Outcome);
        Assert.Equal(EdgeAnomalyTypes.MirrorMismatch, step.AnomalyType);
        Assert.Equal(EdgeAdjustmentReasons.IncoherentAmounts, step.AdjustmentReason);
        Assert.Equal([(LedgerEntryTypes.ReconciliationAdjustment, 1_000)], Movements(step));
        Assert.Equal((0, 0), (step.DebitMillimes, step.CreditMillimes));
        Assert.Equal(2_000, plan.MirrorMillimes);
    }

    // ---------------------------------------------------------------- trou de compteurs

    [Fact]
    public void AGap_WaitsSevenDays_FromTheFirstPassageReceivedBeyondIt_ThenIsClosed()
    {
        var beyond = Write(3, 7_000, 5_500, 1_500, receivedAt: T0);
        var chain = Chain(1, 8_500);

        var early = Plan(chain, T0 + Deadline - TimeSpan.FromMinutes(1), beyond);
        Assert.Empty(early.Steps);
        Assert.Equal((2L, (DateTimeOffset?)T0), (early.WaitingForCounter, early.WaitingSince));

        var due = Plan(chain, T0 + Deadline, beyond);
        Assert.Equal([EdgeSettlementOutcomes.GapClosed, EdgeSettlementOutcomes.Posted], due.Steps.Select(s => s.Outcome));
        var gap = due.Steps[0];
        Assert.Equal((2L, (long?)2L), (gap.Counter, gap.GapFromCounter));
        Assert.Equal(EdgeAnomalyTypes.CardCounterGap, gap.AnomalyType);
        Assert.Equal([(LedgerEntryTypes.ReconciliationAdjustment, -1_500)], Movements(gap));
        Assert.Equal(("edge-gap:7:2-2", EdgeAdjustmentReasons.CounterGap), (gap.Movements[0].IdempotencyKey, gap.Movements[0].Reason));
        Assert.Null(due.Steps[1].AnomalyType);
        Assert.Equal((3L, 5_500), (due.HeadCounter, due.MirrorMillimes));
    }

    [Fact]
    public void TheGapDeadline_StartsAtTheEarliestReceptionBeyondTheGap()
    {
        var plan = Plan(Chain(1, 8_500), T0 + TimeSpan.FromDays(6),
            Write(3, 7_000, 5_500, 1_500, receivedAt: T0),
            Write(4, 5_500, 4_000, 1_500, receivedAt: T0 - TimeSpan.FromDays(1)));

        Assert.Equal([EdgeSettlementOutcomes.GapClosed, EdgeSettlementOutcomes.Posted, EdgeSettlementOutcomes.Posted], plan.Steps.Select(s => s.Outcome));
    }

    [Fact]
    public void AMissingPassage_ArrivingBeforeTheDeadline_IsSettledNormally()
    {
        var plan = Plan(Chain(1, 8_500), T0 + TimeSpan.FromDays(3),
            Write(3, 7_000, 5_500, 1_500, receivedAt: T0),
            Write(2, 8_500, 7_000, 1_500, receivedAt: T0 + TimeSpan.FromDays(3)));

        Assert.Equal([2L, 3L], plan.Steps.Select(s => s.Counter));
        Assert.All(plan.Steps, s => Assert.Equal((EdgeSettlementOutcomes.Posted, (string?)null), (s.Outcome, s.AnomalyType)));
    }

    [Fact]
    public void APassageArrivingAfterItsGapWasClosed_IsWrittenWithItsInverse_AndTheMirrorDoesNotMove()
    {
        // S8 : le comblement a déjà retiré 1 500 ; le débit est rattaché au vrai passage, l'ajustement inverse annule l'effet.
        var late = Write(2, 8_500, 7_000, 1_500);

        var plan = Plan(Chain(3, 5_500), late);

        var step = Assert.Single(plan.Steps);
        Assert.Equal(EdgeSettlementOutcomes.LateAfterGap, step.Outcome);
        Assert.Null(step.AnomalyType);
        Assert.Equal([(LedgerEntryTypes.ReconciliationAdjustment, 1_500), (LedgerEntryTypes.FareDebit, -1_500)], Movements(step));
        Assert.Equal(("edge-late:7:2", EdgeAdjustmentReasons.LateAfterGap), (step.Movements[0].IdempotencyKey, step.Movements[0].Reason));
        Assert.Equal((5_500, 5_500), (step.MirrorBeforeMillimes, step.MirrorAfterMillimes));
        Assert.Equal((3L, 5_500), (plan.HeadCounter, plan.MirrorMillimes));
    }

    [Fact]
    public void ALateK12_IsWrittenWithItsCredit_ThenItsInverse()
    {
        var plan = Plan(Chain(3, 5_500), Write(2, 8_500, 9_500, 0, actions: true));

        Assert.Equal([(LedgerEntryTypes.ActionCredit, 1_000), (LedgerEntryTypes.ReconciliationAdjustment, -1_000)], Movements(plan.Steps[0]));
        Assert.Equal(5_500, plan.MirrorMillimes);
    }

    // ---------------------------------------------------------------- compteur en double

    [Fact]
    public void ACounterAlreadySettled_IsNotPostedAgain_AndRaisesARewind()
    {
        var plan = Plan(Chain(2, 7_000, MirrorDriftOrigin.None, 2), Write(2, 8_500, 7_000, 1_500));

        var step = Assert.Single(plan.Steps);
        Assert.Equal(EdgeSettlementOutcomes.RewindNotPosted, step.Outcome);
        Assert.Equal(EdgeAnomalyTypes.CardCounterRewind, step.AnomalyType);
        Assert.Equal("detectedBy=platform, counter=2", step.AnomalyDetail);
        Assert.Empty(step.Movements);
    }

    [Fact]
    public void TwoWritesAtTheSameCounter_InOneRun_TheFirstReceivedIsPosted_TheOtherIsARewind()
    {
        var original = Write(1, 10_000, 8_500, 1_500, receivedAt: T0);
        var clone = Write(1, 10_000, 8_500, 1_500, receivedAt: T0 + TimeSpan.FromSeconds(1));

        var plan = Plan(Chain(0, 10_000), clone, original);

        Assert.Equal([EdgeSettlementOutcomes.Posted, EdgeSettlementOutcomes.RewindNotPosted], plan.Steps.Select(s => s.Outcome));
        Assert.Equal(original.EdgePassageId, plan.Steps[0].Passage.EdgePassageId);
        Assert.Equal(8_500, plan.MirrorMillimes);
    }

    [Fact]
    public void TwoLatePassagesAtTheSameGapCounter_OnlyTheFirstIsWritten()
    {
        var plan = Plan(Chain(3, 5_500), Write(2, 8_500, 7_000, 1_500), Write(2, 8_500, 7_000, 1_500, receivedAt: T0.AddSeconds(1)));

        Assert.Equal([EdgeSettlementOutcomes.LateAfterGap, EdgeSettlementOutcomes.RewindNotPosted], plan.Steps.Select(s => s.Outcome));
    }

    [Fact]
    public void AZeroCounter_IsNeverPosted()
    {
        var plan = Plan(Chain(0, 1_000), Write(0, 1_000, 1_000, 0));

        Assert.Equal(EdgeSettlementOutcomes.RewindNotPosted, Assert.Single(plan.Steps).Outcome);
    }

    // ---------------------------------------------------------------- invariants

    [Fact]
    public void OnRandomHistories_TheMirrorIsNeverNegative_AndFollowsTheMovements()
    {
#pragma warning disable CA5394 // Hasard reproductible (graine fixe) pour générer des historiques de test, sans usage de sécurité.
        var random = new Random(6_2);
        for (var run = 0; run < 500; run++)
        {
            var mirror = random.Next(0, 20_000);
            var head = random.Next(0, 4);
            var candidates = new List<SettlementCandidate>();
            var balance = random.Next(0, 20_000);
            for (long counter = 1; counter <= 8; counter++)
            {
                var credit = random.Next(4) == 0 ? random.Next(1, 5_000) : 0;
                var debit = Math.Min(balance + credit, random.Next(2) == 0 ? 1_500 : 0);
                var after = balance + credit - debit;
                // Écritures perdues, doublons et ventilations incohérentes, au hasard.
                if (random.Next(5) != 0)
                    candidates.Add(Write(counter, balance, after, random.Next(10) == 0 ? debit + 1 : debit, actions: credit > 0,
                        receivedAt: T0 - TimeSpan.FromDays(random.Next(0, 10))));
                if (random.Next(10) == 0)
                    candidates.Add(Write(counter, balance, after, debit, actions: credit > 0));
                balance = after;
            }

            var plan = Plan(Chain(head, mirror), T0, [.. candidates]);

            var running = mirror;
            foreach (var step in plan.Steps)
            {
                Assert.Equal(running, step.MirrorBeforeMillimes);
                foreach (var movement in step.Movements)
                {
                    Assert.NotEqual(0, movement.AmountMillimes);
                    running += movement.AmountMillimes;
                    Assert.True(running >= 0, $"run {run}: negative mirror");
                }
                Assert.Equal(running, step.MirrorAfterMillimes);
            }
            Assert.Equal(running, plan.MirrorMillimes);
            // Une clé du journal n'est jamais produite deux fois.
            var keys = plan.Steps.SelectMany(s => s.Movements).Select(m => m.IdempotencyKey).ToList();
            Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        }
#pragma warning restore CA5394
    }

    [Fact]
    public void OutcomesAndReasons_AreFrozen_AndFitTheirColumns()
    {
        Assert.Equal(["POSTED", "REWIND_NOT_POSTED", "GAP_CLOSED", "LATE_AFTER_GAP"], EdgeSettlementOutcomes.All);
        Assert.Equal(["ONLINE_CREDIT_NOT_ON_CARD", "ONLINE_OPERATION_NOT_ON_CARD", "CARD_MIRROR_DRIFT", "INCOHERENT_AMOUNTS", "COUNTER_GAP", "LATE_AFTER_GAP"],
            EdgeAdjustmentReasons.All);
        Assert.All(EdgeSettlementOutcomes.All.Concat(EdgeAdjustmentReasons.All), v => Assert.True(v.Length <= JanusSchemaLimits.EdgeCodeMaxLength));
        Assert.All(EdgeAdjustmentReasons.All, v => Assert.True(v.Length <= JanusSchemaLimits.AuditReasonMaxLength));
    }
}
