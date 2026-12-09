using Janus.Domain.EdgeSync;

namespace Janus.Domain.Tests;

/// <summary>
/// Règlement des écritures carte : suite des compteurs (lot 6A.2, ADR-009 §3.1, S1 à S9), sans argent depuis le
/// lot 7.0b (ADR-010 §10.1).
/// </summary>
public class EdgeSettlementPlannerTests
{
    private const string Terminal = "BORNE-A";
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Deadline = TimeSpan.FromDays(7);
    private static long _nextId;

    private static SettlementCandidate Write(long counter, DateTimeOffset? receivedAt = null) => new()
    {
        EdgePassageId = Interlocked.Increment(ref _nextId),
        TerminalId = Terminal,
        EventId = Guid.NewGuid(),
        Counter = counter,
        ReceivedAt = receivedAt ?? T0,
    };

    private static SettlementChainState Chain(long head, params long[] occupied) => new(head, occupied.ToHashSet());

    private static SettlementPlan Plan(SettlementChainState chain, DateTimeOffset now, params SettlementCandidate[] candidates) =>
        EdgeSettlementPlanner.Plan(chain, candidates, now, Deadline);

    private static SettlementPlan Plan(SettlementChainState chain, params SettlementCandidate[] candidates) => Plan(chain, T0, candidates);

    // ---------------------------------------------------------------- suite des compteurs

    [Fact]
    public void Writes_AreSettledInCounterOrder_FromZero_WhateverTheirArrivalOrder()
    {
        var second = Write(2);
        var first = Write(1);

        var plan = Plan(Chain(0), second, first);

        Assert.Equal([1L, 2L], plan.Steps.Select(s => s.Counter));
        Assert.Equal(first.EdgePassageId, plan.Steps[0].Passage.EdgePassageId);
        Assert.All(plan.Steps, s => Assert.Equal((EdgeSettlementOutcomes.Posted, (string?)null), (s.Outcome, s.AnomalyType)));
        Assert.Equal((2L, (long?)null), (plan.HeadCounter, plan.WaitingForCounter));
    }

    [Fact]
    public void AMissingCounter_LeavesTheFollowingWritesWaiting()
    {
        var plan = Plan(Chain(0), Write(1), Write(3));

        Assert.Equal([1L], plan.Steps.Select(s => s.Counter));
        Assert.Equal((1L, (long?)2L, (DateTimeOffset?)T0), (plan.HeadCounter, plan.WaitingForCounter, plan.WaitingSince));
    }

    [Fact]
    public void AGap_WaitsSevenDays_FromTheFirstPassageReceivedBeyondIt_ThenIsClosed()
    {
        var beyond = Write(3, receivedAt: T0);
        var chain = Chain(1);

        var early = Plan(chain, T0 + Deadline - TimeSpan.FromMinutes(1), beyond);
        Assert.Empty(early.Steps);
        Assert.Equal((2L, (DateTimeOffset?)T0), (early.WaitingForCounter, early.WaitingSince));

        var due = Plan(chain, T0 + Deadline, beyond);
        Assert.Equal([EdgeSettlementOutcomes.GapClosed, EdgeSettlementOutcomes.Posted], due.Steps.Select(s => s.Outcome));
        var gap = due.Steps[0];
        Assert.Equal((2L, (long?)2L), (gap.Counter, gap.GapFromCounter));
        Assert.Equal(EdgeAnomalyTypes.CardCounterGap, gap.AnomalyType);
        Assert.Equal("counters=2-2", gap.AnomalyDetail);
        Assert.Equal(beyond.EdgePassageId, gap.Passage.EdgePassageId);
        Assert.Null(due.Steps[1].AnomalyType);
        Assert.Equal(3L, due.HeadCounter);
    }

    [Fact]
    public void AWideGap_IsClosedInOneStep_WithItsRange()
    {
        var plan = Plan(Chain(0), T0 + Deadline, Write(5));

        var gap = plan.Steps[0];
        Assert.Equal((EdgeSettlementOutcomes.GapClosed, 4L, (long?)1L), (gap.Outcome, gap.Counter, gap.GapFromCounter));
        Assert.Equal("counters=1-4", gap.AnomalyDetail);
    }

    [Fact]
    public void TheGapDeadline_StartsAtTheEarliestReceptionBeyondTheGap()
    {
        var plan = Plan(Chain(1), T0 + TimeSpan.FromDays(6),
            Write(3, receivedAt: T0),
            Write(4, receivedAt: T0 - TimeSpan.FromDays(1)));

        Assert.Equal([EdgeSettlementOutcomes.GapClosed, EdgeSettlementOutcomes.Posted, EdgeSettlementOutcomes.Posted], plan.Steps.Select(s => s.Outcome));
    }

    [Fact]
    public void AMissingPassage_ArrivingBeforeTheDeadline_IsSettledNormally()
    {
        var plan = Plan(Chain(1), T0 + TimeSpan.FromDays(3),
            Write(3, receivedAt: T0),
            Write(2, receivedAt: T0 + TimeSpan.FromDays(3)));

        Assert.Equal([2L, 3L], plan.Steps.Select(s => s.Counter));
        Assert.All(plan.Steps, s => Assert.Equal((EdgeSettlementOutcomes.Posted, (string?)null), (s.Outcome, s.AnomalyType)));
    }

    [Fact]
    public void APassageArrivingAfterItsGapWasClosed_IsAttachedToItsPlace_WithoutAnomaly()
    {
        var plan = Plan(Chain(3), Write(2));

        var step = Assert.Single(plan.Steps);
        Assert.Equal((EdgeSettlementOutcomes.LateAfterGap, 2L, (string?)null), (step.Outcome, step.Counter, step.AnomalyType));
        Assert.Equal(3L, plan.HeadCounter);
    }

    // ---------------------------------------------------------------- compteur en double

    [Fact]
    public void ACounterAlreadySettled_IsNotPostedAgain_AndRaisesARewind()
    {
        var plan = Plan(Chain(2, 2), Write(2));

        var step = Assert.Single(plan.Steps);
        Assert.Equal(EdgeSettlementOutcomes.RewindNotPosted, step.Outcome);
        Assert.Equal(EdgeAnomalyTypes.CardCounterRewind, step.AnomalyType);
        Assert.Equal("detectedBy=platform, counter=2", step.AnomalyDetail);
    }

    [Fact]
    public void TwoWritesAtTheSameCounter_InOneRun_TheFirstReceivedIsPosted_TheOtherIsARewind()
    {
        var original = Write(1, receivedAt: T0);
        var clone = Write(1, receivedAt: T0 + TimeSpan.FromSeconds(1));

        var plan = Plan(Chain(0), clone, original);

        Assert.Equal([EdgeSettlementOutcomes.Posted, EdgeSettlementOutcomes.RewindNotPosted], plan.Steps.Select(s => s.Outcome));
        Assert.Equal(original.EdgePassageId, plan.Steps[0].Passage.EdgePassageId);
    }

    [Fact]
    public void TwoLatePassagesAtTheSameGapCounter_OnlyTheFirstIsAttached()
    {
        var plan = Plan(Chain(3), Write(2), Write(2, receivedAt: T0.AddSeconds(1)));

        Assert.Equal([EdgeSettlementOutcomes.LateAfterGap, EdgeSettlementOutcomes.RewindNotPosted], plan.Steps.Select(s => s.Outcome));
    }

    [Fact]
    public void AZeroCounter_IsNeverPosted()
    {
        var plan = Plan(Chain(0), Write(0));

        Assert.Equal(EdgeSettlementOutcomes.RewindNotPosted, Assert.Single(plan.Steps).Outcome);
    }

    [Fact]
    public void ANegativeHead_IsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Plan(Chain(-1), Write(1)));

    // ---------------------------------------------------------------- invariants

    [Fact]
    public void OnRandomHistories_EachCounterIsCarriedOnce_AndTheHeadOnlyMovesForward()
    {
#pragma warning disable CA5394 // Hasard reproductible (graine fixe) pour générer des historiques de test, sans usage de sécurité.
        var random = new Random(7_0);
        for (var run = 0; run < 500; run++)
        {
            var head = random.Next(0, 4);
            var candidates = new List<SettlementCandidate>();
            for (long counter = 0; counter <= 8; counter++)
            {
                // Écritures perdues et doublons, au hasard, reçues jusqu'à dix jours plus tôt.
                if (random.Next(5) != 0)
                    candidates.Add(Write(counter, T0 - TimeSpan.FromDays(random.Next(0, 10))));
                if (random.Next(10) == 0)
                    candidates.Add(Write(counter));
            }

            var plan = Plan(Chain(head), T0, [.. candidates]);

            // Un compteur n'est porté que par un passage (réglé ou rattaché), jamais 0.
            var carried = plan.Steps.Where(s => s.Outcome is EdgeSettlementOutcomes.Posted or EdgeSettlementOutcomes.LateAfterGap).Select(s => s.Counter).ToList();
            Assert.Equal(carried.Count, carried.Distinct().Count());
            Assert.All(carried, c => Assert.True(c >= 1, $"run {run}: counter {c} posted"));
            // La tête avance sans trou : chaque pas réglé suit le précédent, un trou comblé couvre exactement l'écart.
            var running = (long)head;
            foreach (var step in plan.Steps.Where(s => s.Outcome is EdgeSettlementOutcomes.Posted or EdgeSettlementOutcomes.GapClosed))
            {
                Assert.Equal(running + 1, step.GapFromCounter ?? step.Counter);
                running = step.Counter;
            }
            Assert.Equal(running, plan.HeadCounter);
            // Chaque passage apparaît au plus une fois, et tous apparaissent si rien n'est en attente.
            var passages = plan.Steps.Where(s => s.Outcome != EdgeSettlementOutcomes.GapClosed).Select(s => s.Passage.EdgePassageId).ToList();
            Assert.Equal(passages.Count, passages.Distinct().Count());
            if (plan.WaitingForCounter is null)
                Assert.Equal(candidates.Count, passages.Count);
        }
#pragma warning restore CA5394
    }

    [Fact]
    public void OutcomesAndReasons_AreFrozen_AndFitTheirColumns()
    {
        Assert.Equal(["POSTED", "REWIND_NOT_POSTED", "GAP_CLOSED", "LATE_AFTER_GAP"], EdgeSettlementOutcomes.All);
        // Motifs du lot 6A.2, gardés pour l'historique (contrainte de la colonne), plus écrits depuis le lot 7.0b.
        Assert.Equal(["ONLINE_CREDIT_NOT_ON_CARD", "ONLINE_OPERATION_NOT_ON_CARD", "CARD_MIRROR_DRIFT", "INCOHERENT_AMOUNTS", "COUNTER_GAP", "LATE_AFTER_GAP"],
            EdgeAdjustmentReasons.All);
        Assert.All(EdgeSettlementOutcomes.All.Concat(EdgeAdjustmentReasons.All), v => Assert.True(v.Length <= JanusSchemaLimits.EdgeCodeMaxLength));
        Assert.All(EdgeAdjustmentReasons.All, v => Assert.True(v.Length <= JanusSchemaLimits.AuditReasonMaxLength));
    }
}
