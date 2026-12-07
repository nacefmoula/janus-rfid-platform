using Janus.Domain.Offline;
using Janus.Domain.Validations;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;
using static Janus.Edge.Tests.EdgeTestRig;

namespace Janus.Edge.Tests;

/// <summary>Traitement d'un passage par la borne (ADR-009 §2.2, décisions du propriétaire du 7 décembre 2026).</summary>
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
    public void WalletPassage_DebitsTheCardConfirmsTheJournalThenShowsGreen()
    {
        var rig = new EdgeTestRig();
        var card = IssueCard(wallet: 10_000);

        var outcome = rig.Tap(card);

        Assert.Equal(new PassengerSignal(true, OfflineValidationReasons.WalletDebited), outcome.Signal);
        Assert.False(outcome.EquipmentFault);
        Assert.Equal(10_000 - Fare, card.WalletMillimes);
        Assert.Equal(1, card.TransactionCounter);

        var entry = Assert.Single(rig.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Confirmed, entry.Status);
        Assert.Equal(EdgeJournalEventType.Validation, entry.EventType);
        Assert.Equal(outcome.JournalSequence, entry.Sequence);
        Assert.Equal(Uid, entry.CardUid);
        Assert.Equal("BUS-001", entry.EquipmentId);
        Assert.Equal(PassageUsage.Wallet, entry.Usage);
        Assert.Equal(Fare, entry.DebitMillimes);
        Assert.Equal("2026-12-v1", entry.FareGridVersion);
        Assert.Equal(7, entry.ListVersion);
        Assert.Equal(T0, entry.OccurredAt);
        Assert.Equal(10_000 - Fare, entry.WalletAfterMillimes);
        Assert.NotNull(entry.Proof);
        Assert.True(rig.Sam.VerifyTransactionMac(Uid, new TransactionContext(T0, "BUS-001"), entry.Proof));
    }

    [Fact]
    public void Journal_IsConfirmedBeforeTheSignalIsShown()
    {
        var rig = new EdgeTestRig();
        var snapshot = new JournalSnapshotSignal(rig.Journal);
        var processor = new PassageProcessor(rig.Reader, rig.Sam, rig.Journal, snapshot, rig.Clock, "BUS-001");
        rig.Reader.Present(IssueCard());

        processor.Process(Boarding(), Data());

        Assert.Equal([EdgeJournalStatus.Confirmed], snapshot.StatusesAtSignal);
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
    }

    [Fact]
    public void RefusedPassageWithAppliedAction_IsJournaledAsActionAppliedAndCreditsTheCard()
    {
        var rig = new EdgeTestRig();
        var card = IssueCard(wallet: 0);

        var outcome = rig.Tap(card, Data(new PendingRechargeAction(Uid, 1, 500)));

        Assert.Equal(new PassengerSignal(false, OfflineValidationReasons.InsufficientFunds), outcome.Signal);
        Assert.Equal(500, card.WalletMillimes);
        Assert.Equal(1, card.LastAppliedActionNumber);
        Assert.Empty(card.RecentPassages);
        var entry = Assert.Single(rig.Journal.Entries);
        Assert.Equal(EdgeJournalEventType.ActionApplied, entry.EventType);
        Assert.Equal(EdgeJournalStatus.Confirmed, entry.Status);
        Assert.Equal([1L], entry.AppliedActionNumbers);
        Assert.Equal(1, entry.Proof!.LastAppliedActionNumber);
    }

    [Fact]
    public void ActionAndDebit_AreWrittenInOneCardTransaction()
    {
        var rig = new EdgeTestRig();
        var card = IssueCard(wallet: 1_000);

        var outcome = rig.Tap(card, Data(new PendingRechargeAction(Uid, 1, 2_000), new PendingRechargeAction(Uid, 2, 3_000)));

        Assert.True(outcome.Decision.IsAccepted);
        Assert.Equal(1_000 + 5_000 - Fare, card.WalletMillimes);
        Assert.Equal(2, card.LastAppliedActionNumber);
        Assert.Equal(1, card.TransactionCounter);
        Assert.Equal(new CardTransactionProof(1, outcome.Proof!.TransactionMac, 1, 1_000, 4_500, 2), outcome.Proof);
    }

    [Fact]
    public void CardRemovedDuringWrite_NothingWrittenAbortedEntryAndRedSignal()
    {
        var rig = new EdgeTestRig();
        var card = IssueCard(wallet: 10_000);
        card.TearOnNextCommit = true;

        var outcome = rig.Tap(card, Data(new PendingRechargeAction(Uid, 1, 1_000)));

        Assert.Equal(new PassengerSignal(false, EdgeSignalReasons.CardWriteAborted), outcome.Signal);
        Assert.False(outcome.EquipmentFault);
        Assert.Equal(10_000, card.WalletMillimes);
        Assert.Equal(0, card.LastAppliedActionNumber);
        Assert.Equal(0, card.TransactionCounter);
        var entry = Assert.Single(rig.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.Aborted, entry.Status);
        Assert.Equal(EdgeJournalEventType.CardWriteAborted, entry.EventType);
        Assert.Equal(EdgeSignalReasons.CardWriteAborted, entry.AbortReason);
        Assert.Null(entry.Proof);
    }

    [Fact]
    public void JournalUnavailableBeforeWrite_CardIsNeverDebited()
    {
        var rig = new EdgeTestRig();
        rig.Journal.IsAvailable = false;
        var card = IssueCard(wallet: 10_000);

        var outcome = rig.Tap(card, Data(new PendingRechargeAction(Uid, 1, 1_000)));

        Assert.Equal(new PassengerSignal(false, EdgeSignalReasons.JournalUnavailable), outcome.Signal);
        Assert.True(outcome.EquipmentFault);
        Assert.Null(outcome.JournalSequence);
        Assert.Equal(10_000, card.WalletMillimes);
        Assert.Equal(0, card.LastAppliedActionNumber);
        Assert.Equal(0, card.TransactionCounter);
        Assert.Empty(rig.Journal.Entries);
    }

    [Fact]
    public void JournalFailsAfterTheCardWrite_PassengerPaidSoGreenWithEquipmentFaultAndInProgressTrace()
    {
        var rig = new EdgeTestRig();
        rig.Journal.AfterBegin = _ => rig.Journal.IsAvailable = false;
        var card = IssueCard(wallet: 10_000);

        var outcome = rig.Tap(card);

        Assert.Equal(new PassengerSignal(true, OfflineValidationReasons.WalletDebited), outcome.Signal);
        Assert.True(outcome.EquipmentFault);
        Assert.Equal(10_000 - Fare, card.WalletMillimes);
        var entry = Assert.Single(rig.Journal.Entries);
        Assert.Equal(EdgeJournalStatus.InProgress, entry.Status);
        Assert.Equal(10_000 - Fare, entry.WalletAfterMillimes);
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
    public void ClonedCard_IsRefusedAndNeverWritten()
    {
        var rig = new EdgeTestRig();
        var clone = VirtualCardIssuer.ForgeClone(IssueCard(wallet: 10_000));

        var outcome = rig.Tap(clone);

        Assert.Equal(new PassengerSignal(false, OfflineValidationReasons.CardNotAuthenticated), outcome.Signal);
        Assert.Equal(10_000, clone.WalletMillimes);
        Assert.Equal(Uid, Assert.Single(rig.Journal.Entries).CardUid);
    }

    [Fact]
    public void SecureModuleUnavailable_IsRefusedWithItsOwnReason()
    {
        var rig = new EdgeTestRig();
        rig.Sam.IsAvailable = false;
        var card = IssueCard();

        var outcome = rig.Tap(card);

        Assert.Equal(new PassengerSignal(false, OfflineValidationReasons.SamUnavailable), outcome.Signal);
        Assert.Equal(0, card.TransactionCounter);
    }

    [Fact]
    public void FareNotFound_IsJournaledWithItsAnomalyMarker()
    {
        var rig = new EdgeTestRig();

        rig.Tap(IssueCard(profile: "UNKNOWN"));

        var entry = Assert.Single(rig.Journal.Entries);
        Assert.Equal(OfflineValidationReasons.FareNotFound, entry.Reason);
        Assert.True(entry.Markers.HasFlag(OfflinePassageMarkers.FareNotFound));
    }

    [Fact]
    public void TwoDisconnectedBuses_CannotSpendTheSameValueTwice()
    {
        var clock = new ManualTimeProvider(T0);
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

    [Fact]
    public void JournalSequence_IsMonotonic()
    {
        var rig = new EdgeTestRig();
        var card = IssueCard(wallet: 0);

        rig.Tap(card);
        rig.Clock.Now = T0.AddMinutes(5);
        rig.Tap(card);

        Assert.Equal([1L, 2L], rig.Journal.Entries.Select(e => e.Sequence));
        Assert.NotEqual(rig.Journal.Entries[0].EventId, rig.Journal.Entries[1].EventId);
    }

    private sealed class JournalSnapshotSignal(InMemoryEventJournal journal) : IPassengerSignal
    {
        public List<EdgeJournalStatus> StatusesAtSignal { get; } = [];

        public void Show(PassengerSignal signal) => StatusesAtSignal.Add(journal.Entries[^1].Status);
    }
}
