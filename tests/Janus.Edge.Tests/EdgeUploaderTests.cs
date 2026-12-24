using System.Security.Cryptography;
using Janus.Domain.EdgeSync;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;
using Janus.Edge.Storage;
using Janus.Edge.Upload;
using static Janus.Edge.Tests.EdgeTestRig;
using static Janus.Edge.Tests.EventJournalContract;

namespace Janus.Edge.Tests;

/// <summary>File d'envoi et listes gardées (lot 6C), jusqu'au trajet complet : coupure de réseau, coupure de courant, retour.</summary>
public sealed class EdgeUploaderTests : IDisposable
{
    private readonly EdgeDisk _disk = new();
    private readonly FakePlatform _platform = new();
    private readonly InMemoryEventJournal _journal = new();
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly EdgeTestRig _rig = new();

    public void Dispose()
    {
        _key.Dispose();
        _disk.Dispose();
    }

    /// <summary>Plateforme qui retient chaque passage reçu, et répond DUPLICATE au second envoi.</summary>
    private sealed class FakePlatform : IEdgePlatform
    {
        public List<EdgeBatchEventBody> Received { get; } = [];
        public List<int> Batches { get; } = [];
        public bool Offline { get; set; }
        public bool Refusing { get; set; }
        public bool LoseNextAnswer { get; set; }
        public HashSet<long> Unreadable { get; } = [];
        public List<int> Weights { get; } = [];
        public int TooSlowAbove { get; set; } = int.MaxValue;
        public string? UnreadableError { get; set; } = "invalid_json";
        public Func<EdgeBatchEventBody, bool> Answers { get; set; } = _ => true;

        public Task<IReadOnlyList<EdgeUploadResult>> SendBatchAsync(Guid batchId, long listVersion, IReadOnlyList<EdgeBatchEventBody> events, CancellationToken cancellationToken)
        {
            if (Offline) throw new EdgePlatformUnavailableException();
            if (Refusing) throw new EdgePlatformException(401, "revoked_token");
            if (events.Count > TooSlowAbove) throw new EdgePlatformUnavailableException("The platform did not answer in time.");
            if (events.Any(e => Unreadable.Contains(e.Sequence))) throw new EdgePlatformException(400, UnreadableError);
            Batches.Add(events.Count);
            Weights.Add(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(events, System.Text.Json.JsonSerializerOptions.Web).Length);
            var results = new List<EdgeUploadResult>();
            foreach (var item in events)
            {
                var known = Received.Exists(r => r.EventId == item.EventId);
                if (!known) Received.Add(item);
                if (Answers(item)) results.Add(new EdgeUploadResult(item.EventId, item.Sequence, known ? "DUPLICATE" : "RECORDED", [], null));
            }
            if (LoseNextAnswer)
            {
                LoseNextAnswer = false;
                throw new EdgePlatformUnavailableException();
            }
            return Task.FromResult<IReadOnlyList<EdgeUploadResult>>(results);
        }

        public Task<string> GetListsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ThePassages_LeaveInOrder_BatchAfterBatch()
    {
        for (var i = 0; i < 5; i++)
            _journal.Append(Entry());

        var results = await new EdgeUploader(_journal, _platform, maxEventsPerBatch: 2).SyncAsync(1);

        Assert.Equal([2, 2, 1], _platform.Batches);
        Assert.Equal([1L, 2L, 3L, 4L, 5L], _platform.Received.Select(e => e.Sequence));
        Assert.Equal(5, results.Count);
        Assert.Equal(0, _journal.UnsentCount);
        Assert.Empty(await new EdgeUploader(_journal, _platform).SyncAsync(1));
        Assert.Equal(3, _platform.Batches.Count);
    }

    [Fact]
    public async Task ALostAnswer_SendsThePassageAgain_AndThePlatformKeepsItOnce()
    {
        _journal.Append(Entry());
        var uploader = new EdgeUploader(_journal, _platform);
        _platform.LoseNextAnswer = true;

        Assert.Empty(await uploader.SyncAsync(1));
        Assert.Equal(1, _journal.UnsentCount);
        Assert.Equal("DUPLICATE", Assert.Single(await uploader.SyncAsync(1)).Result);

        Assert.Single(_platform.Received);
        Assert.Equal(0, _journal.UnsentCount);
    }

    [Fact]
    public async Task APassageWithoutAnswer_StaysInTheQueue_WithoutBlockingTheOthersOrLoopingForever()
    {
        for (var i = 0; i < 3; i++)
            _journal.Append(Entry());
        _platform.Answers = e => e.Sequence != 2;

        Assert.Equal(2, (await new EdgeUploader(_journal, _platform).SyncAsync(1)).Count);

        Assert.Equal([2L], _journal.Unsent(10).Select(e => e.Sequence));
        Assert.Equal([3], _platform.Batches);
    }

    [Fact]
    public async Task ARefusedBatch_KeepsEveryPassage()
    {
        _journal.Append(Entry());
        _platform.Refusing = true;
        await Assert.ThrowsAsync<EdgePlatformException>(() => new EdgeUploader(_journal, _platform).SyncAsync(1));
        Assert.Equal(1, _journal.UnsentCount);
    }

    [Fact]
    public async Task AFullBatch_StaysUnderTheWeightThePlatformAccepts()
    {
        for (var i = 0; i < 1_200; i++)
            _journal.Append(Entry());
        await new EdgeUploader(_journal, _platform).SyncAsync(1);
        Assert.Equal(1_200, _platform.Received.Count);
        Assert.All(_platform.Weights, weight => Assert.InRange(weight, 1, 256 * 1024));
        Assert.InRange(_platform.Batches.Count, 2, 6); // aucun envoi perdu à chercher la bonne taille
    }

    [Fact]
    public async Task OnASlowLink_TheBatchesShrink_UntilTheyPass_ThenGrowAgain()
    {
        for (var i = 0; i < 900; i++)
            _journal.Append(Entry());
        _platform.TooSlowAbove = 100;
        var uploader = new EdgeUploader(_journal, _platform);
        var attempts = 0;
        while (_journal.UnsentCount > 0 && attempts < 40)
        {
            await uploader.RunAsync(1);
            attempts++;
        }
        Assert.Equal(0, _journal.UnsentCount);
        Assert.Equal(900, _platform.Received.Count);

        _platform.TooSlowAbove = int.MaxValue;
        for (var i = 0; i < 4_000; i++)
            _journal.Append(Entry());
        _platform.Batches.Clear();
        await uploader.RunAsync(1);
        Assert.True(_platform.Batches.Max() > 200);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(150)]
    public async Task ManyUnreadablePassages_AmongGoodOnes_NeverBlockTheQueue(int count)
    {
        for (var i = 0; i < 600; i++)
            _journal.Append(Entry());
        _platform.Unreadable.UnionWith(Enumerable.Range(0, count).Select(i => (long)(i * (600 / count) + 2)));
        for (var i = 0; i < 3 && _journal.UnsentCount > 0; i++)
            await new EdgeUploader(_journal, _platform).SyncAsync(1);
        Assert.Equal(0, _journal.UnsentCount);
        Assert.Equal(600 - count, _platform.Received.Count);
    }

    [Theory]
    [InlineData(21)]
    [InlineData(300)]
    public async Task WhenTheOldestPassagesAreAllUnreadable_TheOthersStillLeave(int count)
    {
        for (var i = 0; i < 600; i++)
            _journal.Append(Entry());
        _platform.Unreadable.UnionWith(Enumerable.Range(1, count).Select(i => (long)i));
        for (var i = 0; i < 20 && _journal.UnsentCount > 0; i++)
            await new EdgeUploader(_journal, _platform).SyncAsync(1);
        Assert.Equal(0, _journal.UnsentCount);
        Assert.Equal(600 - count, _platform.Received.Count);
    }

    [Fact]
    public async Task OnASlowLink_MostSendsPass()
    {
        for (var i = 0; i < 3_000; i++)
            _journal.Append(Entry());
        _platform.TooSlowAbove = 100;
        var uploader = new EdgeUploader(_journal, _platform);
        var cuts = 0;
        while (_journal.UnsentCount > 0)
        {
            if (!(await uploader.RunAsync(1)).Reached)
                cuts++;
        }
        Assert.InRange(cuts, 1, _platform.Batches.Count / 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(4, 5, 9)]
    [InlineData(1, 2, 3)]
    [InlineData(10)]
    public async Task APassageThePlatformCannotRead_NeverHoldsBackTheOthers(params int[] unreadable)
    {
        for (var i = 0; i < 10; i++)
            _journal.Append(Entry());
        _platform.Unreadable.UnionWith(unreadable.Select(u => (long)u));

        var results = await new EdgeUploader(_journal, _platform).SyncAsync(1);

        Assert.Equal(Enumerable.Range(1, 10).Except(unreadable).Select(s => (long)s), _platform.Received.Select(e => e.Sequence));
        Assert.Equal(unreadable.Select(u => (long)u), results.Where(r => r.Result == "INVALID").Select(r => r.Sequence));
        Assert.Equal(0, _journal.UnsentCount);
    }

    [Theory]
    [InlineData("invalid_json")]
    [InlineData(null)]
    public async Task WhenEverythingIsRefused_NothingLeavesTheQueue(string? error)
    {
        for (var i = 0; i < 30; i++)
            _journal.Append(Entry());
        _platform.UnreadableError = error;
        _platform.Unreadable.UnionWith(Enumerable.Range(1, 30).Select(i => (long)i));

        await Assert.ThrowsAsync<EdgePlatformException>(() => new EdgeUploader(_journal, _platform).SyncAsync(1));

        Assert.Equal(30, _journal.UnsentCount);
        Assert.Empty(_platform.Received);
    }

    [Fact]
    public async Task ASinglePassageThePlatformCannotRead_WaitsForProofThatOthersPass()
    {
        _journal.Append(Entry());
        _platform.Unreadable.Add(1);
        Assert.Empty(await new EdgeUploader(_journal, _platform).SyncAsync(1));
        Assert.Equal(1, _journal.UnsentCount);
        _journal.Append(Entry());
        Assert.Equal(2, (await new EdgeUploader(_journal, _platform).SyncAsync(1)).Count);
        Assert.Equal(0, _journal.UnsentCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public void ABatchSizeThePlatformWouldRefuse_IsRefusedHere(int size) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new EdgeUploader(_journal, _platform, size));

    // ---- listes gardées ----

    private EquipmentLists NewLists(long version, params string[] opposed) => new("DEMO", version, _rig.Clock.Now.ToUnixTimeSeconds(), opposed, [], [], "Africa/Tunis", 180);

    private string Signed(EquipmentLists lists) => SignedLists.Sign(lists, _key);

    private EdgeLists Lists(IEquipmentListStore store) => new(store, Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo()), "DEMO", _rig.Clock);

    [Fact]
    public void AcceptedLists_AreBackAfterARestart_AndOlderOnesAreStillRefused()
    {
        using (var store = _disk.Open())
        {
            var lists = Lists(store.Lists);
            Assert.False(lists.Restore());
            lists.Apply(Signed(NewLists(20, Uid)));
        }

        using var restarted = _disk.Open();
        var back = Lists(restarted.Lists);
        Assert.Null(back.Current);
        Assert.True(back.Restore());

        Assert.Equal([Uid], back.Current!.Cards);
        Assert.Throws<SignedListsException>(() => back.Apply(Signed(NewLists(19))));
        Assert.Equal(20, back.Current.Version);
    }

    [Fact]
    public void ListsChangedOnTheDisk_AreNeverApplied()
    {
        using var forger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var store = _disk.Open();
        store.Lists.Save(SignedLists.Sign(NewLists(99), forger));

        var lists = Lists(store.Lists);

        Assert.False(lists.Restore());
        Assert.Null(lists.Current);
        lists.Apply(Signed(NewLists(1)));
        Assert.Equal(1, lists.Current!.Version);
    }

    [Fact]
    public void WhenTheDiskFails_NewListsStillApply()
    {
        var store = _disk.Open();
        var lists = Lists(store.Lists);
        store.Dispose();

        lists.Apply(Signed(NewLists(5, Uid)));

        Assert.Equal([Uid], lists.Current!.Cards);
    }

    // ---- le trajet complet ----

    [Fact]
    public async Task ABusWithoutNetwork_ThatLosesPower_KeepsWorking_AndSendsEveryPassageOnce()
    {
        var cards = Enumerable.Range(1, 4).Select(i => IssueCard(uid: $"04A1B2C3D4E5{i:X2}")).ToList();
        _platform.Offline = true;
        string disk;

        // Matin : trois passages sans réseau, puis le courant est coupé.
        using (var store = _disk.Open())
        {
            var lists = Lists(store.Lists);
            lists.Apply(Signed(NewLists(1)));
            foreach (var card in cards.Take(3))
                Assert.True(Tap(store, lists, card).Signal.Accepted);
            Assert.Empty(await new EdgeUploader(store.Journal, _platform).SyncAsync(1));
            disk = _disk.CutPower();
        }

        // La borne se rallume, toujours sans réseau : elle a ses listes et reprend sa suite.
        _rig.Clock.Now = T0.AddMinutes(20);
        using var after = SqliteEdgeStore.Open(disk, "BUS-001");
        var restored = Lists(after.Lists);
        Assert.True(restored.Restore());
        Assert.Equal(4, Tap(after, restored, cards[3]).JournalSequence);
        Assert.Equal(4, after.Journal.UnsentCount);

        // Le réseau revient, mais la première réponse se perd.
        _platform.Offline = false;
        _platform.LoseNextAnswer = true;
        var uploader = new EdgeUploader(after.Journal, _platform);
        await uploader.SyncAsync(1);
        await uploader.SyncAsync(1);

        Assert.Equal([1L, 2L, 3L, 4L], _platform.Received.Select(e => e.Sequence));
        Assert.All(_platform.Received, e => Assert.Equal("CONFIRMED", e.Status));
        Assert.Equal(0, after.Journal.UnsentCount);
    }

    private PassageOutcome Tap(SqliteEdgeStore store, EdgeLists lists, VirtualDesfireCard card)
    {
        _rig.Reader.Present(card);
        return new PassageProcessor(_rig.Reader, _rig.Sam, store.Journal, store.CounterHistory, _rig.Signal, _rig.Clock, "BUS-001")
            .Process(Boarding(), new EdgeDecisionData(lists.Current!.ToSubscriptionLists(), SubscriptionRuleSettings.Default()))!;
    }
}
