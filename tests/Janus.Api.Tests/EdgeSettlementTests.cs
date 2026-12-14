using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Features.EdgeSync;
using Janus.Domain.EdgeSync;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 6A.2 : règlement des passages remontés (ADR-009 §3.1, S1 à S10). Depuis le lot 7.0b (ADR-010 §10.1), seul reste
/// le suivi de la suite des compteurs : aucun débit, aucun ajustement, aucune écriture au journal comptable.
/// Chaque test enrôle ses bornes et émet ses cartes : les suites de compteurs restent indépendantes.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public class EdgeSettlementTests : IAsyncLifetime
{
    private const string Url = "/api/terminals/me/validation-batches";
    private readonly JanusApiFactory _factory = new();
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    // ---------------------------------------------------------------- helpers

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string? token, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(req);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage resp)
    {
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private async Task<(string Code, string Token)> EnrollAsync(HttpClient? client = null)
    {
        var code = "BORNE-" + Suffix();
        using var resp = await SendAsync(client ?? _client, HttpMethod.Post, $"/api/organizations/{OrganizationDefaults.DemoOrganizationCode}/terminals",
            JanusApiFactory.AdminToken, new { code, label = "Borne " + code });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (code, (await JsonAsync(resp)).GetProperty("token").GetString()!);
    }

    /// <summary>Carte connue de la plateforme, sans solde (lot 7.3b : le porte-monnaie est figé, une carte naît à solde nul).</summary>
    private static async Task<int> CreateCardAsync(JanusApiFactory factory, string uid)
    {
        using var db = factory.CreateDbContext();
        var card = new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = uid, Status = CardStatus.Active, Label = "Carte " + uid };
        db.Cards.Add(card);
        await db.SaveChangesAsync();
        return card.Id;
    }

    private Task<int> CreateCardAsync(string uid) => CreateCardAsync(_factory, uid);

    private EdgeBench NewBench(string terminalCode) => new(terminalCode, _factory.SimulatedTime.GetUtcNow() + TimeSpan.FromMinutes(-30));

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string token, IEnumerable<EdgeJournalEntry> entries)
    {
        using var resp = await SendAsync(client, HttpMethod.Post, Url, token, EdgeBench.Batch(entries.Select(EdgeBench.ToEvent)));
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.OK, $"{(int)resp.StatusCode}: {body}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    private Task<JsonElement> PostOkAsync(string token, params EdgeJournalEntry[] entries) => PostOkAsync(_client, token, entries);

    private static async Task<List<EdgeSettlement>> SettlementsAsync(JanusApiFactory factory, int cardId)
    {
        using var db = factory.CreateDbContext();
        return await db.EdgeSettlements.AsNoTracking().Where(s => s.CardId == cardId).OrderBy(s => s.Id).ToListAsync();
    }

    private Task<List<EdgeSettlement>> SettlementsAsync(int cardId) => SettlementsAsync(_factory, cardId);

    /// <summary>Identifiants des événements réglés, dans l'ordre des règlements donnés.</summary>
    private async Task<List<Guid>> PassageEventIdsAsync(IEnumerable<EdgeSettlement> settlements)
    {
        using var db = _factory.CreateDbContext();
        var ids = settlements.Select(s => s.EdgePassageId!.Value).ToList();
        var events = await db.EdgePassages.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.EventId);
        return [.. ids.Select(id => events[id])];
    }

    private async Task<List<EdgeAnomaly>> AnomaliesAsync(string uid, params string[] types)
    {
        using var db = _factory.CreateDbContext();
        return await db.EdgeAnomalies.AsNoTracking().Where(a => a.CardUid == uid && types.Contains(a.Type)).OrderBy(a => a.Id).ToListAsync();
    }

    private static readonly string[] SettlementAnomalies =
        [EdgeAnomalyTypes.MirrorMismatch, EdgeAnomalyTypes.CardCounterGap, EdgeAnomalyTypes.CardCounterRewind];

    /// <summary>
    /// Aucun argent (lots 7.0b et 7.3b) : solde nul et inchangé, aucune écriture de journal, aucune transaction tarifaire,
    /// et des règlements sans montant ni motif d'ajustement.
    /// </summary>
    private static async Task AssertNoMoneyAsync(JanusApiFactory factory, int cardId)
    {
        using var db = factory.CreateDbContext();
        Assert.Equal(0, await db.Cards.Where(c => c.Id == cardId).Select(c => c.BalanceMillimes).SingleAsync());
        Assert.False(await db.WalletLedgerEntries.AnyAsync(l => l.CardId == cardId));
        Assert.False(await db.FareTransactions.AnyAsync(f => f.CardId == cardId));
        var settlements = await db.EdgeSettlements.AsNoTracking().Where(s => s.CardId == cardId).ToListAsync();
        Assert.All(settlements, s => Assert.Equal((0, 0, 0, (string?)null, 0L),
            (s.DebitMillimes, s.CreditMillimes, s.AdjustmentMillimes, s.AdjustmentReason, s.LedgerWatermark)));
        Assert.All(settlements, s => Assert.Equal(s.MirrorBeforeMillimes, s.MirrorAfterMillimes));
    }

    private Task AssertNoMoneyAsync(int cardId) => AssertNoMoneyAsync(_factory, cardId);

    private Task<EdgeCardSettlement> SettleAsync(int cardId) =>
        _factory.Services.GetRequiredService<EdgeSettlementService>().SettleCardAsync(cardId);

    /// <summary>Deux bornes qui voient la même carte l'une après l'autre : une horloge commune, hors anti-retour.</summary>
    private sealed class SharedClock(DateTimeOffset start)
    {
        private DateTimeOffset _now = start;

        public EdgeJournalEntry Tap(EdgeBench bench, VirtualDesfireCard card, string line = "L1")
        {
            bench.Clock.SetUtcNow(_now);
            var entry = bench.Tap(card, line);
            _now = bench.Clock.GetUtcNow();
            return entry;
        }
    }

    // ---------------------------------------------------------------- règlement après chaque lot (S1, S2)

    [Fact]
    public async Task Settle01_ConfirmedPassages_AreSettledAfterTheBatch_InCounterOrder_WithoutMoney()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid);
        var card = bench.Issue(uid);
        var entries = new[] { bench.Tap(card), bench.Tap(card) };

        // Arrivée dans le désordre : le règlement suit le compteur de la carte, pas l'ordre du lot.
        var body = await PostOkAsync(token, entries[1], entries[0]);

        // La réponse à la borne ne change pas : elle décrit la réception, sans solde.
        Assert.DoesNotContain("Millimes", body.GetRawText(), StringComparison.Ordinal);
        var settlements = await SettlementsAsync(cardId);
        Assert.Equal([1L, 2L], settlements.Select(s => s.Counter));
        Assert.All(settlements, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        Assert.All(settlements, s => Assert.Equal(0, s.MirrorBeforeMillimes));
        Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
        await AssertNoMoneyAsync(cardId);
    }

    [Fact]
    public async Task Settle02_ARefusalWithoutCardWrite_AnInvalidSeal_AndAnUnknownCard_AreNotSettled()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var emptyUid = EdgeBench.NewUid();
        var emptyId = await CreateCardAsync(emptyUid);
        var refused = bench.Tap(bench.Issue(emptyUid, contracts: []));
        var sealedUid = EdgeBench.NewUid();
        var sealedId = await CreateCardAsync(sealedUid);
        var genuine = bench.Tap(bench.Issue(sealedUid));
        var unknown = bench.Tap(bench.Issue(EdgeBench.NewUid()));
        Assert.Equal(EdgeJournalStatus.Final, refused.Status);

        var tampered = EdgeBench.ToEvent(genuine);
        tampered["sectionId"] = "S9";
        using (var resp = await SendAsync(_client, HttpMethod.Post, Url, token,
            EdgeBench.Batch([EdgeBench.ToEvent(refused), tampered, EdgeBench.ToEvent(unknown)])))
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        Assert.Empty(await SettlementsAsync(emptyId));
        Assert.Empty(await SettlementsAsync(sealedId));
        await AssertNoMoneyAsync(sealedId);
        using var db = _factory.CreateDbContext();
        Assert.False(await db.EdgeSettlements.AnyAsync(s => s.CardUid == unknown.CardUid));
    }

    // ---------------------------------------------------------------- concurrence

    [Fact]
    public async Task Settle05_TwoBatchesOfTheSameCard_FromTwoTerminalsAtOnce_AreSettledOnce_InCounterOrder()
    {
        var (codeA, tokenA) = await EnrollAsync();
        var (codeB, tokenB) = await EnrollAsync();
        var benchA = NewBench(codeA);
        var benchB = NewBench(codeB);
        using var clientB = _factory.CreateClient();
        for (var round = 0; round < 10; round++)
        {
            var uid = EdgeBench.NewUid();
            var cardId = await CreateCardAsync(uid);
            var card = benchA.Issue(uid);
            var clock = new SharedClock(_factory.SimulatedTime.GetUtcNow() - TimeSpan.FromMinutes(30));
            // Compteurs entremêlés : A écrit 1 et 3, B écrit 2 et 4.
            var a1 = clock.Tap(benchA, card);
            var b2 = clock.Tap(benchB, card);
            var a3 = clock.Tap(benchA, card);
            var b4 = clock.Tap(benchB, card);

            await Task.WhenAll(PostOkAsync(_client, tokenA, [a1, a3]), PostOkAsync(clientB, tokenB, [b2, b4]));

            var settlements = await SettlementsAsync(cardId);
            Assert.Equal([1L, 2L, 3L, 4L], settlements.OrderBy(s => s.Counter).Select(s => s.Counter));
            Assert.All(settlements, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
            Assert.Equal([a1.EventId, b2.EventId, a3.EventId, b4.EventId], await PassageEventIdsAsync(settlements.OrderBy(s => s.Counter)));
            Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
            await AssertNoMoneyAsync(cardId);
        }
    }

    [Fact]
    public async Task Settle06_ACloneWritingTheSameCounter_OnAnotherTerminalAtOnce_IsNeverPostedTwice()
    {
        var (codeA, tokenA) = await EnrollAsync();
        var (codeB, tokenB) = await EnrollAsync();
        var benchA = NewBench(codeA);
        var benchB = NewBench(codeB);
        using var clientB = _factory.CreateClient();
        for (var round = 0; round < 5; round++)
        {
            var uid = EdgeBench.NewUid();
            var cardId = await CreateCardAsync(uid);
            var card = benchA.Issue(uid);
            var clone = VirtualCardIssuer.CaptureState(card);
            var clock = new SharedClock(_factory.SimulatedTime.GetUtcNow() - TimeSpan.FromMinutes(30));
            var original = clock.Tap(benchA, card);
            var copy = clock.Tap(benchB, clone);
            Assert.Equal(original.Proof!.TransactionCounter, copy.Proof!.TransactionCounter);

            await Task.WhenAll(PostOkAsync(_client, tokenA, [original]), PostOkAsync(clientB, tokenB, [copy]));

            var settlements = await SettlementsAsync(cardId);
            Assert.Equal([EdgeSettlementOutcomes.Posted, EdgeSettlementOutcomes.RewindNotPosted], settlements.Select(s => s.Outcome).Order(StringComparer.Ordinal));
            var rewind = Assert.Single(await AnomaliesAsync(uid, EdgeAnomalyTypes.CardCounterRewind));
            Assert.Equal("detectedBy=platform, counter=1", rewind.Detail);
            await AssertNoMoneyAsync(cardId);
        }
    }

    [Fact]
    public async Task Settle07_TheSameBatchSentTwiceAtOnce_IsSettledOnce()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid);
        var card = bench.Issue(uid);
        var entries = new[] { bench.Tap(card), bench.Tap(card) };
        var batch = EdgeBench.Batch(entries.Select(EdgeBench.ToEvent));
        using var second = _factory.CreateClient();

        var answers = await Task.WhenAll(SendAsync(_client, HttpMethod.Post, Url, token, batch), SendAsync(second, HttpMethod.Post, Url, token, batch));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Equal([1L, 2L], (await SettlementsAsync(cardId)).Select(s => s.Counter));
        await AssertNoMoneyAsync(cardId);
    }

    // ---------------------------------------------------------------- trou de compteur, puis passage en retard

    [Fact]
    public async Task Settle08_AGap_IsClosedAfterSevenDays_ThenTheMissingPassageArrivesLate_AndIsAttachedToItsPlace()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid);
        var card = bench.Issue(uid);
        var (first, missing, third) = (bench.Tap(card), bench.Tap(card), bench.Tap(card));

        // 1 et 3 arrivent, 2 manque : 3 attend.
        await PostOkAsync(token, first, third);
        Assert.Equal([1L], (await SettlementsAsync(cardId)).Select(s => s.Counter));

        // 7 jours moins une minute : rien.
        _factory.SimulatedTime.Advance(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        Assert.Equal(2L, (await SettleAsync(cardId)).WaitingForCounter);
        Assert.Single(await SettlementsAsync(cardId));

        // 7 jours : le trou est comblé (CARD_COUNTER_GAP), puis 3 est réglé.
        _factory.SimulatedTime.Advance(TimeSpan.FromMinutes(1));
        var closed = await SettleAsync(cardId);
        Assert.Equal([EdgeSettlementOutcomes.GapClosed, EdgeSettlementOutcomes.Posted], closed.Outcomes);
        var gap = (await SettlementsAsync(cardId)).Single(s => s.Outcome == EdgeSettlementOutcomes.GapClosed);
        Assert.Equal((2L, (long?)2L), (gap.Counter, gap.GapFromCounter));
        Assert.Equal("counters=2-2", Assert.Single(await AnomaliesAsync(uid, EdgeAnomalyTypes.CardCounterGap)).Detail);
        await AssertNoMoneyAsync(cardId);

        // Relancer ne change rien.
        Assert.Empty((await SettleAsync(cardId)).Outcomes);

        // Le passage manquant arrive enfin (S8) : il est rattaché à sa place, sans nouvelle anomalie.
        await PostOkAsync(token, missing);
        var late = (await SettlementsAsync(cardId)).Single(s => s.Counter == 2 && s.Outcome != EdgeSettlementOutcomes.GapClosed);
        Assert.Equal(EdgeSettlementOutcomes.LateAfterGap, late.Outcome);
        Assert.Empty(await AnomaliesAsync(uid, EdgeAnomalyTypes.CardCounterRewind, EdgeAnomalyTypes.MirrorMismatch));
        await AssertNoMoneyAsync(cardId);

        // Le même lot rejoué : rien de plus.
        var count = (await SettlementsAsync(cardId)).Count;
        await PostOkAsync(token, missing);
        Assert.Equal(count, (await SettlementsAsync(cardId)).Count);
        await AssertNoMoneyAsync(cardId);
    }

    [Fact]
    public async Task Settle09_AMissingPassage_ArrivingWithinSevenDays_IsSettledNormally()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid);
        var card = bench.Issue(uid);
        var (first, missing, third) = (bench.Tap(card), bench.Tap(card), bench.Tap(card));
        await PostOkAsync(token, first, third);

        _factory.SimulatedTime.Advance(TimeSpan.FromDays(3));
        await PostOkAsync(token, missing);

        Assert.Equal([1L, 2L, 3L], (await SettlementsAsync(cardId)).Select(s => s.Counter));
        Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
        await AssertNoMoneyAsync(cardId);
    }

    [Fact]
    public async Task Settle14_DuringAConcurrentAdminUpdate_TheSettlementWaitsAndNeverTouchesTheBalanceOrTheLedger()
    {
        // Lot 7.3b : plus de crédit en ligne. Une mise à jour administrative tient le verrou de la carte pendant l'arrivée du lot.
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid);
        var entry = bench.Tap(bench.Issue(uid));

        Task<JsonElement> post;
        await using (var admin = new NpgsqlConnection(_factory.MigrationConnectionString))
        {
            await admin.OpenAsync();
            await using var tx = await admin.BeginTransactionAsync();
            await using (var update = new NpgsqlCommand(
                "SELECT 1 FROM \"Cards\" WHERE \"Id\" = @id FOR NO KEY UPDATE; "
                + "UPDATE \"Cards\" SET \"Label\" = 'Renommée pendant le lot' WHERE \"Id\" = @id;", admin, tx))
            {
                update.Parameters.AddWithValue("id", cardId);
                await update.ExecuteNonQueryAsync();
            }

            // Le lot arrive pendant la mise à jour : son passage est enregistré, son règlement attend le verrou de la carte.
            post = PostOkAsync(token, entry);
            await Task.Delay(TimeSpan.FromSeconds(1));
            await tx.CommitAsync();
        }
        await post;

        var settlement = Assert.Single(await SettlementsAsync(cardId));
        Assert.Equal((EdgeSettlementOutcomes.Posted, 0, 0), (settlement.Outcome, settlement.MirrorBeforeMillimes, settlement.MirrorAfterMillimes));
        Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
        await AssertNoMoneyAsync(cardId);
    }

    // ---------------------------------------------------------------- reprise par la tâche périodique (S1, S7)

    [Fact]
    public async Task Settle11_ASettlementBlockedByALock_DoesNotFailTheBatch_AndThePeriodicTaskCatchesUp()
    {
        await using var factory = new JanusApiFactory();
        factory.ExtraSettings["Database:LockTimeoutMs"] = "200";
        using var client = factory.CreateClient();
        var (code, token) = await EnrollAsync(client);
        var bench = new EdgeBench(code, factory.SimulatedTime.GetUtcNow() - TimeSpan.FromMinutes(30));
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(factory, uid);
        var entry = bench.Tap(bench.Issue(uid));

        await using (var locker = new NpgsqlConnection(factory.MigrationConnectionString))
        {
            await locker.OpenAsync();
            await using var tx = await locker.BeginTransactionAsync();
            await using (var lockCard = new NpgsqlCommand("SELECT 1 FROM \"Cards\" WHERE \"Id\" = @id FOR NO KEY UPDATE", locker, tx))
            {
                lockCard.Parameters.AddWithValue("id", cardId);
                await lockCard.ExecuteScalarAsync();
            }

            var body = await PostOkAsync(client, token, [entry]);
            Assert.Equal("RECORDED", body.GetProperty("results")[0].GetProperty("result").GetString());
            await tx.RollbackAsync();
        }
        Assert.Empty(await SettlementsAsync(factory, cardId));

        await factory.Services.GetRequiredService<EdgeSettlementService>().SweepAsync(CancellationToken.None);

        Assert.Equal(EdgeSettlementOutcomes.Posted, Assert.Single(await SettlementsAsync(factory, cardId)).Outcome);
        await AssertNoMoneyAsync(factory, cardId);
    }

    // ---------------------------------------------------------------- GET /api/edge-anomalies (S10)

    [Fact]
    public async Task Settle12_EdgeAnomalies_AreListedForTheAdministratorOnly_WithFiltersAndKeysetPagination()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        await CreateCardAsync(uid);
        var card = bench.Issue(uid);
        var (first, _, third) = (bench.Tap(card), bench.Tap(card), bench.Tap(card));
        await PostOkAsync(token, first, third);
        // 8 jours plus tard, un nouveau lot de la carte : son règlement comble le trou 2 (CARD_COUNTER_GAP).
        _factory.SimulatedTime.Advance(TimeSpan.FromDays(8));
        await PostOkAsync(token, bench.Tap(card));

        using (var anonymous = await SendAsync(_client, HttpMethod.Get, "/api/edge-anomalies", null))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using (var terminal = await SendAsync(_client, HttpMethod.Get, "/api/edge-anomalies", token))
            Assert.Equal(HttpStatusCode.Forbidden, terminal.StatusCode);

        using var all = await SendAsync(_client, HttpMethod.Get, $"/api/edge-anomalies?cardUid={uid.ToLowerInvariant()}", JanusApiFactory.AdminToken);
        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        var items = (await JsonAsync(all)).GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.Equal(uid, i.GetProperty("cardUid").GetString()));
        var ids = items.Select(i => i.GetProperty("id").GetInt64()).ToList();
        Assert.Equal(ids.OrderDescending(), ids);

        using var gaps = await SendAsync(_client, HttpMethod.Get, $"/api/edge-anomalies?type=CARD_COUNTER_GAP&cardUid={uid}&terminal={code}", JanusApiFactory.AdminToken);
        var gap = Assert.Single((await JsonAsync(gaps)).GetProperty("items").EnumerateArray());
        Assert.Equal("counters=2-2", gap.GetProperty("detail").GetString());

        // Pagination : une page d'un élément, puis la suivante avec afterId = nextAfterId.
        using var page1 = await SendAsync(_client, HttpMethod.Get, $"/api/edge-anomalies?cardUid={uid}&limit=1", JanusApiFactory.AdminToken);
        var first1 = await JsonAsync(page1);
        var next = first1.GetProperty("nextAfterId").GetInt64();
        Assert.Equal(ids[0], next);
        using var page2 = await SendAsync(_client, HttpMethod.Get, $"/api/edge-anomalies?cardUid={uid}&limit=1&afterId={next}", JanusApiFactory.AdminToken);
        Assert.Equal(ids[1], (await JsonAsync(page2)).GetProperty("items")[0].GetProperty("id").GetInt64());
        using var future = await SendAsync(_client, HttpMethod.Get,
            $"/api/edge-anomalies?cardUid={uid}&from={Uri.EscapeDataString(_factory.SimulatedTime.GetUtcNow().AddDays(1).ToString("O"))}", JanusApiFactory.AdminToken);
        Assert.Empty((await JsonAsync(future)).GetProperty("items").EnumerateArray());

        foreach (var (query, error) in new[]
        {
            ("type=NOT_A_TYPE", "invalid_type"), ("limit=0", "invalid_limit"), ("limit=201", "invalid_limit"), ("limit=abc", "invalid_limit"),
            ("afterId=abc", "invalid_after_id"), ("afterId=0", "invalid_after_id"), ("from=yesterday", "invalid_period"),
            ("from=2026-12-09T00:00:00Z&to=2026-12-08T00:00:00Z", "invalid_period"), ("cardUid=" + new string('A', 65), "invalid_card_uid"),
        })
        {
            using var bad = await SendAsync(_client, HttpMethod.Get, "/api/edge-anomalies?" + query, JanusApiFactory.AdminToken);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Equal(error, (await JsonAsync(bad)).GetProperty("error").GetString());
        }
    }

    // ---------------------------------------------------------------- base

    [Fact]
    public async Task Settle13_EdgeSettlements_AreAppendOnly_ForTheRuntimeRole_AndProtectedByATrigger()
    {
        var (code, tokenOwn) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid);
        await PostOkAsync(tokenOwn, bench.Tap(bench.Issue(uid)));
        Assert.Single(await SettlementsAsync(cardId));

        const string updateSql = "UPDATE \"EdgeSettlements\" SET \"DebitMillimes\" = 0 WHERE \"CardId\" = {0}";
        const string deleteSql = "DELETE FROM \"EdgeSettlements\" WHERE \"CardId\" = {0}";
        using var runtime = _factory.CreateDbContext();
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => runtime.Database.ExecuteSqlRawAsync(updateSql, cardId))).SqlState);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => runtime.Database.ExecuteSqlRawAsync(deleteSql, cardId))).SqlState);

        await using var owner = _factory.CreateMigrationDbContext();
        await using var tx = await owner.Database.BeginTransactionAsync();
        Assert.Equal("23000", (await Assert.ThrowsAsync<PostgresException>(() => owner.Database.ExecuteSqlRawAsync(updateSql, cardId))).SqlState);
        await tx.RollbackAsync();
    }

    // ---------------------------------------------------------------- T11 : compteur à 0 après émission (ADR-010 §10.1)

    [Fact]
    public async Task Settle15_ACardIssuedAtCounterZero_SeenByTwoTerminals_IsSettledWithoutAFalseGap_InWhateverOrderTheBatchesArrive()
    {
        var (codeA, tokenA) = await EnrollAsync();
        var (codeB, tokenB) = await EnrollAsync();
        var benchA = NewBench(codeA);
        var benchB = NewBench(codeB);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid);
        var today = EdgeBench.ServiceDayOf(benchA.Clock.GetUtcNow());
        var card = benchA.Issue(uid,
            [benchA.NetworkContract(0),
             new SubscriptionContract(1, "MONTH-L2", today.AddDays(-30), today.AddDays(60),
                 SubscriptionPerimeter.ForLines([new LineSections("L2", ["S1", "S2"])]), SubscriptionVariant.AllDays, EdgeBench.Sale)],
            new CardProfile("STUDENT", today.AddYears(1)));
        Assert.Equal(0L, card.TransactionCounter);

        var clock = new SharedClock(_factory.SimulatedTime.GetUtcNow() - TimeSpan.FromMinutes(30));
        var a1 = clock.Tap(benchA, card);
        var a2 = clock.Tap(benchA, card, line: "L2");
        var b3 = clock.Tap(benchB, card);
        Assert.Equal([1L, 2L, 3L], new[] { a1, a2, b3 }.Select(e => e.Proof!.TransactionCounter));
        Assert.All(new[] { a1, a2, b3 }, e => Assert.Equal(EdgeJournalStatus.Confirmed, e.Status));

        // Le lot de B (compteur 3) arrive le premier : il attend 1 et 2, sans anomalie.
        await PostOkAsync(_client, tokenB, [b3]);
        Assert.Empty(await SettlementsAsync(cardId));
        Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));

        // Le lot de A (compteurs 1 et 2) arrive : les trois passages sont réglés dans l'ordre.
        await PostOkAsync(_client, tokenA, [a1, a2]);
        var settlements = await SettlementsAsync(cardId);
        Assert.Equal([1L, 2L, 3L], settlements.Select(s => s.Counter));
        Assert.All(settlements, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        Assert.Equal([a1.EventId, a2.EventId, b3.EventId], await PassageEventIdsAsync(settlements));

        // Huit jours plus tard, la tâche périodique ne voit aucun trou : la suite partait bien de 0.
        _factory.SimulatedTime.Advance(TimeSpan.FromDays(8));
        await _factory.Services.GetRequiredService<EdgeSettlementService>().SweepAsync(CancellationToken.None);
        Assert.Equal(3, (await SettlementsAsync(cardId)).Count);
        Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
        await AssertNoMoneyAsync(cardId);
    }
}
