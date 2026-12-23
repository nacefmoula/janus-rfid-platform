using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using Janus.Edge.Storage;
using static Janus.Edge.Tests.EdgeTestRig;

namespace Janus.Edge.Tests;

/// <summary>Ce que tout journal de borne doit garantir, qu'il soit en mémoire ou sur disque.</summary>
public abstract class EventJournalContract
{
    /// <summary>Crée un journal vide.</summary>
    protected abstract IEventJournal Journal { get; }

    internal static readonly CardTransactionProof Proof = new(8, "0123456789ABCDEF", 3);

    /// <summary>Un passage accepté dont chaque champ porte une valeur.</summary>
    internal static EdgeJournalEntry Entry(DateTimeOffset? at = null) => new()
    {
        EventId = Guid.CreateVersion7(),
        EventType = EdgeJournalEventType.Validation,
        Status = EdgeJournalStatus.Final,
        OccurredAt = at ?? T0,
        EquipmentId = "BUS-001",
        CardUid = Uid,
        Decision = ValidationDecision.Accepted,
        Reason = SubscriptionValidationReasons.SubscriptionValid,
        Usage = PassageUsage.Contract,
        ContractIndex = 1,
        ContractSale = Sale,
        ServiceDay = new DateOnly(2026, 12, 7),
        CardTransactionCounter = 7,
        LastKnownCardCounter = 6,
        Markers = SubscriptionPassageMarkers.ListsStale | SubscriptionPassageMarkers.SectionDefaulted,
        ListVersion = 1_765_000_000,
        LineId = "L1",
        SectionId = "S1",
        SectionSource = SectionSource.LineDefault,
    };

    private IEnumerable<long> UnsentSequences => Journal.Unsent(100).Select(e => e.Sequence);

    [Fact]
    public void EveryField_ComesBackUnchanged()
    {
        var refused = Entry() with { ContractIndex = null, ContractSale = null, CardTransactionCounter = null, LastKnownCardCounter = null };
        var written = Entry(T0.AddTicks(1_234_567).ToOffset(TimeSpan.FromHours(1)));

        Journal.Append(refused);
        Journal.Confirm(Journal.Begin(written), Proof);

        Assert.Equal([refused with { Sequence = 1 }, written with { Sequence = 2, Status = EdgeJournalStatus.Confirmed, Proof = Proof }], Journal.Unsent(10));
    }

    [Fact]
    public void AnEntryInProgress_IsNotOfferedForUpload_UntilItIsConfirmedOrAborted()
    {
        var confirmed = Journal.Begin(Entry());
        var aborted = Journal.Begin(Entry());
        Assert.Equal(0, Journal.UnsentCount);
        Assert.Empty(Journal.Unsent(10));

        Journal.Confirm(confirmed, Proof);
        Journal.Abort(aborted, "CARD_WRITE_ABORTED");

        Assert.Equal(2, Journal.UnsentCount);
        Assert.Collection(Journal.Unsent(10),
            e => Assert.Equal(EdgeJournalStatus.Confirmed, e.Status),
            e => Assert.Equal((EdgeJournalStatus.Aborted, EdgeJournalEventType.CardWriteAborted, "CARD_WRITE_ABORTED"), (e.Status, e.EventType, e.AbortReason)));
    }

    [Fact]
    public void AnEntry_IsClosedOnlyOnce_AndOnlyIfItWasInProgress()
    {
        var closed = Journal.Begin(Entry());
        Journal.Confirm(closed, Proof);
        var final = Journal.Append(Entry());

        Assert.Throws<InvalidOperationException>(() => Journal.Confirm(closed, Proof));
        Assert.Throws<InvalidOperationException>(() => Journal.Abort(closed, "x"));
        Assert.Throws<InvalidOperationException>(() => Journal.Confirm(final, Proof));
        Assert.Throws<InvalidOperationException>(() => Journal.Abort(99, "x"));
        Assert.Equal(EdgeJournalStatus.Confirmed, Journal.Unsent(1)[0].Status);
    }

    [Fact]
    public void Unsent_IsInJournalOrder_AndBounded()
    {
        // L'horloge peut reculer : seul l'ordre du journal compte.
        foreach (var minutes in new[] { 5, 0, 10 })
            Journal.Append(Entry(T0.AddMinutes(minutes)));

        Assert.Equal([1L, 2L], Journal.Unsent(2).Select(e => e.Sequence));
        Assert.Equal([1L, 2L, 3L], UnsentSequences);
        Assert.Throws<ArgumentOutOfRangeException>(() => Journal.Unsent(0));
    }

    [Fact]
    public void AnAnsweredEntry_LeavesTheQueue_WhateverTheAnswer()
    {
        for (var i = 0; i < 3; i++)
            Journal.Append(Entry());

        Journal.RecordUploads([new EdgeJournalUpload(1, "RECORDED"), new EdgeJournalUpload(3, "INVALID")]);

        Assert.Equal([2L], UnsentSequences);
        Assert.Equal(1, Journal.UnsentCount);
    }

    [Fact]
    public void Answers_AreRecordedAllOrNothing()
    {
        Journal.Append(Entry());
        var inProgress = Journal.Begin(Entry());

        Assert.Throws<InvalidOperationException>(() => Journal.RecordUploads([new EdgeJournalUpload(1, "RECORDED"), new EdgeJournalUpload(99, "RECORDED")]));
        Assert.Throws<InvalidOperationException>(() => Journal.RecordUploads([new EdgeJournalUpload(1, "RECORDED"), new EdgeJournalUpload(inProgress, "RECORDED")]));

        Assert.Equal([1L], UnsentSequences);
    }

    [Fact]
    public void Purge_ErasesOldAnsweredEntries_NeverAnUnsentOne_AndNeverReusesASequence()
    {
        Journal.Append(Entry(T0));
        Journal.Append(Entry(T0));
        Journal.Append(Entry(T0.AddDays(2)));
        Journal.RecordUploads([new EdgeJournalUpload(1, "RECORDED"), new EdgeJournalUpload(3, "RECORDED")]);

        Assert.Equal(0, Journal.PurgeSent(T0));
        Assert.Equal(1, Journal.PurgeSent(T0.AddDays(1)));
        Assert.Equal(1, Journal.PurgeSent(T0.AddDays(30)));

        Assert.Equal([2L], UnsentSequences);
        Assert.Equal(4, Journal.Append(Entry()));
    }
}

/// <summary>Journal en mémoire.</summary>
public sealed class InMemoryEventJournalContractTests : EventJournalContract
{
    /// <inheritdoc />
    protected override IEventJournal Journal { get; } = new InMemoryEventJournal();
}

/// <summary>Journal sur disque.</summary>
public sealed class SqliteEventJournalContractTests : EventJournalContract, IDisposable
{
    private readonly EdgeDisk _disk = new();
    private readonly SqliteEdgeStore _store;

    public SqliteEventJournalContractTests() => _store = _disk.Open();

    /// <inheritdoc />
    protected override IEventJournal Journal => _store.Journal;

    public void Dispose()
    {
        _store.Dispose();
        _disk.Dispose();
    }
}
