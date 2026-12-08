using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Features.EdgeSync;
using Janus.Domain.EdgeSync;
using Janus.Domain.Offline;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 6A.2 : règlement des passages remontés sur le compte miroir (ADR-009 §3.1, D5, S1 à S10).
/// Chaque test enrôle ses bornes et émet ses cartes : les suites de compteurs restent indépendantes.
/// </summary>
public class EdgeSettlementTests : IAsyncLifetime
{
    private const string Url = "/api/terminals/me/validation-batches";
    private const int Fare = EdgeBench.Fare;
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

    /// <summary>Carte connue de la plateforme, avec son écriture d'ouverture : le journal et le solde partent égaux.</summary>
    private static async Task<int> CreateCardAsync(JanusApiFactory factory, string uid, int balance)
    {
        using var db = factory.CreateDbContext();
        var card = new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = uid, Status = CardStatus.Active, Label = "Carte " + uid, BalanceMillimes = balance };
        db.Cards.Add(card);
        await db.SaveChangesAsync();
        if (balance > 0)
        {
            db.WalletLedgerEntries.Add(new WalletLedgerEntry
            {
                OrganizationId = card.OrganizationId, CardId = card.Id, CardUid = uid, EntryType = LedgerEntryTypes.OpeningBalance,
                AmountMillimes = balance, BalanceAfterMillimes = balance, IdempotencyKey = LedgerIdempotencyKeys.AdminSet(Guid.NewGuid()),
                Actor = "TEST", CreatedAt = factory.SimulatedTime.GetUtcNow(),
            });
            await db.SaveChangesAsync();
        }
        return card.Id;
    }

    private Task<int> CreateCardAsync(string uid, int balance) => CreateCardAsync(_factory, uid, balance);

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

    private async Task<List<WalletLedgerEntry>> LedgerAsync(int cardId)
    {
        using var db = _factory.CreateDbContext();
        return await db.WalletLedgerEntries.AsNoTracking()
            .Where(l => l.CardId == cardId && l.EntryType != LedgerEntryTypes.OpeningBalance)
            .OrderBy(l => l.Id).ToListAsync();
    }

    private async Task<List<EdgeAnomaly>> AnomaliesAsync(string uid, params string[] types)
    {
        using var db = _factory.CreateDbContext();
        return await db.EdgeAnomalies.AsNoTracking().Where(a => a.CardUid == uid && types.Contains(a.Type)).OrderBy(a => a.Id).ToListAsync();
    }

    private static readonly string[] SettlementAnomalies =
        [EdgeAnomalyTypes.MirrorMismatch, EdgeAnomalyTypes.CardCounterGap, EdgeAnomalyTypes.CardCounterRewind];

    /// <summary>Miroir attendu, invariant du journal (somme = solde) et dernier solde après = solde.</summary>
    private static async Task AssertMirrorAsync(JanusApiFactory factory, int cardId, int expected)
    {
        using var db = factory.CreateDbContext();
        var balance = await db.Cards.Where(c => c.Id == cardId).Select(c => c.BalanceMillimes).SingleAsync();
        var sum = await db.WalletLedgerEntries.Where(l => l.CardId == cardId).SumAsync(l => (long?)l.AmountMillimes) ?? 0;
        var last = await db.WalletLedgerEntries.Where(l => l.CardId == cardId).OrderByDescending(l => l.Id).Select(l => (int?)l.BalanceAfterMillimes).FirstOrDefaultAsync() ?? 0;
        Assert.Equal(expected, balance);
        Assert.Equal(balance, sum);
        Assert.Equal(balance, last);
    }

    private Task AssertMirrorAsync(int cardId, int expected) => AssertMirrorAsync(_factory, cardId, expected);

    private Task<EdgeCardSettlement> SettleAsync(int cardId) =>
        _factory.Services.GetRequiredService<EdgeSettlementService>().SettleCardAsync(cardId);

    /// <summary>Deux bornes qui voient la même carte l'une après l'autre : une horloge commune, hors anti-retour.</summary>
    private sealed class SharedClock(DateTimeOffset start)
    {
        private DateTimeOffset _now = start;

        public EdgeJournalEntry Tap(EdgeBench bench, VirtualDesfireCard card, params PendingRechargeAction[] actions)
        {
            bench.Clock.SetUtcNow(_now);
            var entry = bench.Tap(card, actions);
            _now = bench.Clock.GetUtcNow();
            return entry;
        }
    }

    // ---------------------------------------------------------------- règlement après chaque lot (S1, S2)

    [Fact]
    public async Task Settle01_ConfirmedPassages_AreSettledAfterTheBatch_InCounterOrder_WithTheFareKeys()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid, 10_000);
        var card = bench.Issue(uid, 10_000);
        var entries = new[] { bench.Tap(card), bench.Tap(card) };

        // Arrivée dans le désordre : le règlement suit le compteur de la carte, pas l'ordre du lot.
        var body = await PostOkAsync(token, entries[1], entries[0]);

        // La réponse à la borne ne change pas : elle décrit la réception, sans solde.
        Assert.DoesNotContain("Millimes", body.GetRawText(), StringComparison.Ordinal);
        var settlements = await SettlementsAsync(cardId);
        Assert.Equal([1L, 2L], settlements.Select(s => s.Counter));
        Assert.All(settlements, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        var ledger = await LedgerAsync(cardId);
        Assert.Equal([LedgerIdempotencyKeys.FareDebit(code, entries[0].EventId), LedgerIdempotencyKeys.FareDebit(code, entries[1].EventId)],
            ledger.Select(l => l.IdempotencyKey));
        Assert.All(ledger, l => Assert.Equal((LedgerEntryTypes.FareDebit, -Fare, code), (l.EntryType, l.AmountMillimes, l.Actor)));
        using (var db = _factory.CreateDbContext())
            Assert.Equal(2, await db.FareTransactions.CountAsync(f => f.CardId == cardId && f.TerminalId == code));
        Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
        await AssertMirrorAsync(cardId, 10_000 - 2 * Fare);
    }

    [Fact]
    public async Task Settle02_ARefusalWithoutCardWrite_AnInvalidSeal_AndAnUnknownCard_AreNotSettled()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var emptyUid = EdgeBench.NewUid();
        var emptyId = await CreateCardAsync(emptyUid, 0);
        var refused = bench.Tap(bench.Issue(emptyUid, 0));
        var sealedUid = EdgeBench.NewUid();
        var sealedId = await CreateCardAsync(sealedUid, 10_000);
        var genuine = bench.Tap(bench.Issue(sealedUid, 10_000));
        var unknown = bench.Tap(bench.Issue(EdgeBench.NewUid(), 10_000));
        Assert.Equal(EdgeJournalStatus.Final, refused.Status);

        var tampered = EdgeBench.ToEvent(genuine);
        tampered["walletAfterMillimes"] = 9_999;
        using (var resp = await SendAsync(_client, HttpMethod.Post, Url, token,
            EdgeBench.Batch([EdgeBench.ToEvent(refused), tampered, EdgeBench.ToEvent(unknown)])))
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        Assert.Empty(await SettlementsAsync(emptyId));
        Assert.Empty(await SettlementsAsync(sealedId));
        await AssertMirrorAsync(sealedId, 10_000);
        using var db = _factory.CreateDbContext();
        Assert.False(await db.EdgeSettlements.AnyAsync(s => s.CardUid == unknown.CardUid));
    }

    // ---------------------------------------------------------------- K12 (précision du propriétaire sur D5)

    [Fact]
    public async Task Settle03_K12_ARefusedCardWithAnAppliedAction_IsSettledInTheCounterChain_WithItsCreditAndNoDebit()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid, 0);
        var card = bench.Issue(uid, 0);

        // 1 : action de 1 000 appliquée, tarif 1 500 insuffisant -> refus (K12). 2 : action de 2 000, passage débité. 3 : passage.
        var k12 = bench.Tap(card, new PendingRechargeAction(uid, 1, 1_000));
        var withAction = bench.Tap(card, new PendingRechargeAction(uid, 2, 2_000));
        var plain = bench.Tap(card);
        Assert.Equal((EdgeJournalEventType.ActionApplied, ValidationDecision.Rejected, 0), (k12.EventType, k12.Decision, k12.DebitMillimes));
        Assert.Equal([1L, 2L, 3L], new[] { k12, withAction, plain }.Select(e => e.Proof!.TransactionCounter));

        await PostOkAsync(token, k12, withAction, plain);

        var settlements = await SettlementsAsync(cardId);
        Assert.Equal([1L, 2L, 3L], settlements.Select(s => s.Counter));
        Assert.All(settlements, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        Assert.Equal((0, 1_000), (settlements[0].DebitMillimes, settlements[0].CreditMillimes));
        var ledger = await LedgerAsync(cardId);
        Assert.Equal(
            [(LedgerEntryTypes.ActionCredit, 1_000, $"edge-credit:{cardId}:1"),
             (LedgerEntryTypes.ActionCredit, 2_000, $"edge-credit:{cardId}:2"),
             (LedgerEntryTypes.FareDebit, -Fare, LedgerIdempotencyKeys.FareDebit(code, withAction.EventId)),
             (LedgerEntryTypes.FareDebit, -Fare, LedgerIdempotencyKeys.FareDebit(code, plain.EventId))],
            ledger.Select(l => (l.EntryType, l.AmountMillimes, l.IdempotencyKey)));
        using (var db = _factory.CreateDbContext())
            Assert.False(await db.FareTransactions.AnyAsync(f => f.EventId == k12.EventId));
        Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
        await AssertMirrorAsync(cardId, card.WalletMillimes);
        Assert.Equal(0, card.WalletMillimes);
    }

    [Fact]
    public async Task Settle04_K12_ArrivingInALaterBatch_UnblocksTheChain_WithoutAFalseGap()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid, 0);
        var card = bench.Issue(uid, 0);
        var k12 = bench.Tap(card, new PendingRechargeAction(uid, 1, 1_000));
        var next = bench.Tap(card, new PendingRechargeAction(uid, 2, 500));
        Assert.Equal(EdgeJournalEventType.ActionApplied, k12.EventType);

        await PostOkAsync(token, next);
        Assert.Empty(await SettlementsAsync(cardId));
        await AssertMirrorAsync(cardId, 0);

        await PostOkAsync(token, k12);

        Assert.Equal([1L, 2L], (await SettlementsAsync(cardId)).Select(s => s.Counter));
        Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
        await AssertMirrorAsync(cardId, card.WalletMillimes);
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
            var cardId = await CreateCardAsync(uid, 10_000);
            var card = benchA.Issue(uid, 10_000);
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
            var ledger = await LedgerAsync(cardId);
            Assert.Equal([8_500, 7_000, 5_500, 4_000], ledger.Select(l => l.BalanceAfterMillimes));
            Assert.Equal([codeA, codeB, codeA, codeB], ledger.Select(l => l.Actor));
            Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
            await AssertMirrorAsync(cardId, 4_000);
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
            var cardId = await CreateCardAsync(uid, 10_000);
            var card = benchA.Issue(uid, 10_000);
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
            Assert.Single(await LedgerAsync(cardId));
            await AssertMirrorAsync(cardId, 10_000 - Fare);
        }
    }

    [Fact]
    public async Task Settle07_TheSameBatchSentTwiceAtOnce_IsSettledOnce()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid, 10_000);
        var card = bench.Issue(uid, 10_000);
        var entries = new[] { bench.Tap(card), bench.Tap(card) };
        var batch = EdgeBench.Batch(entries.Select(EdgeBench.ToEvent));
        using var second = _factory.CreateClient();

        var answers = await Task.WhenAll(SendAsync(_client, HttpMethod.Post, Url, token, batch), SendAsync(second, HttpMethod.Post, Url, token, batch));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Equal(2, (await SettlementsAsync(cardId)).Count);
        Assert.Equal(2, (await LedgerAsync(cardId)).Count);
        await AssertMirrorAsync(cardId, 10_000 - 2 * Fare);
    }

    // ---------------------------------------------------------------- trou de compteur, puis passage en retard

    [Fact]
    public async Task Settle08_AGap_IsClosedAfterSevenDays_ThenTheMissingPassageArrivesLate_WithoutMovingTheMirror()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid, 10_000);
        var card = bench.Issue(uid, 10_000);
        var (first, missing, third) = (bench.Tap(card), bench.Tap(card), bench.Tap(card));

        // 1 et 3 arrivent, 2 manque : 3 attend, le miroir ne bouge que de 1.
        await PostOkAsync(token, first, third);
        Assert.Equal([1L], (await SettlementsAsync(cardId)).Select(s => s.Counter));
        await AssertMirrorAsync(cardId, 8_500);

        // 7 jours moins une minute : rien.
        _factory.SimulatedTime.Advance(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        Assert.Equal(2L, (await SettleAsync(cardId)).WaitingForCounter);
        Assert.Single(await SettlementsAsync(cardId));

        // 7 jours : le trou est comblé (CARD_COUNTER_GAP), puis 3 est réglé.
        _factory.SimulatedTime.Advance(TimeSpan.FromMinutes(1));
        var closed = await SettleAsync(cardId);
        Assert.Equal([EdgeSettlementOutcomes.GapClosed, EdgeSettlementOutcomes.Posted], closed.Outcomes);
        var gap = (await SettlementsAsync(cardId)).Single(s => s.Outcome == EdgeSettlementOutcomes.GapClosed);
        Assert.Equal((2L, (long?)2L, -Fare, EdgeAdjustmentReasons.CounterGap), (gap.Counter, gap.GapFromCounter, gap.AdjustmentMillimes, gap.AdjustmentReason));
        var gapEntry = (await LedgerAsync(cardId)).Single(l => l.IdempotencyKey == $"edge-gap:{cardId}:2-2");
        Assert.Equal((LedgerEntryTypes.ReconciliationAdjustment, -Fare, EdgeAdjustmentReasons.CounterGap), (gapEntry.EntryType, gapEntry.AmountMillimes, gapEntry.Reason));
        Assert.Equal("counters=2-2, mirror=8500, cardBefore=7000, adjustment=-1500", Assert.Single(await AnomaliesAsync(uid, EdgeAnomalyTypes.CardCounterGap)).Detail);
        await AssertMirrorAsync(cardId, 5_500);

        // Relancer ne change rien.
        Assert.Empty((await SettleAsync(cardId)).Outcomes);

        // Le passage manquant arrive enfin (S8) : son débit est rattaché au vrai passage, avec l'ajustement inverse.
        await PostOkAsync(token, missing);
        var late = (await SettlementsAsync(cardId)).Single(s => s.Counter == 2 && s.Outcome != EdgeSettlementOutcomes.GapClosed);
        Assert.Equal((EdgeSettlementOutcomes.LateAfterGap, Fare, Fare, EdgeAdjustmentReasons.LateAfterGap),
            (late.Outcome, late.DebitMillimes, late.AdjustmentMillimes, late.AdjustmentReason));
        var ledger = await LedgerAsync(cardId);
        Assert.Equal((LedgerEntryTypes.ReconciliationAdjustment, Fare), ledger.Where(l => l.IdempotencyKey == $"edge-late:{cardId}:2").Select(l => (l.EntryType, l.AmountMillimes)).Single());
        Assert.Contains(ledger, l => l.IdempotencyKey == LedgerIdempotencyKeys.FareDebit(code, missing.EventId) && l.AmountMillimes == -Fare);
        Assert.Empty(await AnomaliesAsync(uid, EdgeAnomalyTypes.CardCounterRewind, EdgeAnomalyTypes.MirrorMismatch));
        await AssertMirrorAsync(cardId, 5_500);

        // Le même lot rejoué : rien de plus.
        var entries = ledger.Count;
        await PostOkAsync(token, missing);
        Assert.Equal(entries, (await LedgerAsync(cardId)).Count);
        await AssertMirrorAsync(cardId, 5_500);
    }

    [Fact]
    public async Task Settle09_AMissingPassage_ArrivingWithinSevenDays_IsSettledNormally()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid, 10_000);
        var card = bench.Issue(uid, 10_000);
        var (first, missing, third) = (bench.Tap(card), bench.Tap(card), bench.Tap(card));
        await PostOkAsync(token, first, third);

        _factory.SimulatedTime.Advance(TimeSpan.FromDays(3));
        await PostOkAsync(token, missing);

        Assert.Equal([1L, 2L, 3L], (await SettlementsAsync(cardId)).Select(s => s.Counter));
        Assert.Empty(await AnomaliesAsync(uid, SettlementAnomalies));
        await AssertMirrorAsync(cardId, 10_000 - 3 * Fare);
    }

    [Fact]
    public async Task Settle14_AnOnlineCreditInProgress_IsNeverLostByAConcurrentSettlement()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid, 10_000);
        var entry = bench.Tap(bench.Issue(uid, 10_000));

        // Un crédit en ligne de 5 000 est en cours : carte verrouillée, solde et journal écrits, pas encore engagés.
        Task<JsonElement> post;
        await using (var online = new NpgsqlConnection(_factory.MigrationConnectionString))
        {
            await online.OpenAsync();
            await using var tx = await online.BeginTransactionAsync();
            await using (var credit = new NpgsqlCommand(
                "SELECT 1 FROM \"Cards\" WHERE \"Id\" = @id FOR NO KEY UPDATE; "
                + "UPDATE \"Cards\" SET \"BalanceMillimes\" = 15000 WHERE \"Id\" = @id; "
                + "INSERT INTO \"WalletLedgerEntries\" (\"OrganizationId\", \"CardId\", \"CardUid\", \"EntryType\", \"AmountMillimes\", \"BalanceAfterMillimes\", \"IdempotencyKey\", \"Actor\", \"CreatedAt\") "
                + "VALUES (@org, @id, @uid, 'ADMIN_CREDIT', 5000, 15000, @key, 'ADMIN', now())", online, tx))
            {
                credit.Parameters.AddWithValue("id", cardId);
                credit.Parameters.AddWithValue("org", OrganizationDefaults.DemoOrganizationId);
                credit.Parameters.AddWithValue("uid", uid);
                credit.Parameters.AddWithValue("key", LedgerIdempotencyKeys.AdminCredit(Guid.NewGuid()));
                await credit.ExecuteNonQueryAsync();
            }

            // Le lot arrive pendant le crédit : son passage est enregistré, son règlement attend le verrou de la carte.
            post = PostOkAsync(token, entry);
            await Task.Delay(TimeSpan.FromSeconds(1));
            await tx.CommitAsync();
        }
        await post;

        // Le règlement a lu le miroir après le crédit : il l'aligne sur la carte, avec le motif, sans perdre d'écriture.
        var adjustment = (await LedgerAsync(cardId)).Single(l => l.EntryType == LedgerEntryTypes.ReconciliationAdjustment);
        Assert.Equal((-5_000, EdgeAdjustmentReasons.OnlineCreditNotOnCard), (adjustment.AmountMillimes, adjustment.Reason));
        await AssertMirrorAsync(cardId, 10_000 - Fare);
    }

    // ---------------------------------------------------------------- écart avec le miroir (§5 du plan)

    [Fact]
    public async Task Settle10_AnOnlineCreditNeverWrittenOnTheCard_IsRemovedFromTheMirror_WithAnExplicitReason()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var cardId = await CreateCardAsync(uid, 10_000);
        var card = bench.Issue(uid, 10_000);
        using (var credit = await SendAsync(_client, HttpMethod.Post, $"/api/cards/{uid}/credits", JanusApiFactory.AdminToken,
            new { operationId = Guid.NewGuid(), amountMillimes = 5_000, reason = "Recharge guichet" }))
            Assert.True(credit.IsSuccessStatusCode, await credit.Content.ReadAsStringAsync());
        await AssertMirrorAsync(cardId, 15_000);

        await PostOkAsync(token, bench.Tap(card));

        var adjustment = (await LedgerAsync(cardId)).Single(l => l.EntryType == LedgerEntryTypes.ReconciliationAdjustment);
        Assert.Equal((-5_000, EdgeAdjustmentReasons.OnlineCreditNotOnCard, $"edge-adjust:{cardId}:1", EdgeSettlementService.Actor),
            (adjustment.AmountMillimes, adjustment.Reason, adjustment.IdempotencyKey, adjustment.Actor));
        var settlement = Assert.Single(await SettlementsAsync(cardId));
        Assert.Equal((EdgeAdjustmentReasons.OnlineCreditNotOnCard, 15_000, 8_500),
            (settlement.AdjustmentReason, settlement.MirrorBeforeMillimes, settlement.MirrorAfterMillimes));
        var mismatch = Assert.Single(await AnomaliesAsync(uid, EdgeAnomalyTypes.MirrorMismatch));
        Assert.StartsWith("reason=ONLINE_CREDIT_NOT_ON_CARD, counter=1, mirror=15000, cardBefore=10000", mismatch.Detail, StringComparison.Ordinal);
        await AssertMirrorAsync(cardId, 8_500);

        // Le passage suivant, sans mouvement en ligne entre-temps, est réglé sans anomalie.
        await PostOkAsync(token, bench.Tap(card));
        Assert.Single(await AnomaliesAsync(uid, EdgeAnomalyTypes.MirrorMismatch));
        await AssertMirrorAsync(cardId, 7_000);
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
        var cardId = await CreateCardAsync(factory, uid, 10_000);
        var entry = bench.Tap(bench.Issue(uid, 10_000));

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
        await AssertMirrorAsync(factory, cardId, 10_000);

        await factory.Services.GetRequiredService<EdgeSettlementService>().SweepAsync(CancellationToken.None);

        Assert.Equal(EdgeSettlementOutcomes.Posted, Assert.Single(await SettlementsAsync(factory, cardId)).Outcome);
        await AssertMirrorAsync(factory, cardId, 10_000 - Fare);
    }

    // ---------------------------------------------------------------- GET /api/edge-anomalies (S10)

    [Fact]
    public async Task Settle12_EdgeAnomalies_AreListedForTheAdministratorOnly_WithFiltersAndKeysetPagination()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        await CreateCardAsync(uid, 10_000);
        var card = bench.Issue(uid, 10_000);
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
        Assert.Equal("counters=2-2, mirror=8500, cardBefore=7000, adjustment=-1500", gap.GetProperty("detail").GetString());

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
        var cardId = await CreateCardAsync(uid, 10_000);
        await PostOkAsync(tokenOwn, bench.Tap(bench.Issue(uid, 10_000)));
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
}
