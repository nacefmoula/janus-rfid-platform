using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;
using static Janus.Edge.Tests.EdgeTestRig;

namespace Janus.Edge.Tests;

/// <summary>
/// Journal en mémoire de la borne (lot 7.3a) : une borne hébergée redémarrée reprend sa suite après le dernier passage
/// reçu par la plateforme, sans trou ni doublon de séquence.
/// </summary>
public class EventJournalTests
{
    [Fact]
    public void ANewJournal_StartsAtSequenceOne()
    {
        var rig = new EdgeTestRig();
        rig.Reader.Present(IssueCard(contracts: []));
        rig.Processor.Process(Boarding(), Data());
        Assert.Equal(1, Assert.Single(rig.Journal.Entries).Sequence);
    }

    [Fact]
    public void AResumedJournal_ContinuesAfterTheLastReceivedSequence()
    {
        var journal = new InMemoryEventJournal(41);
        var rig = new EdgeTestRig();
        var processor = new PassageProcessor(rig.Reader, rig.Sam, journal, rig.CounterHistory, rig.Signal, rig.Clock, "BUS-001");
        rig.Reader.Present(IssueCard(contracts: []));

        var first = processor.Process(Boarding(), Data())!;
        var second = processor.Process(Boarding(), Data())!;

        Assert.Equal(42, first.JournalSequence);
        Assert.Equal(43, second.JournalSequence);
        Assert.Equal([42L, 43L], journal.Entries.Select(e => e.Sequence));
    }

    [Fact]
    public void ANegativeStartingSequence_IsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new InMemoryEventJournal(-1));

    [Fact]
    public void AnInProgressEntry_IsNeverSentToThePlatform()
    {
        var journal = new InMemoryEventJournal();
        var rig = new EdgeTestRig();
        var card = IssueCard();
        card.TearOnNextCommit = true;
        var processor = new PassageProcessor(rig.Reader, rig.Sam, journal, rig.CounterHistory, rig.Signal, rig.Clock, "BUS-001");
        journal.AfterBegin = entry => Assert.Throws<InvalidOperationException>(() => Upload.EdgeBatchEvents.ToEvent(entry));
        rig.Reader.Present(card);

        processor.Process(Boarding(), Data());

        var aborted = Assert.Single(journal.Entries);
        Assert.Equal(EdgeJournalStatus.Aborted, aborted.Status);
        Assert.Equal("ABORTED", Upload.EdgeBatchEvents.ToEvent(aborted).Status);
        Assert.Equal("CARD_WRITE_ABORTED", Upload.EdgeBatchEvents.ToEvent(aborted).Kind);
    }
}
