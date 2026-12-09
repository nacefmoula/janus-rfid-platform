using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;
using Janus.Edge.Conformance;
using Janus.Edge.Hardware;
using static Janus.Edge.Tests.EdgeTestRig;

namespace Janus.Edge.Tests;

/// <summary>
/// Traitement d'un passage par la borne (ADR-009 §2.2, règle en 6 étapes de l'ADR-010 §5). Les cas d'erreur
/// volontaires (clone, compteur qui recule, carte retirée, journal en panne, SAM absent, données modifiées…) sont
/// dans le kit de conformité, exécuté sur le banc simulé par <see cref="SimulatedConformanceKit"/>.
/// </summary>
public class PassageProcessorTests
{
    [Fact]
    public void NoCard_NothingHappens()
    {
        var rig = new EdgeTestRig();

        Assert.Null(rig.Processor.Process(Boarding(), Data()));
        Assert.Empty(rig.Journal.Entries);
        Assert.Empty(rig.Signal.Signals);
    }

    [Fact]
    public void RefusalWithoutCardWrite_IsJournaledAsFinalAndShowsRed()
    {
        var rig = new EdgeTestRig();
        var card = IssueCard(contracts: []);

        var outcome = rig.Tap(card);

        Assert.Equal(new PassengerSignal(false, SubscriptionValidationReasons.NoSubscription), outcome.Signal);
        Assert.Null(outcome.Proof);
        Assert.Equal(0, card.TransactionCounter);
        var entry = Assert.Single(rig.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Final, entry.Status);
        Assert.Equal(ValidationDecision.Rejected, entry.Decision);
        Assert.Equal(new DateOnly(2026, 12, 7), entry.ServiceDay);
        Assert.Null(entry.ContractIndex);
        Assert.Null(entry.ContractSale);
        Assert.Equal(0, entry.CardTransactionCounter);
        Assert.Null(entry.LastKnownCardCounter);
        Assert.Equal(0, rig.CounterHistory.LastKnown(Uid));
    }

    [Fact]
    public void JournalUnavailableOnARefusal_StillRedWithEquipmentFault()
    {
        var rig = new EdgeTestRig();
        rig.Journal.IsAvailable = false;

        var outcome = rig.Tap(IssueCard(contracts: []));

        Assert.Equal(new PassengerSignal(false, SubscriptionValidationReasons.NoSubscription), outcome.Signal);
        Assert.True(outcome.EquipmentFault);
    }

    [Fact]
    public void AcceptedPassage_WritesOneRecordAndSealsTheContractUsed()
    {
        var rig = new EdgeTestRig();
        var card = IssueCard(contracts: [Contract(index: 0, last: new DateOnly(2026, 12, 6)), Contract(index: 2)]);

        var outcome = rig.Tap(card);

        Assert.True(outcome.Decision.IsAccepted);
        Assert.Equal(2, outcome.Decision.ContractIndex);
        var record = Assert.Single(card.RecentPassages);
        Assert.Equal((T0, "L1", "S1", 2), (record.OccurredAt, record.LineId, record.SectionId, record.ContractIndex));
        var entry = Assert.Single(rig.Journal.Entries);
        var context = new TransactionContext(entry.OccurredAt, entry.EquipmentId, 2, Sale, "L1", "S1");
        Assert.True(rig.Sam.VerifyTransactionSeal(Uid, context, outcome.Proof!));
        // Le sceau couvre l'abonnement utilisé et sa vente : un autre emplacement ou une autre vente ne se vérifie pas.
        Assert.False(rig.Sam.VerifyTransactionSeal(Uid, context with { ContractIndex = 0 }, outcome.Proof!));
        Assert.False(rig.Sam.VerifyTransactionSeal(Uid, context with { Sale = new SaleReference("GUICHET-01", 42) }, outcome.Proof!));
    }

    [Fact]
    public void TwoDisconnectedBuses_AntiPassbackIsReadOnTheCard()
    {
        var clock = new ManualClock(T0);
        var bus1 = new EdgeTestRig("BUS-001", clock);
        var bus2 = new EdgeTestRig("BUS-002", clock);
        var card = IssueCard();

        Assert.True(bus1.Tap(card).Decision.IsAccepted);

        clock.Now = T0.AddSeconds(20);
        Assert.Equal(SubscriptionValidationReasons.AlreadyValidated, bus2.Tap(card, line: "L2").Decision.Reason);

        clock.Now = T0.AddMinutes(10);
        Assert.True(bus2.Tap(card, line: "L2").Decision.IsAccepted);
        Assert.Equal(2, card.TransactionCounter);
    }
}
