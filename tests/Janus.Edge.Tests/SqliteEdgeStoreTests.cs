using System.Security.Cryptography;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;
using Janus.Edge.Storage;
using Microsoft.Data.Sqlite;
using static Janus.Edge.Tests.EdgeTestRig;
using static Janus.Edge.Tests.EventJournalContract;

namespace Janus.Edge.Tests;

/// <summary>Mémoire durable de la borne (lot 6C) : ce qui reste après une coupure de courant, et ce qui est refusé à l'ouverture.</summary>
public sealed class SqliteEdgeStoreTests : IDisposable
{
    private readonly EdgeDisk _disk = new();
    private readonly EdgeTestRig _rig = new();

    public void Dispose() => _disk.Dispose();

    private PassageProcessor Processor(SqliteEdgeStore store) =>
        new(_rig.Reader, _rig.Sam, store.Journal, store.CounterHistory, _rig.Signal, _rig.Clock, "BUS-001");

    private PassageOutcome Tap(SqliteEdgeStore store, VirtualDesfireCard card)
    {
        _rig.Reader.Present(card);
        return Processor(store).Process(Boarding(), Data())!;
    }

    [Fact]
    public void APassageSignalledToTheTraveller_IsStillThereAfterAPowerCut()
    {
        using var store = _disk.Open();
        var outcome = Tap(store, IssueCard());
        Assert.True(outcome.Signal.Accepted);

        using var after = SqliteEdgeStore.Open(_disk.CutPower(), "BUS-001");

        var entry = Assert.Single(after.Journal.Unsent(10));
        Assert.Equal((outcome.JournalSequence, EdgeJournalStatus.Confirmed, outcome.Proof), (entry.Sequence, entry.Status, entry.Proof));
        Assert.Equal(outcome.Proof!.TransactionCounter, after.CounterHistory.LastKnown(Uid));
        Assert.Equal(outcome.JournalSequence + 1, after.Journal.Append(Entry()));
    }

    [Fact]
    public void AWriteCutHalfway_IsUndone_AndTheOlderOnesRemain()
    {
        using var store = _disk.Open();
        store.Journal.Append(Entry());
        store.Journal.Append(Entry());

        using var after = SqliteEdgeStore.Open(_disk.CutPower(lostBytes: 10), "BUS-001");

        Assert.Equal([1L], after.Journal.Unsent(10).Select(e => e.Sequence));
        Assert.Equal(2, after.Journal.Append(Entry()));
    }

    [Fact]
    public void APowerCutBetweenTheCardAndItsConfirmation_LeavesTheEntryInProgress_NeverSent()
    {
        using var store = _disk.Open();
        var sequence = store.Journal.Begin(Entry());

        using var after = SqliteEdgeStore.Open(_disk.CutPower(), "BUS-001");

        Assert.Equal(EdgeJournalStatus.InProgress, after.Journal.Find(sequence)!.Status);
        Assert.Equal(0, after.Journal.UnsentCount);
        Assert.Equal(sequence + 1, after.Journal.Append(Entry()));
        Assert.Equal(0, after.Journal.PurgeSent(DateTimeOffset.MaxValue));
    }

    [Fact]
    public void ACardRestoredToAnEarlierState_IsRefusedAfterARestart()
    {
        var card = IssueCard();
        var earlier = VirtualCardIssuer.CaptureState(card);
        using (var store = _disk.Open())
            Assert.True(Tap(store, card).Decision.IsAccepted);
        _rig.Clock.Now = T0.AddMinutes(5);

        using var restarted = _disk.Open();

        Assert.Equal(SubscriptionValidationReasons.CardCounterRewind, Tap(restarted, earlier).Decision.Reason);
    }

    [Fact]
    public void TheCounterOfACard_NeverGoesBack()
    {
        using var store = _disk.Open();
        Assert.True(store.CounterHistory.SurvivesRestart);
        Assert.Null(store.CounterHistory.LastKnown(Uid));

        foreach (var counter in new long[] { 5, 9, 3 })
            store.CounterHistory.Record(Uid.ToLowerInvariant(), counter);

        Assert.Equal(9, store.CounterHistory.LastKnown(Uid));
        Assert.Null(store.CounterHistory.LastKnown("04FFFFFFFFFFFF"));
    }

    [Fact]
    public void WhenTheDiskFails_TheCardIsNotWritten_TheTerminalIsInFault_AndTheCounterIsKeptInMemory()
    {
        var card = IssueCard();
        var store = _disk.Open();
        store.CounterHistory.Record(Uid, 0);
        store.Dispose();

        var outcome = Tap(store, card);

        Assert.True(outcome.EquipmentFault);
        Assert.Equal(new PassengerSignal(false, EdgeSignalReasons.JournalUnavailable), outcome.Signal);
        Assert.Equal(0, card.TransactionCounter);
        store.CounterHistory.Record(Uid, 4);
        Assert.Equal(4, store.CounterHistory.LastKnown(Uid));
        Assert.Throws<JournalUnavailableException>(() => store.Journal.Append(Entry()));
        Assert.Throws<JournalUnavailableException>(() => store.Journal.UnsentCount);
    }

    [Fact]
    public void ANewDisk_ContinuesAfterTheLastPassageThePlatformReceived_AndNeverGoesBack()
    {
        using (var fresh = _disk.Open(resumeAfterSequence: 41))
        {
            Assert.Equal(42, fresh.Journal.Append(Entry()));
            // Le passage est reçu puis effacé : seul le compteur de séquences sait encore qu'il a existé.
            fresh.Journal.RecordUploads([new EdgeJournalUpload(42, "RECORDED")]);
            Assert.Equal(1, fresh.Journal.PurgeSent(DateTimeOffset.MaxValue));
        }
        using (var behind = _disk.Open(resumeAfterSequence: 10))
            Assert.Equal(43, behind.Journal.Append(Entry()));
        using var ahead = _disk.Open(resumeAfterSequence: 100);
        Assert.Equal(101, ahead.Journal.Append(Entry()));
        Assert.Throws<ArgumentOutOfRangeException>(() => _disk.Open(resumeAfterSequence: -1));
    }

    [Fact]
    public void ANewDiskOnAKnownTerminal_LeavesAVisibleGap_Once()
    {
        using var store = _disk.Open();
        store.ResumeAfter(41);
        store.ResumeAfter(41);
        Assert.Equal(43, store.Journal.Append(Entry())); // 42 manque : l'ancien disque a pu perdre des passages
        store.ResumeAfter(43);
        store.ResumeAfter(20);
        Assert.Equal(44, store.Journal.Append(Entry()));
    }

    [Fact]
    public void TheDiskCheck_ReallyWrites_EveryTime()
    {
        using var store = _disk.Open();
        byte[] Written()
        {
            using var log = new FileStream(_disk.Path + "-wal", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return SHA256.HashData(log);
        }
        store.CheckWritable();
        for (var i = 0; i < 3; i++)
        {
            var before = Written();
            store.CheckWritable();
            Assert.NotEqual(before, Written());
        }
        Assert.Equal(1, store.Journal.Append(Entry()));
    }

    [Fact]
    public void TheMemoryOfAnotherTerminal_OrOneAlreadyOpen_IsRefused()
    {
        using (var store = _disk.Open())
        {
            store.Journal.Append(Entry());
            Assert.Throws<JournalUnavailableException>(() => _disk.Open());
        }
        Assert.Contains("BUS-002", Assert.Throws<JournalUnavailableException>(() => _disk.Open("BUS-002")).Message, StringComparison.Ordinal);
        using var again = _disk.Open();
        Assert.Equal(1, again.Journal.UnsentCount);
    }

    [Fact]
    public void ADamagedFile_IsRefused_AndLeftUntouched()
    {
        using (var store = _disk.Open())
        {
            for (var i = 0; i < 200; i++)
                store.Journal.Append(Entry());
        }
        var bytes = File.ReadAllBytes(_disk.Path);
        Array.Fill(bytes, (byte)0xA5, 8192, 16384);
        File.WriteAllBytes(_disk.Path, bytes);

        Assert.Throws<JournalUnavailableException>(() => _disk.Open());

        Assert.Equal(bytes, File.ReadAllBytes(_disk.Path));
    }

    [Fact]
    public void AMemoryFromBeforeTheCodeReader_IsUpgraded_AndKeepsItsPassages()
    {
        using (var store = _disk.Open())
            store.Journal.Append(Entry());
        using (var connection = new SqliteConnection($"Data Source={_disk.Path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE Passes; PRAGMA user_version = 1";
            command.ExecuteNonQuery();
        }
        for (var start = 0; start < 2; start++)
        {
            using var store = _disk.Open();
            Assert.Equal((1, 0), (store.Journal.UnsentCount, store.Passes.UnsentCount));
        }
    }

    [Fact]
    public void AFileThatIsNotAMemory_OrFromALaterVersion_IsRefused()
    {
        using (_disk.Open()) { }
        using (var connection = new SqliteConnection($"Data Source={_disk.Path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 3";
            command.ExecuteNonQuery();
        }
        Assert.Contains("format 3", Assert.Throws<JournalUnavailableException>(() => _disk.Open()).Message, StringComparison.Ordinal);

        File.WriteAllText(_disk.Path, new string('x', 5000));
        Assert.Throws<JournalUnavailableException>(() => _disk.Open());
        Assert.Throws<JournalUnavailableException>(() => SqliteEdgeStore.Open(System.IO.Path.GetTempPath(), "BUS-001"));
    }

    [Fact]
    public void TheFile_HoldsCardNumbers_SoOnlyTheTerminalAccountReadsIt()
    {
        using var store = _disk.Open();
        store.Journal.Append(Entry());
        if (OperatingSystem.IsWindows())
            return;
        foreach (var file in Directory.GetFiles(System.IO.Path.GetDirectoryName(_disk.Path)!))
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
    }
}
