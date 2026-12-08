using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Janus.Domain.EdgeSync;
using Janus.Domain.Offline;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 6A.1 : réception des lots de passages remontés par les bornes (ADR-009 §4.1, décisions D1 à D7).
/// Chaque test enrôle sa propre borne : les séquences des bornes restent indépendantes d'un test à l'autre.
/// </summary>
public class EdgeBatchReceptionTests : IAsyncLifetime
{
    private const string Url = "/api/terminals/me/validation-batches";
    private static readonly string[] RecordedOrDuplicate = ["RECORDED", "DUPLICATE"];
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

    private static HttpRequestMessage Authed(HttpMethod method, string url, string? token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string? token, object? body = null)
    {
        using var req = Authed(method, url, token, body);
        return await client.SendAsync(req);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage resp)
    {
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private async Task<(string Code, string Token)> EnrollAsync(HttpClient? client = null, string organizationCode = OrganizationDefaults.DemoOrganizationCode)
    {
        var code = "BORNE-" + Suffix();
        using var resp = await SendAsync(client ?? _client, HttpMethod.Post, $"/api/organizations/{organizationCode}/terminals", JanusApiFactory.AdminToken,
            new { code, label = "Borne " + code });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (code, (await JsonAsync(resp)).GetProperty("token").GetString()!);
    }

    private async Task CreateCardAsync(string uid, int balance, int organizationId = OrganizationDefaults.DemoOrganizationId)
    {
        using var db = _factory.CreateDbContext();
        db.Cards.Add(new TransitCard { OrganizationId = organizationId, Uid = uid, Status = CardStatus.Active, Label = "Carte " + uid, BalanceMillimes = balance });
        await db.SaveChangesAsync();
    }

    private EdgeBench NewBench(string terminalCode, TimeSpan? offset = null) =>
        new(terminalCode, _factory.SimulatedTime.GetUtcNow() + (offset ?? TimeSpan.FromMinutes(-30)));

    private Task<HttpResponseMessage> PostAsync(string token, object batch, HttpClient? client = null) =>
        SendAsync(client ?? _client, HttpMethod.Post, Url, token, batch);

    private async Task<JsonElement> PostOkAsync(string token, object batch, HttpClient? client = null)
    {
        using var resp = await PostAsync(token, batch, client);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.OK, $"{(int)resp.StatusCode}: {body}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    private static string[] ResultsOf(JsonElement body) =>
        [.. body.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("result").GetString()!)];

    private static string[] AnomaliesOf(JsonElement body, int index) =>
        [.. body.GetProperty("results")[index].GetProperty("anomalies").EnumerateArray().Select(a => a.GetString()!)];

    private static string? ReasonOf(JsonElement body, int index) =>
        body.GetProperty("results")[index].TryGetProperty("reason", out var r) ? r.GetString() : null;

    private async Task<List<EdgePassage>> PassagesAsync(string terminalCode)
    {
        using var db = _factory.CreateDbContext();
        return await db.EdgePassages.AsNoTracking().Where(p => p.TerminalId == terminalCode).OrderBy(p => p.Sequence).ToListAsync();
    }

    /// <summary>Une borne, une carte connue de la plateforme (solde 10 TND), deux débits puis un refus sur une carte vide.</summary>
    private async Task<(string Code, string Token, EdgeBench Bench, string Uid, List<EdgeJournalEntry> Entries)> ThreePassagesAsync()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        var emptyUid = EdgeBench.NewUid();
        await CreateCardAsync(uid, 10_000);
        await CreateCardAsync(emptyUid, 0);
        var card = bench.Issue(uid, 10_000);
        var empty = bench.Issue(emptyUid, 0);
        var entries = new List<EdgeJournalEntry> { bench.Tap(card), bench.Tap(card), bench.Tap(empty) };
        return (code, token, bench, uid, entries);
    }

    // ---------------------------------------------------------------- enregistrement

    [Fact]
    public async Task Edge01_GenuinePassages_AreRecordedWithAVerifiedSeal_ThenSettled()
    {
        var (code, token, _, uid, entries) = await ThreePassagesAsync();
        Assert.Equal([EdgeJournalStatus.Confirmed, EdgeJournalStatus.Confirmed, EdgeJournalStatus.Final], entries.Select(e => e.Status));

        var body = await PostOkAsync(token, EdgeBench.Batch(entries.Select(EdgeBench.ToEvent)));

        Assert.Equal(["RECORDED", "RECORDED", "RECORDED"], ResultsOf(body));
        Assert.False(body.GetProperty("replayed").GetBoolean());
        Assert.True(body.TryGetProperty("serverTime", out _));

        var passages = await PassagesAsync(code);
        Assert.Equal(["VALID", "VALID", "ABSENT"], passages.Select(p => p.MacStatus));
        Assert.Equal([1L, 2L], passages.Take(2).Select(p => p.CardTransactionCounter!.Value));
        Assert.All(passages, p => Assert.Equal(OrganizationDefaults.DemoOrganizationId, p.OrganizationId));

        using var db = _factory.CreateDbContext();
        var validations = await db.Validations.AsNoTracking().Where(v => v.TerminalId == code).OrderBy(v => v.Id).ToListAsync();
        Assert.Equal([ValidationDecision.Accepted, ValidationDecision.Accepted, ValidationDecision.Rejected], validations.Select(v => v.Decision));
        Assert.Equal(OfflineValidationReasons.InsufficientFunds, validations[2].Reason);
        // Lot 6A.2 : les deux écritures confirmées sont réglées sur le compte miroir après le lot (EdgeSettlementTests).
        Assert.Equal(10_000 - 2 * EdgeBench.Fare, await db.Cards.Where(c => c.Uid == uid).Select(c => c.BalanceMillimes).SingleAsync());
        Assert.Equal(2, await db.WalletLedgerEntries.CountAsync(l => l.CardUid == uid && l.EntryType == LedgerEntryTypes.FareDebit));
        Assert.Equal(2, await db.FareTransactions.CountAsync(f => f.TerminalId == code));
    }

    [Fact]
    public async Task Edge02_ReplayingTheSameBatch_ReturnsTheStoredResults_WithoutWritingAnything()
    {
        var (code, token, _, _, entries) = await ThreePassagesAsync();
        var batch = EdgeBench.Batch(entries.Select(EdgeBench.ToEvent));
        var first = await PostOkAsync(token, batch);

        var replay = await PostOkAsync(token, batch);

        Assert.True(replay.GetProperty("replayed").GetBoolean());
        Assert.Equal(ResultsOf(first), ResultsOf(replay));
        Assert.Equal(3, (await PassagesAsync(code)).Count);
    }

    [Fact]
    public async Task Edge03_TheSameBatchIdWithAnotherContent_IsAConflict()
    {
        var (_, token, _, _, entries) = await ThreePassagesAsync();
        var batchId = Guid.NewGuid();
        await PostOkAsync(token, EdgeBench.Batch(entries.Take(2).Select(EdgeBench.ToEvent), batchId));

        using var resp = await PostAsync(token, EdgeBench.Batch(entries.Select(EdgeBench.ToEvent), batchId));

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Equal("batch_conflict", (await JsonAsync(resp)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Edge04_TheSameEventInAnotherBatch_IsADuplicate_CarryingItsAnomalies()
    {
        var (code, token, _, _, entries) = await ThreePassagesAsync();
        var tampered = EdgeBench.ToEvent(entries[0]);
        tampered["walletAfterMillimes"] = 9_500;
        var first = await PostOkAsync(token, EdgeBench.Batch([tampered]));
        Assert.Equal(["ANOMALY"], ResultsOf(first));

        var again = await PostOkAsync(token, EdgeBench.Batch([tampered, EdgeBench.ToEvent(entries[1])]));

        Assert.Equal(["DUPLICATE", "RECORDED"], ResultsOf(again));
        Assert.Equal([EdgeAnomalyTypes.CardMacInvalid], AnomaliesOf(again, 0));
        Assert.Equal(2, (await PassagesAsync(code)).Count);
    }

    [Fact]
    public async Task Edge05_TheSameEventIdWithAnotherDecisionOrPayload_IsAConflict_AndWritesNothing()
    {
        var (code, token, _, _, entries) = await ThreePassagesAsync();
        await PostOkAsync(token, EdgeBench.Batch([EdgeBench.ToEvent(entries[0])]));
        var otherDecision = EdgeBench.ToEvent(entries[0]);
        otherDecision["debitMillimes"] = 1_000;
        var otherPayload = EdgeBench.ToEvent(entries[0]);
        otherPayload["occurredAt"] = entries[0].OccurredAt.AddSeconds(1);

        var body = await PostOkAsync(token, EdgeBench.Batch([otherDecision, otherPayload]));

        Assert.Equal(["CONFLICT", "CONFLICT"], ResultsOf(body));
        Assert.Equal("decision_mismatch", ReasonOf(body, 0));
        Assert.Equal("payload_mismatch", ReasonOf(body, 1));
        Assert.Single(await PassagesAsync(code));
    }

    [Fact]
    public async Task Edge06_AnEventIdAlreadyUsedOnline_IsAConflict()
    {
        var (_, token, _, uid, entries) = await ThreePassagesAsync();
        using (var online = await SendAsync(_client, HttpMethod.Post, "/api/validations", token,
            new { eventId = entries[0].EventId, cardUid = uid, occurredAt = entries[0].OccurredAt, eventType = "TRANSPORT_VALIDATION" }))
        {
            Assert.Equal(HttpStatusCode.OK, online.StatusCode);
        }

        var body = await PostOkAsync(token, EdgeBench.Batch([EdgeBench.ToEvent(entries[0])]));

        Assert.Equal(["CONFLICT"], ResultsOf(body));
        Assert.Equal("event_id_used_online", ReasonOf(body, 0));
    }

    // ---------------------------------------------------------------- sceau (D3)

    [Fact]
    public async Task Edge07_AWalletChangedAfterTheSeal_FailsTheCheck_AndIsRecordedAsAnAnomaly()
    {
        var (code, token, _, _, entries) = await ThreePassagesAsync();
        var tampered = EdgeBench.ToEvent(entries[0]);
        tampered["walletAfterMillimes"] = 9_500;

        var body = await PostOkAsync(token, EdgeBench.Batch([tampered]));

        Assert.Equal(["ANOMALY"], ResultsOf(body));
        Assert.Equal([EdgeAnomalyTypes.CardMacInvalid], AnomaliesOf(body, 0));
        var passage = Assert.Single(await PassagesAsync(code));
        Assert.Equal("INVALID", passage.MacStatus);
        using var db = _factory.CreateDbContext();
        var anomaly = await db.EdgeAnomalies.AsNoTracking().SingleAsync(a => a.EdgePassageId == passage.Id);
        Assert.Equal(EdgeAnomalyTypes.CardMacInvalid, anomaly.Type);
        Assert.Equal("keyVersion=1, counter=1", anomaly.Detail);
    }

    [Fact]
    public async Task Edge08_APassageUploadedByAnotherTerminal_FailsTheSeal()
    {
        var (_, _, _, _, entries) = await ThreePassagesAsync();
        var (otherCode, otherToken) = await EnrollAsync();

        var body = await PostOkAsync(otherToken, EdgeBench.Batch(entries.Take(1).Select(EdgeBench.ToEvent)));

        Assert.Equal([EdgeAnomalyTypes.CardMacInvalid], AnomaliesOf(body, 0));
        Assert.Equal("INVALID", Assert.Single(await PassagesAsync(otherCode)).MacStatus);
    }

    // ---------------------------------------------------------------- forme (D4)

    [Fact]
    public async Task Edge09_MalformedOrUnfinishedEvents_AreInvalid_AndTheOthersAreRecorded()
    {
        var (code, token, _, _, entries) = await ThreePassagesAsync();
        var inProgress = EdgeBench.ToEvent(entries[0]);
        inProgress["status"] = EdgeContractCodes.StatusInProgress;
        var unknownKind = EdgeBench.ToEvent(entries[1]);
        unknownKind["kind"] = "TELEPORT";
        var badUid = EdgeBench.ToEvent(entries[2]);
        badUid["cardUid"] = "NOT-A-UID";
        badUid["eventId"] = Guid.NewGuid();
        var acceptedWithoutWrite = EdgeBench.ToEvent(entries[0]);
        acceptedWithoutWrite["eventId"] = Guid.NewGuid();
        acceptedWithoutWrite["status"] = "FINAL";
        acceptedWithoutWrite["cardTransactionCounter"] = null;
        acceptedWithoutWrite["cardTransactionMac"] = null;
        acceptedWithoutWrite["keyVersion"] = null;

        var body = await PostOkAsync(token, EdgeBench.Batch([EdgeBench.ToEvent(entries[2]), inProgress, unknownKind, badUid, acceptedWithoutWrite]));

        Assert.Equal(["RECORDED", "INVALID", "INVALID", "INVALID", "INVALID"], ResultsOf(body));
        Assert.Equal(
            [null, "event_in_progress", "unknown_code", "invalid_card_uid", "inconsistent_event"],
            Enumerable.Range(0, 5).Select(i => ReasonOf(body, i)));
        Assert.Single(await PassagesAsync(code));
    }

    [Fact]
    public async Task Edge10_TheEnvelope_IsCheckedBeforeAnyEvent()
    {
        var (_, token) = await EnrollAsync();
        var now = _factory.SimulatedTime.GetUtcNow();

        using (var anonymous = await PostAsync(null!, EdgeBench.Batch([EdgeBench.SyntheticRefusal(1, now)])))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using (var admin = await PostAsync(JanusApiFactory.AdminToken, EdgeBench.Batch([EdgeBench.SyntheticRefusal(1, now)])))
            Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);

        using (var notJson = new HttpRequestMessage(HttpMethod.Post, Url) { Content = new StringContent("{not json", Encoding.UTF8, "application/json") })
        {
            notJson.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await _client.SendAsync(notJson);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            Assert.Equal("invalid_json", (await JsonAsync(resp)).GetProperty("error").GetString());
        }

        using (var noBatchId = await PostAsync(token, new { batchId = Guid.Empty, events = new[] { EdgeBench.SyntheticRefusal(1, now) } }))
            Assert.Equal("invalid_batch", (await JsonAsync(noBatchId)).GetProperty("error").GetString());
        using (var empty = await PostAsync(token, EdgeBench.Batch([])))
            Assert.Equal("empty_batch", (await JsonAsync(empty)).GetProperty("error").GetString());

        using (var tooMany = await PostAsync(token, EdgeBench.Batch(Enumerable.Range(1, 501).Select(i => EdgeBench.SyntheticRefusal(i, now)))))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooMany.StatusCode);
            Assert.Equal("batch_too_large", (await JsonAsync(tooMany)).GetProperty("error").GetString());
        }

        var heavy = EdgeBench.SyntheticRefusal(1, now);
        heavy["padding"] = new string('x', 300 * 1024);
        using (var tooBig = await PostAsync(token, EdgeBench.Batch([heavy])))
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
    }

    // ---------------------------------------------------------------- contrôles a posteriori (D6)

    [Fact]
    public async Task Edge11_AnUnknownCard_OrACardOfAnotherOrganization_IsAnUnknownCardAccepted()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var unknownUid = EdgeBench.NewUid();
        var foreignUid = EdgeBench.NewUid();
        var orgCode = "ORG-" + Suffix();
        using (var org = await SendAsync(_client, HttpMethod.Post, "/api/organizations", JanusApiFactory.AdminToken, new { code = orgCode, name = "Autre réseau" }))
            Assert.Equal(HttpStatusCode.Created, org.StatusCode);
        int foreignOrganizationId;
        using (var db = _factory.CreateDbContext())
            foreignOrganizationId = await db.Organizations.Where(o => o.Code == orgCode).Select(o => o.Id).SingleAsync();
        await CreateCardAsync(foreignUid, 10_000, foreignOrganizationId);

        var body = await PostOkAsync(token, EdgeBench.Batch([
            EdgeBench.ToEvent(bench.Tap(bench.Issue(unknownUid, 5_000))),
            EdgeBench.ToEvent(bench.Tap(bench.Issue(foreignUid, 5_000))),
        ]));

        Assert.Equal([EdgeAnomalyTypes.UnknownCardAccepted], AnomaliesOf(body, 0));
        Assert.Equal([EdgeAnomalyTypes.UnknownCardAccepted], AnomaliesOf(body, 1));
        Assert.All(await PassagesAsync(code), p => Assert.Null(p.CardId));
    }

    [Fact]
    public async Task Edge12_ClockSkew_IsMarkedWithACorrectedTime_AndOldPassagesAreStale()
    {
        var (code, token) = await EnrollAsync();
        var uid = EdgeBench.NewUid();
        await CreateCardAsync(uid, 50_000);
        var ahead = NewBench(code, TimeSpan.FromMinutes(10));
        var old = NewBench(code, TimeSpan.FromDays(-8));
        var card = ahead.Issue(uid, 50_000);
        var future = ahead.Tap(card);
        var stale = old.Tap(card);
        var receivedAt = _factory.SimulatedTime.GetUtcNow();

        var body = await PostOkAsync(token, EdgeBench.Batch([EdgeBench.ToEvent(future), WithSequence(EdgeBench.ToEvent(stale), 2)]));

        Assert.Equal([EdgeAnomalyTypes.ClockSkew], AnomaliesOf(body, 0));
        Assert.Equal([EdgeAnomalyTypes.StaleEvent], AnomaliesOf(body, 1));
        var skewed = (await PassagesAsync(code))[0];
        // PostgreSQL conserve la microseconde.
        Assert.Equal(receivedAt, skewed.CorrectedOccurredAt!.Value, TimeSpan.FromMilliseconds(1));

        // Décalage déclaré par le lot au-delà de 2 min : chaque passage est marqué et son heure corrigée.
        var (code2, token2) = await EnrollAsync();
        var bench = NewBench(code2);
        var declared = await PostOkAsync(token2, EdgeBench.Batch([EdgeBench.ToEvent(bench.Tap(bench.Issue(uid, 50_000)))], clockOffsetMs: 600_000));
        Assert.Equal([EdgeAnomalyTypes.ClockSkew], AnomaliesOf(declared, 0));
        var corrected = Assert.Single(await PassagesAsync(code2));
        Assert.Equal(corrected.OccurredAt.AddMinutes(-10), corrected.CorrectedOccurredAt);
    }

    private static Dictionary<string, object?> WithSequence(Dictionary<string, object?> e, long sequence)
    {
        e["sequence"] = sequence;
        return e;
    }

    [Fact]
    public async Task Edge13_ATerminalSequenceGap_IsFlagged_AndTheLatePassageIsRecordedNormally()
    {
        var (code, token, _, _, entries) = await ThreePassagesAsync();

        var first = await PostOkAsync(token, EdgeBench.Batch([EdgeBench.ToEvent(entries[0]), EdgeBench.ToEvent(entries[2])]));
        var late = await PostOkAsync(token, EdgeBench.Batch([EdgeBench.ToEvent(entries[1])]));

        Assert.Equal(["RECORDED", "ANOMALY"], ResultsOf(first));
        Assert.Equal([EdgeAnomalyTypes.TerminalSequenceGap], AnomaliesOf(first, 1));
        Assert.Equal(["RECORDED"], ResultsOf(late));
        using var db = _factory.CreateDbContext();
        var gap = await db.EdgeAnomalies.AsNoTracking().SingleAsync(a => a.TerminalId == code);
        Assert.Equal("previousSequence=1, sequence=3", gap.Detail);
    }

    [Fact]
    public async Task Edge14_ACounterRewindSeenByTheTerminal_BecomesAPlatformAnomaly()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        await CreateCardAsync(uid, 10_000);
        var card = bench.Issue(uid, 10_000);
        var restored = VirtualCardIssuer.CaptureState(card);
        var genuine = bench.Tap(card);
        var replayed = bench.Tap(restored);
        Assert.Equal(OfflineValidationReasons.CardCounterRewind, replayed.Reason);

        var body = await PostOkAsync(token, EdgeBench.Batch([EdgeBench.ToEvent(genuine), EdgeBench.ToEvent(replayed)]));

        Assert.Equal(["RECORDED", "ANOMALY"], ResultsOf(body));
        Assert.Equal([EdgeAnomalyTypes.CardCounterRewind], AnomaliesOf(body, 1));
        using var db = _factory.CreateDbContext();
        Assert.Equal("detectedBy=terminal, counterRead=0, lastKnown=1",
            await db.EdgeAnomalies.Where(a => a.TerminalId == code).Select(a => a.Detail).SingleAsync());
    }

    // ---------------------------------------------------------------- écritures carte particulières

    [Fact]
    public async Task Edge15_ARefusedCardWithAnAppliedAction_IsRecordedWithAValidSeal()
    {
        // Cas K12 : la carte est refusée, mais l'action de recharge a été écrite et le compteur a avancé.
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        await CreateCardAsync(uid, 0);
        var entry = bench.Tap(bench.Issue(uid, 0), new PendingRechargeAction(uid, 1, 500));
        Assert.Equal(EdgeJournalEventType.ActionApplied, entry.EventType);

        var body = await PostOkAsync(token, EdgeBench.Batch([EdgeBench.ToEvent(entry)]));

        Assert.Equal(["RECORDED"], ResultsOf(body));
        var passage = Assert.Single(await PassagesAsync(code));
        Assert.Equal(("ACTION_APPLIED", "CONFIRMED", "VALID", 1L), (passage.Kind, passage.Status, passage.MacStatus, passage.CardTransactionCounter!.Value));
        Assert.Equal([1L], passage.AppliedActionNumbers);
        Assert.Equal((0, 500), (passage.WalletBeforeMillimes!.Value, passage.WalletAfterMillimes!.Value));
    }

    [Fact]
    public async Task Edge16_AnAbortedCardWrite_IsRecordedAsARefusal_KeepingTheIntendedDecision()
    {
        var (code, token) = await EnrollAsync();
        var bench = NewBench(code);
        var uid = EdgeBench.NewUid();
        await CreateCardAsync(uid, 10_000);
        var card = bench.Issue(uid, 10_000);
        card.TearOnNextCommit = true;
        var entry = bench.Tap(card);
        Assert.Equal(EdgeJournalStatus.Aborted, entry.Status);

        var body = await PostOkAsync(token, EdgeBench.Batch([EdgeBench.ToEvent(entry)]));

        Assert.Equal(["RECORDED"], ResultsOf(body));
        var passage = Assert.Single(await PassagesAsync(code));
        Assert.Equal(("CARD_WRITE_ABORTED", "ABORTED", "ACCEPTED", "ABSENT"), (passage.Kind, passage.Status, passage.EdgeDecision, passage.MacStatus));
        using var db = _factory.CreateDbContext();
        var validation = await db.Validations.AsNoTracking().SingleAsync(v => v.Id == passage.ValidationId);
        Assert.Equal((ValidationDecision.Rejected, EdgeContractCodes.CardWriteAbortedReason), (validation.Decision, validation.Reason));
    }

    // ---------------------------------------------------------------- débit (D7), pannes et concurrence

    [Fact]
    public async Task Edge17_ThePerEventLimiter_Answers429_ThenTheSameBatchIsAccepted()
    {
        await using var factory = new JanusApiFactory();
        factory.ExtraSettings["RateLimiting:EdgeEventsPerSecond"] = "1";
        factory.ExtraSettings["RateLimiting:EdgeEventBurst"] = "500";
        using var client = factory.CreateClient();
        var (_, token) = await EnrollAsync(client);
        var now = factory.SimulatedTime.GetUtcNow().AddMinutes(-5);

        // Le limiteur compte chaque événement du lot, même INVALID : 500 événements « en cours » (rejetés sans
        // accès à la base) vident la rafale en quelques millisecondes.
        var unfinished = Enumerable.Range(1, 500).Select(i =>
        {
            var e = EdgeBench.SyntheticRefusal(i, now);
            e["status"] = EdgeContractCodes.StatusInProgress;
            return e;
        });
        var full = await PostOkAsync(token, EdgeBench.Batch(unfinished), client);
        Assert.All(ResultsOf(full), r => Assert.Equal("INVALID", r));

        var next = EdgeBench.Batch([EdgeBench.SyntheticRefusal(501, now), EdgeBench.SyntheticRefusal(502, now)]);
        using (var limited = await PostAsync(token, next, client))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.True(int.Parse(limited.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture) >= 1);
        }

        await Task.Delay(TimeSpan.FromSeconds(2.5));
        Assert.Equal(["RECORDED", "RECORDED"], ResultsOf(await PostOkAsync(token, next, client)));
    }

    [Fact]
    public async Task Edge18_AnAmbiguousCommit_IsReconciled_WithoutRecordingTheEventTwice()
    {
        var (code, token, _, _, entries) = await ThreePassagesAsync();
        var commitHook = _factory.Services.GetRequiredService<JanusTransactionCommitHook>();
        var target = entries[1].EventId;
        var failures = 0;
        commitHook.OnAfterValidationDatabaseCommitAsync = (_, id, _) =>
        {
            if (id == target && Interlocked.Increment(ref failures) == 1)
                throw new NpgsqlException("Simulated transport failure after PostgreSQL COMMIT before acknowledgement", new TimeoutException());
            return Task.CompletedTask;
        };
        try
        {
            var body = await PostOkAsync(token, EdgeBench.Batch(entries.Select(EdgeBench.ToEvent)));

            Assert.Equal(["RECORDED", "RECORDED", "RECORDED"], ResultsOf(body));
            Assert.Equal(1, failures);
            Assert.Equal(3, (await PassagesAsync(code)).Count);
        }
        finally
        {
            commitHook.OnAfterValidationDatabaseCommitAsync = null;
        }
    }

    [Fact]
    public async Task Edge19_TheSameBatchSentTwiceConcurrently_RecordsEachEventOnce_AndBothAnswersAgree()
    {
        var (code, token, _, _, entries) = await ThreePassagesAsync();
        var batch = EdgeBench.Batch(entries.Select(EdgeBench.ToEvent));

        var answers = await Task.WhenAll(PostOkAsync(token, batch), PostOkAsync(token, batch));

        Assert.Equal(ResultsOf(answers[0]), ResultsOf(answers[1]));
        Assert.All(ResultsOf(answers[0]), r => Assert.Contains(r, RecordedOrDuplicate));
        Assert.Equal(3, (await PassagesAsync(code)).Count);
        using var db = _factory.CreateDbContext();
        Assert.Equal(3, await db.Validations.CountAsync(v => v.TerminalId == code));
    }

    // ---------------------------------------------------------------- base et configuration

    [Fact]
    public async Task Edge20_EdgeTables_AreAppendOnly_ForTheRuntimeRole_AndProtectedByTriggers()
    {
        var (code, token, _, _, entries) = await ThreePassagesAsync();
        var tampered = EdgeBench.ToEvent(entries[0]);
        tampered["walletAfterMillimes"] = 1;
        await PostOkAsync(token, EdgeBench.Batch([tampered]));

        foreach (var table in new[] { "EdgePassages", "EdgeAnomalies", "EdgeBatches" })
        {
            // Nom de table issu d'une liste fixe du test ; la valeur filtrée reste paramétrée.
            var updateSql = string.Concat("UPDATE \"", table, "\" SET \"TerminalId\" = \"TerminalId\" WHERE \"TerminalId\" = {0}");
            var deleteSql = string.Concat("DELETE FROM \"", table, "\" WHERE \"TerminalId\" = {0}");

            using var runtime = _factory.CreateDbContext();
            var update = await Assert.ThrowsAsync<PostgresException>(() => runtime.Database.ExecuteSqlRawAsync(updateSql, code));
            Assert.Equal("42501", update.SqlState);
            var delete = await Assert.ThrowsAsync<PostgresException>(() => runtime.Database.ExecuteSqlRawAsync(deleteSql, code));
            Assert.Equal("42501", delete.SqlState);

            // Le propriétaire des tables est arrêté par le trigger (dans une transaction annulée par sécurité).
            await using var owner = _factory.CreateMigrationDbContext();
            await using var tx = await owner.Database.BeginTransactionAsync();
            var ownerUpdate = await Assert.ThrowsAsync<PostgresException>(() => owner.Database.ExecuteSqlRawAsync(updateSql, code));
            Assert.Equal("23000", ownerUpdate.SqlState);
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task Edge21_WithoutSealingKeys_TheBatchIsRefusedWith503()
    {
        await using var factory = new JanusApiFactory();
        factory.ExtraSettings["CardSecurity:Mode"] = null;
        using var client = factory.CreateClient();
        var (_, token) = await EnrollAsync(client);

        using var resp = await PostAsync(token, EdgeBench.Batch([EdgeBench.SyntheticRefusal(1, factory.SimulatedTime.GetUtcNow())]), client);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        Assert.Equal("card_security_unavailable", (await JsonAsync(resp)).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("Production", "Simulation", "refused outside Development")]
    [InlineData("Development", "Hsm", "must be empty or 'Simulation'")]
    public void Edge22_TheApiRefusesToStart_WithTestKeysOutsideDevelopment_OrAnUnknownMode(string environment, string mode, string expected)
    {
        using var baseFactory = new WebApplicationFactory<Program>();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("CardSecurity:Mode", mode);
        });

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(expected, ex.ToString(), StringComparison.Ordinal);
    }
}
