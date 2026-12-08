using Janus.Domain.Offline;
using Janus.Domain.Validations;
using Janus.Edge.Conformance;
using Janus.Edge.Hardware;
using static Janus.Edge.Tests.EdgeTestRig;

namespace Janus.Edge.Tests;

/// <summary>
/// Traitement d'un passage par la borne (ADR-009 §2.2). Les cas d'erreur volontaires (clone, compteur qui recule,
/// carte retirée, journal en panne, SAM absent, actions de recharge…) sont dans le kit de conformité,
/// exécuté sur le banc simulé par <see cref="SimulatedConformanceKit"/>.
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
        var card = IssueCard(wallet: 0);

        var outcome = rig.Tap(card);

        Assert.Equal(new PassengerSignal(false, OfflineValidationReasons.InsufficientFunds), outcome.Signal);
        Assert.Null(outcome.Proof);
        Assert.Equal(0, card.TransactionCounter);
        var entry = Assert.Single(rig.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Final, entry.Status);
        Assert.Equal(ValidationDecision.Rejected, entry.Decision);
        Assert.Equal(0, entry.CardTransactionCounter);
        Assert.Null(entry.LastKnownCardCounter);
        Assert.Equal(0, rig.CounterHistory.LastKnown(Uid));
    }

    [Fact]
    public void JournalUnavailableOnARefusal_StillRedWithEquipmentFault()
    {
        var rig = new EdgeTestRig();
        rig.Journal.IsAvailable = false;

        var outcome = rig.Tap(IssueCard(wallet: 0));

        Assert.Equal(new PassengerSignal(false, OfflineValidationReasons.InsufficientFunds), outcome.Signal);
        Assert.True(outcome.EquipmentFault);
    }

    [Fact]
    public void TwoDisconnectedBuses_CannotSpendTheSameValueTwice()
    {
        var clock = new ManualClock(T0);
        var bus1 = new EdgeTestRig("BUS-001", clock);
        var bus2 = new EdgeTestRig("BUS-002", clock);
        var card = IssueCard(wallet: Fare);

        Assert.True(bus1.Tap(card).Decision.IsAccepted);

        clock.Now = T0.AddSeconds(20);
        Assert.Equal(OfflineValidationReasons.AlreadyValidated, bus2.Tap(card, line: "L2").Decision.Reason);

        clock.Now = T0.AddMinutes(10);
        Assert.Equal(PassageUsage.Transfer, bus2.Tap(card, line: "L2").Decision.Usage);

        clock.Now = T0.AddHours(2);
        Assert.Equal(OfflineValidationReasons.InsufficientFunds, bus2.Tap(card, line: "L2").Decision.Reason);
        Assert.Equal(0, card.WalletMillimes);
    }
}
