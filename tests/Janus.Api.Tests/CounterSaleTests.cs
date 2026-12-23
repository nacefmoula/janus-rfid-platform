using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Janus.Api.Features.EdgeSync;
using Janus.CardSecurity;
using Janus.Domain;
using Janus.Domain.Catalog;
using Janus.Domain.EdgeSync;
using Janus.Domain.Organizations;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.2a — Vente au guichet (ADR-010 §2.7 et §6 ; décisions G1 à G17) : journal signé et chaîné, rejeu, conflit,
/// trous, isolation des organisations, vente enregistrée avec anomalie, émission sans écriture de porte-monnaie, lien
/// carte-porteur unique, écritures carte dans la suite des compteurs, contrat sans vente, concurrence, droits et triggers.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public class CounterSaleTests : IAsyncLifetime
{
    private const string BatchUrl = "/api/counters/me/sale-batches";
    private static readonly ServiceDayClock Clock = ServiceDayClock.Default();

    private readonly JanusApiFactory _factory = new();
    private readonly List<CounterJournal> _counters = [];
    private readonly CapturingLoggerProvider _logs = new();
    private WebApplicationFactory<Program> _app = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _app = _factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:AdminPermitLimit"] = "10000",
                ["RateLimiting:AnonymousPermitLimit"] = "10000",
                ["RateLimiting:CardsReadPermitLimit"] = "10000",
            }));
            b.ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
        });
        _client = _app.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        await _factory.DisposeAsync();
        foreach (var counter in _counters)
            counter.Dispose();
        _logs.Dispose();
    }

    // ---------------------------------------------------------------- helpers

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private DateTimeOffset Now => DateTimeOffset.FromUnixTimeMilliseconds(_factory.SimulatedTime.GetUtcNow().ToUnixTimeMilliseconds());

    private DateOnly Today => Clock.ServiceDayOf(_factory.SimulatedTime.GetUtcNow());

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? token, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    private Task<HttpResponseMessage> AdminAsync(HttpMethod method, string url, object? body = null) => SendAsync(method, url, JanusApiFactory.AdminToken, body);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage resp)
    {
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage resp) =>
        (await JsonAsync(resp)).TryGetProperty("error", out var e) ? e.GetString() : null;

    private async Task CreatedAsync(HttpMethod method, string url, object body)
    {
        using var resp = await AdminAsync(method, url, body);
        Assert.True(resp.StatusCode == HttpStatusCode.Created, $"{url}: {(int)resp.StatusCode} {await resp.Content.ReadAsStringAsync()}");
    }

    /// <summary>
    /// Organisation de vente : profils SCOLAIRE (fin 30/06), GRAT (gratuité) et CIVIL, produit RESEAU-30, grille v1
    /// (abonnement 60 000 civil, 25 000 scolaire, 0 gratuit ; carte neuve 5 000), en vigueur demain ; l'horloge passe à demain 9 h.
    /// </summary>
    private async Task<string> SalesOrganizationAsync()
    {
        var org = "SAL-" + Suffix();
        await CreatedAsync(HttpMethod.Post, "/api/organizations", new { code = org, name = "Ventes " + org });
        var tomorrow = Iso(Today.AddDays(1));
        foreach (var (code, nature, endOfYear) in new[] { ("SCOLAIRE", "SCHOOL", (string?)"06-30"), ("GRAT", "FREE", null), ("CIVIL", "CIVIL", null) })
            await CreatedAsync(HttpMethod.Post, $"/api/organizations/{org}/profiles",
                new { code, nature, name = "Profil " + code, endOfYear, effectiveFrom = tomorrow, reason = "Ouverture" });
        await CreatedAsync(HttpMethod.Post, $"/api/organizations/{org}/products",
            new { code = "RESEAU-30", name = "Réseau 30 jours", durationDays = 30, wholeNetwork = true, reason = "Lancement" });
        await CreatedAsync(HttpMethod.Post, $"/api/organizations/{org}/price-grids", new
        {
            baseVersion = 0, effectiveFrom = tomorrow, newCardFeeMillimes = 5_000, reason = "Tarifs",
            prices = new[]
            {
                new { productCode = "RESEAU-30", profileCode = "CIVIL", priceMillimes = 60_000 },
                new { productCode = "RESEAU-30", profileCode = "SCOLAIRE", priceMillimes = 25_000 },
                new { productCode = "RESEAU-30", profileCode = "GRAT", priceMillimes = 0 },
            },
        });
        _factory.SimulatedTime.SetUtcNow(Clock.StartOf(Today.AddDays(1)).AddHours(9).ToUniversalTime());
        return org;
    }

    private async Task<long> NewHolderAsync(string org, string lastName = "Ben Salah", string firstName = "Amira", string birthDate = "2010-05-04")
    {
        using var resp = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders",
            new { requestId = Guid.NewGuid(), lastName, firstName, birthDate });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await JsonAsync(resp)).GetProperty("id").GetInt64();
    }

    private async Task<long> NewProofAsync(string org, long holderId, string profileCode = "SCOLAIRE", string? reference = null)
    {
        using var resp = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{holderId}/proofs",
            new { requestId = Guid.NewGuid(), profileCode, documentReference = reference ?? "CERT-" + Suffix() });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await JsonAsync(resp)).GetProperty("id").GetInt64();
    }

    private async Task<CounterJournal> EnrollCounterAsync(string org, string? code = null)
    {
        code ??= "GUICHET-" + Suffix();
        var counter = new CounterJournal(code, ECDsa.Create(ECCurve.NamedCurves.nistP256));
        _counters.Add(counter);
        using var resp = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/terminals",
            new { code, label = "Guichet " + code, type = EquipmentTypes.Counter, journalPublicKey = SaleJournalKeys.Export(counter.Key) });
        Assert.True(resp.StatusCode == HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        var body = await JsonAsync(resp);
        Assert.Equal(EquipmentTypes.Counter, body.GetProperty("type").GetString());
        counter.Token = body.GetProperty("token").GetString()!;
        return counter;
    }

    private async Task<(string Code, string Token)> EnrollTerminalAsync(string org)
    {
        var code = "BORNE-" + Suffix();
        using var resp = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/terminals", new { code, label = "Borne " + code });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (code, (await JsonAsync(resp)).GetProperty("token").GetString()!);
    }

    private async Task<HttpResponseMessage> PostBatchAsync(CounterJournal counter, Guid batchId, IEnumerable<object> sales) =>
        await SendAsync(HttpMethod.Post, BatchUrl, counter.Token, new { batchId, sales = sales.ToArray() });

    private async Task<JsonElement[]> PostOkAsync(CounterJournal counter, params object[] sales)
    {
        using var resp = await PostBatchAsync(counter, Guid.NewGuid(), sales);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.OK, $"{(int)resp.StatusCode}: {text}");
        using var doc = JsonDocument.Parse(text);
        return [.. doc.RootElement.Clone().GetProperty("results").EnumerateArray()];
    }

    private static string Result(JsonElement result) => result.GetProperty("result").GetString()!;

    private static string[] Anomalies(JsonElement result) => [.. result.GetProperty("anomalies").EnumerateArray().Select(a => a.GetString()!)];

    private SaleJournalLine Issue(string uid, long? holderId = null, long? proofId = null, string profile = "SCOLAIRE")
    {
        var day = Clock.ServiceDayOf(Now);
        return new()
        {
            CounterCode = "", SaleNumber = 1, PreviousHash = "", SoldAt = Now, Type = SaleTypes.CardIssue, CardUid = uid,
            HolderId = holderId, ProofId = proofId, ProfileCode = profile,
            ProfileLastServiceDay = profile == "SCOLAIRE" ? ProfileEndRule.EndOfYearAfter(day, new EndOfYear(6, 30)) : null,
            CardLastServiceDay = day.AddYears(5), AmountMillimes = 0,
        };
    }

    private SaleJournalLine Subscription(string uid, long? holderId, string profile = "SCOLAIRE", int amount = 25_000, int index = 0, int firstOffset = 0)
    {
        var day = Clock.ServiceDayOf(Now);
        var first = day.AddDays(firstOffset);
        DateOnly? profileLast = profile == "SCOLAIRE" ? ProfileEndRule.EndOfYearAfter(day, new EndOfYear(6, 30)) : null;
        var last = first.AddDays(29);
        if (profileLast is { } end && end < last)
            last = end;
        return new()
        {
            CounterCode = "", SaleNumber = 1, PreviousHash = "", SoldAt = Now, Type = SaleTypes.Subscription, CardUid = uid,
            HolderId = holderId, ProfileCode = profile, ProfileLastServiceDay = profileLast, ProductCode = "RESEAU-30",
            ContractIndex = index, FirstServiceDay = first, LastServiceDay = last, AmountMillimes = amount, GridVersion = 1,
        };
    }

    private async Task<int> CardIdAsync(string uid)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Cards.Where(c => c.Uid == uid).Select(c => c.Id).SingleAsync();
    }

    // SQL de test écrit dans ce fichier, à partir de constantes et d'identifiants renvoyés par l'API : aucune entrée externe.
#pragma warning disable CA2100
    private static async Task<PostgresException> SqlFailsAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ProvisioningLock.AcquireAsync(conn, tx); // TRUNCATE … CASCADE du propriétaire : voir ProvisioningLock.
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        await tx.RollbackAsync();
        return ex;
    }
#pragma warning restore CA2100

    /// <summary>Le guichet simulé : sa clé de signature, son numéro suivant et l'empreinte de sa dernière ligne.</summary>
    private sealed class CounterJournal(string code, ECDsa key) : IDisposable
    {
        public string Code { get; } = code;
        public string Token { get; set; } = "";
        public ECDsa Key { get; } = key;

        public void Dispose() => Key.Dispose();
        public long NextNumber { get; set; } = 1;
        public string PreviousHash { get; set; } = SaleJournalFormat.GenesisHash;

        /// <summary>Signe la vente suivante du journal (numéro et chaînage) ; une écriture carte reçoit un sceau valide.</summary>
        public Dictionary<string, object?> Next(SaleJournalLine template, long? cardCounter = null, bool badSeal = false)
        {
            var line = template with { CounterCode = Code, SaleNumber = NextNumber, PreviousHash = PreviousHash };
            if (SaleTypes.WritesCard(line.Type))
                line = Sealed(line, cardCounter ?? 1, badSeal);
            var canonical = SaleJournalFormat.Canonical(line);
            NextNumber++;
            PreviousHash = SaleJournalFormat.Hash(canonical);
            return ToDto(line, SaleJournalFormat.Sign(Key, canonical));
        }

        /// <summary>Signe une ligne telle quelle (numéro et empreinte précédente fournis), sans avancer le journal.</summary>
        public Dictionary<string, object?> Sign(SaleJournalLine line) => ToDto(line, SaleJournalFormat.Sign(Key, SaleJournalFormat.Canonical(line)));

        public static SaleJournalLine Sealed(SaleJournalLine line, long cardCounter, bool badSeal = false)
        {
            var keys = SimulationKeySet.Test;
            var write = new SealedCardWrite(line.SoldAt, line.CounterCode, cardCounter, line.SaleNumber, line.ContractIndex);
            var seal = Convert.ToHexString(JanusCardSeals.ComputeCardWriteSeal(JanusCardKeys.DeriveCardKey(keys.MacMasterKey(), line.CardUid), line.CardUid, write));
            return line with { CardCounter = cardCounter, CardSeal = badSeal ? "0000000000000000" : seal, KeyVersion = keys.KeyVersion };
        }

        public static Dictionary<string, object?> ToDto(SaleJournalLine l, string signature) => new()
        {
            ["saleNumber"] = l.SaleNumber, ["previousHash"] = l.PreviousHash, ["soldAt"] = l.SoldAt, ["type"] = l.Type, ["cardUid"] = l.CardUid,
            ["holderId"] = l.HolderId, ["proofId"] = l.ProofId, ["profileCode"] = l.ProfileCode, ["profileLastServiceDay"] = l.ProfileLastServiceDay,
            ["cardLastServiceDay"] = l.CardLastServiceDay, ["productCode"] = l.ProductCode, ["contractIndex"] = l.ContractIndex,
            ["firstServiceDay"] = l.FirstServiceDay, ["lastServiceDay"] = l.LastServiceDay, ["originalSaleCounterCode"] = l.OriginalSaleCounterCode,
            ["originalSaleNumber"] = l.OriginalSaleNumber, ["replacedCardUid"] = l.ReplacedCardUid, ["amountMillimes"] = l.AmountMillimes,
            ["gridVersion"] = l.GridVersion, ["cardCounter"] = l.CardCounter, ["cardSeal"] = l.CardSeal, ["keyVersion"] = l.KeyVersion,
            ["signature"] = signature,
        };
    }

    // ---------------------------------------------------------------- enrôlement et accès (G1, G2)

    [Fact]
    public async Task Sale01_ACounter_IsEnrolledWithItsJournalKey_AndOnlyReachesTheCounterRoutes()
    {
        var org = await SalesOrganizationAsync();
        using (var noKey = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/terminals", new { code = "G-" + Suffix(), label = "G", type = "COUNTER" }))
            Assert.Equal("invalid_journal_public_key", await ErrorAsync(noKey));
        using var anyKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using (var keyOnTerminal = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/terminals",
                   new { code = "B-" + Suffix(), label = "B", journalPublicKey = SaleJournalKeys.Export(anyKey) }))
            Assert.Equal("invalid_journal_public_key", await ErrorAsync(keyOnTerminal));
        using (var badType = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/terminals", new { code = "X-" + Suffix(), label = "X", type = "KIOSK" }))
            Assert.Equal("invalid_equipment_type", await ErrorAsync(badType));

        var counter = await EnrollCounterAsync(org);
        var (_, terminalToken) = await EnrollTerminalAsync(org);

        // Une borne n'envoie pas de ventes ; un guichet ne valide pas de passages et ne lit pas de cartes ni la recette.
        using (var terminalSales = await SendAsync(HttpMethod.Post, BatchUrl, terminalToken, new { batchId = Guid.NewGuid(), sales = Array.Empty<object>() }))
            Assert.Equal(HttpStatusCode.Forbidden, terminalSales.StatusCode);
        using (var counterPassages = await SendAsync(HttpMethod.Post, "/api/terminals/me/validation-batches", counter.Token, new { batchId = Guid.NewGuid(), events = Array.Empty<object>() }))
            Assert.Equal(HttpStatusCode.Forbidden, counterPassages.StatusCode);
        using (var counterCard = await SendAsync(HttpMethod.Get, "/api/cards/04A1B2C3D4E5F6", counter.Token))
            Assert.Equal(HttpStatusCode.Forbidden, counterCard.StatusCode);
        using (var counterSales = await SendAsync(HttpMethod.Get, $"/api/organizations/{org}/sales", counter.Token))
            Assert.Equal(HttpStatusCode.Forbidden, counterSales.StatusCode);
        using (var anonymous = await SendAsync(HttpMethod.Post, BatchUrl, null, new { batchId = Guid.NewGuid(), sales = Array.Empty<object>() }))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        // Le catalogue du guichet : profils, produits et grille en vigueur, sans aucune donnée de porteur.
        using var catalog = await SendAsync(HttpMethod.Get, "/api/counters/me/catalog", counter.Token);
        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
        var body = await JsonAsync(catalog);
        Assert.Equal(1, body.GetProperty("priceGrid").GetProperty("version").GetInt32());
        Assert.Equal(3, body.GetProperty("profiles").GetArrayLength());
        Assert.Equal("RESEAU-30", body.GetProperty("products")[0].GetProperty("code").GetString());
        using (var terminalCatalog = await SendAsync(HttpMethod.Get, "/api/counters/me/catalog", terminalToken))
            Assert.Equal(HttpStatusCode.Forbidden, terminalCatalog.StatusCode);
    }

    // ---------------------------------------------------------------- parcours complet (G4, G6, G8, G14)

    [Fact]
    public async Task Sale02_IssueThenSubscription_AreRecorded_TheCardHasNoMoney_AndIsLinkedOnce_ThenTheBatchReplays()
    {
        var org = await SalesOrganizationAsync();
        var holder = await NewHolderAsync(org);
        var proof = await NewProofAsync(org, holder);
        var counter = await EnrollCounterAsync(org);
        var uid = EdgeBench.NewUid();

        var sales = new[] { counter.Next(Issue(uid, holder, proof)), counter.Next(Subscription(uid, holder), cardCounter: 1) };
        var batchId = Guid.NewGuid();
        using var first = await PostBatchAsync(counter, batchId, sales);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await first.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(firstBody))
        {
            var results = doc.RootElement.GetProperty("results").EnumerateArray().ToArray();
            Assert.All(results, r => Assert.Equal(SaleResults.Recorded, Result(r)));
            Assert.All(results, r => Assert.Empty(Anomalies(r)));
            Assert.False(doc.RootElement.GetProperty("replayed").GetBoolean());
        }

        // Même lot rejoué : mêmes résultats, rien de plus ; même identifiant avec un autre contenu : 409.
        using (var replay = await PostBatchAsync(counter, batchId, sales))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            var body = await JsonAsync(replay);
            Assert.True(body.GetProperty("replayed").GetBoolean());
            Assert.Equal(SaleResults.Recorded, Result(body.GetProperty("results")[1]));
        }
        using (var other = await PostBatchAsync(counter, batchId, [sales[0]]))
        {
            Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
            Assert.Equal("batch_conflict", await ErrorAsync(other));
        }

        await using (var db = _factory.CreateDbContext())
        {
            var card = await db.Cards.SingleAsync(c => c.Uid == uid);
            Assert.Equal(0, card.BalanceMillimes);
            Assert.False(await db.WalletLedgerEntries.AnyAsync(e => e.CardId == card.Id));
            Assert.Equal(2, await db.Sales.CountAsync(s => s.CardId == card.Id));
            var link = await db.CardHolders.SingleAsync(l => l.CardId == card.Id);
            Assert.Equal(holder, link.HolderId);
            Assert.True(await db.EdgeSettlements.AnyAsync(s => s.CardId == card.Id && s.SaleId != null && s.Counter == 1));
        }

        // Lecture administrateur : journal, recette, lien carte-porteur et cartes du porteur.
        using (var list = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/sales?cardUid={uid}"))
        {
            var items = (await JsonAsync(list)).GetProperty("items");
            Assert.Equal(2, items.GetArrayLength());
            Assert.Equal(SaleTypes.Subscription, items[0].GetProperty("type").GetString());
            Assert.Equal(SaleCardSealStatuses.Valid, items[0].GetProperty("cardSealStatus").GetString());
        }
        var day = Iso(Clock.ServiceDayOf(Now));
        using (var summary = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/sales/summary?from={day}&to={day}"))
        {
            var body = await JsonAsync(summary);
            Assert.Equal(2, body.GetProperty("totalCount").GetInt64());
            Assert.Equal(25_000, body.GetProperty("totalAmountMillimes").GetInt64());
        }
        using (var link = await AdminAsync(HttpMethod.Get, $"/api/cards/{uid}/holder"))
            Assert.Equal(holder, (await JsonAsync(link)).GetProperty("holderId").GetInt64());
        using (var cards = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/{holder}/cards"))
            Assert.Equal(uid, (await JsonAsync(cards))[0].GetProperty("cardUid").GetString());
        using (var anonymous = await AdminAsync(HttpMethod.Get, $"/api/cards/{EdgeBench.NewUid()}/holder"))
            Assert.Equal(HttpStatusCode.NotFound, anonymous.StatusCode);

        // Le lendemain, à l'ouverture : la veille arrêtée à la même heure n'a encore rien vendu.
        _factory.SimulatedTime.SetUtcNow(Clock.StartOf(Today.AddDays(1)).ToUniversalTime());
        using (var summary = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/sales/summary?from={day}&to={day}&untilNow=true"))
            Assert.Equal(0, (await JsonAsync(summary)).GetProperty("totalCount").GetInt64());
    }

    [Fact]
    public async Task Sale03_ALinkedCard_NeverChangesHolder_AndASecondIssue_IsAnAnomaly()
    {
        var org = await SalesOrganizationAsync();
        var holder = await NewHolderAsync(org);
        var other = await NewHolderAsync(org);
        var proof = await NewProofAsync(org, holder);
        var counter = await EnrollCounterAsync(org);
        var uid = EdgeBench.NewUid();

        var results = await PostOkAsync(counter,
            counter.Next(Issue(uid, holder, proof)),
            counter.Next(Subscription(uid, other), cardCounter: 1),
            counter.Next(Issue(uid, holder, proof)));
        Assert.Equal(SaleResults.Recorded, Result(results[0]));
        Assert.Equal([SaleAnomalyTypes.HolderMismatch], Anomalies(results[1]));
        Assert.Contains(SaleAnomalyTypes.CardAlreadyIssued, Anomalies(results[2]));

        await using var db = _factory.CreateDbContext();
        var cardId = await CardIdAsync(uid);
        Assert.Equal(holder, (await db.CardHolders.SingleAsync(l => l.CardId == cardId)).HolderId);
        Assert.Equal(1, await db.Cards.CountAsync(c => c.Uid == uid));
    }

    // ---------------------------------------------------------------- vente avec anomalie (G4, G5, G7)

    [Fact]
    public async Task Sale04_AWellSignedSaleBreakingARule_IsRecordedWithItsAnomaly_AndCountsInTheTakings()
    {
        var org = await SalesOrganizationAsync();
        var holder = await NewHolderAsync(org);
        var proof = await NewProofAsync(org, holder);
        var counter = await EnrollCounterAsync(org);
        var uid = EdgeBench.NewUid();
        var civilUid = EdgeBench.NewUid();
        var lostUid = EdgeBench.NewUid();

        var results = await PostOkAsync(counter,
            counter.Next(Issue(uid, holder, proof)),
            counter.Next(Subscription(uid, holder, amount: 20_000), cardCounter: 1),                           // prix différent
            counter.Next(Issue(civilUid, holder, null)),                                                       // scolaire sans justificatif
            counter.Next(Subscription(uid, holder, firstOffset: 31, index: 1), cardCounter: 2),                 // début au-delà de J+30
            counter.Next(Issue(lostUid, null, null, "CIVIL")),
            counter.Next(new SaleJournalLine
            {
                CounterCode = "", SaleNumber = 1, PreviousHash = "", SoldAt = Now, Type = SaleTypes.NewCardFee, CardUid = EdgeBench.NewUid(),
                ReplacedCardUid = lostUid, AmountMillimes = 5_000, GridVersion = 1,
            }));                                                                                                // carte non opposée
        Assert.Equal(SaleResults.Recorded, Result(results[0]));
        Assert.Equal([SaleAnomalyTypes.PriceMismatch], Anomalies(results[1]));
        Assert.Equal([SaleAnomalyTypes.ProofMissing], Anomalies(results[2]));
        Assert.Equal([SaleAnomalyTypes.StartOutOfRange], Anomalies(results[3]));
        Assert.Equal(SaleResults.Recorded, Result(results[4]));
        Assert.Equal([SaleAnomalyTypes.FeeWithoutLoss], Anomalies(results[5]));
        Assert.All(results.Skip(1).Where((_, i) => i != 3), r => Assert.Equal(SaleResults.Anomaly, Result(r)));

        var day = Iso(Clock.ServiceDayOf(Now));
        using (var summary = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/sales/summary?from={day}&to={day}"))
        {
            var body = await JsonAsync(summary);
            Assert.Equal(6, body.GetProperty("totalCount").GetInt64());
            Assert.Equal(20_000 + 25_000 + 5_000, body.GetProperty("totalAmountMillimes").GetInt64());
        }
        using (var anomalies = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/sale-anomalies?type={SaleAnomalyTypes.PriceMismatch}"))
        {
            var item = Assert.Single((await JsonAsync(anomalies)).GetProperty("items").EnumerateArray());
            Assert.Equal(counter.Code, item.GetProperty("counterCode").GetString());
            Assert.Contains("amount=20000, expected=25000", item.GetProperty("detail").GetString(), StringComparison.Ordinal);
        }
    }

    // ---------------------------------------------------------------- journal signé et chaîné (G3)

    [Fact]
    public async Task Sale05_ABadSignature_ABrokenChain_AndAMalformedLine_AreRefused_WithoutStoringTheSale()
    {
        var org = await SalesOrganizationAsync();
        var counter = await EnrollCounterAsync(org);
        var uid = EdgeBench.NewUid();
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var genuine = Issue(uid, null, null, "CIVIL") with { CounterCode = counter.Code, SaleNumber = 1, PreviousHash = SaleJournalFormat.GenesisHash };
        var forged = CounterJournal.ToDto(genuine, SaleJournalFormat.Sign(stranger, SaleJournalFormat.Canonical(genuine)));
        var tampered = CounterJournal.ToDto(genuine with { AmountMillimes = 1 }, SaleJournalFormat.Sign(counter.Key, SaleJournalFormat.Canonical(genuine)));
        var brokenGenesis = counter.Sign(genuine with { PreviousHash = new string('F', 64) });
        var malformed = counter.Sign(genuine with { CardLastServiceDay = null });

        var results = await PostOkAsync(counter, forged, tampered, brokenGenesis, malformed);
        Assert.All(results, r => Assert.Equal(SaleResults.Invalid, Result(r)));
        Assert.Equal([SaleAnomalyTypes.SignatureInvalid], Anomalies(results[0]));
        Assert.Equal([SaleAnomalyTypes.SignatureInvalid], Anomalies(results[1]));
        Assert.Equal([SaleAnomalyTypes.ChainBroken], Anomalies(results[2]));
        Assert.Equal("genesis", results[2].GetProperty("reason").GetString());
        Assert.Equal([SaleAnomalyTypes.Malformed], Anomalies(results[3]));
        Assert.Equal("cardLastServiceDay", results[3].GetProperty("reason").GetString());

        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Sales.AnyAsync(s => s.CounterCode == counter.Code));
        Assert.False(await db.Cards.AnyAsync(c => c.Uid == uid));
        Assert.Equal(4, await db.SaleAnomalies.CountAsync(a => a.SaleId == null && a.CardUid == uid));
    }

    [Fact]
    public async Task Sale06_SameNumberSameLine_IsADuplicate_SameNumberAnotherLine_IsAConflict()
    {
        var org = await SalesOrganizationAsync();
        var counter = await EnrollCounterAsync(org);
        var uid = EdgeBench.NewUid();
        var line = Issue(uid, null, null, "CIVIL") with { CounterCode = counter.Code, SaleNumber = 1, PreviousHash = SaleJournalFormat.GenesisHash };

        Assert.Equal(SaleResults.Recorded, Result((await PostOkAsync(counter, counter.Sign(line)))[0]));
        Assert.Equal(SaleResults.Duplicate, Result((await PostOkAsync(counter, counter.Sign(line)))[0]));
        var conflict = (await PostOkAsync(counter, counter.Sign(line with { CardLastServiceDay = line.CardLastServiceDay!.Value.AddDays(1) })))[0];
        Assert.Equal(SaleResults.Conflict, Result(conflict));
        Assert.Equal([SaleAnomalyTypes.NumberConflict], Anomalies(conflict));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.Sales.CountAsync(s => s.CounterCode == counter.Code));
    }

    [Fact]
    public async Task Sale07_AMissingSale_IsAGap_ThenArrivesLate_AndMustBeTheLineTheNextSaleChained()
    {
        var org = await SalesOrganizationAsync();
        var counter = await EnrollCounterAsync(org);
        var s1 = counter.Next(Issue(EdgeBench.NewUid(), null, null, "CIVIL"));
        var missingLine = Issue(EdgeBench.NewUid(), null, null, "CIVIL") with { CounterCode = counter.Code, SaleNumber = 2, PreviousHash = counter.PreviousHash };
        var s2 = counter.Next(missingLine);
        var s3 = counter.Next(Issue(EdgeBench.NewUid(), null, null, "CIVIL"));

        Assert.Equal(SaleResults.Recorded, Result((await PostOkAsync(counter, s1))[0]));
        var gap = (await PostOkAsync(counter, s3))[0];
        Assert.Equal([SaleAnomalyTypes.SequenceGap], Anomalies(gap));

        // Une ligne 2 réécrite (même numéro, autre contenu) ne s'insère pas : la vente 3 a chaîné l'originale.
        var rewritten = counter.Sign(missingLine with { CardLastServiceDay = missingLine.CardLastServiceDay!.Value.AddDays(-1) });
        var refused = (await PostOkAsync(counter, rewritten))[0];
        Assert.Equal((SaleResults.Invalid, "next_hash"), (Result(refused), refused.GetProperty("reason").GetString()));
        var late = (await PostOkAsync(counter, s2))[0];
        Assert.Equal(SaleResults.Recorded, Result(late));

        // Vente 4 chaînée sur une autre ligne que la vente 3 enregistrée : journal réécrit, refusée.
        var forked = counter.Sign(Issue(EdgeBench.NewUid(), null, null, "CIVIL") with { CounterCode = counter.Code, SaleNumber = 4, PreviousHash = new string('E', 64) });
        var fork = (await PostOkAsync(counter, forked))[0];
        Assert.Equal((SaleResults.Invalid, "previous_hash"), (Result(fork), fork.GetProperty("reason").GetString()));
        Assert.Equal(SaleResults.Recorded, Result((await PostOkAsync(counter, counter.Next(Issue(EdgeBench.NewUid(), null, null, "CIVIL"))))[0]));
    }

    [Fact]
    public async Task Sale08_ACardHolderOrProofOfAnotherOrganization_IsRefused()
    {
        var org = await SalesOrganizationAsync();
        var otherOrg = await SalesOrganizationAsync();
        var foreignHolder = await NewHolderAsync(otherOrg);
        var foreignProof = await NewProofAsync(otherOrg, foreignHolder);
        var foreignCounter = await EnrollCounterAsync(otherOrg);
        var foreignUid = EdgeBench.NewUid();
        Assert.Equal(SaleResults.Recorded, Result((await PostOkAsync(foreignCounter, foreignCounter.Next(Issue(foreignUid, null, null, "CIVIL"))))[0]));

        var counter = await EnrollCounterAsync(org);
        var results = await PostOkAsync(counter,
            counter.Next(Subscription(foreignUid, null, "CIVIL", 60_000), cardCounter: 1),
            counter.Next(Issue(EdgeBench.NewUid(), foreignHolder, foreignProof)));
        Assert.All(results, r => Assert.Equal(SaleResults.Invalid, Result(r)));
        Assert.All(results, r => Assert.Equal([SaleAnomalyTypes.OtherOrganization], Anomalies(r)));
        Assert.Equal("cardUid", results[0].GetProperty("reason").GetString());
        Assert.Equal("holderId", results[1].GetProperty("reason").GetString());

        // Le guichet de l'autre organisation ne voit pas de trou : ses ventes ne sont pas mêlées.
        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Sales.AnyAsync(s => s.CounterCode == counter.Code));
    }

    // ---------------------------------------------------------------- suite des compteurs (G13) et contrat sans vente (G12)

    [Fact]
    public async Task Sale09_ACounterWriteAndPassages_FormOneCounterSequence_WithoutFalseGap_AndAnInvalidSealIsNotSettled()
    {
        var demo = OrganizationDefaults.DemoOrganizationCode;
        var counter = await EnrollCounterAsync(demo);
        var (terminalCode, terminalToken) = await EnrollTerminalAsync(demo);
        var bench = new EdgeBench(terminalCode, _factory.SimulatedTime.GetUtcNow().AddMinutes(-30));
        var uid = EdgeBench.NewUid();
        var card = bench.Issue(uid);
        await using (var db = _factory.CreateDbContext())
        {
            db.Cards.Add(new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = uid, Status = CardStatus.Active, Label = "Carte " + uid });
            await db.SaveChangesAsync();
        }
        var cardId = await CardIdAsync(uid);

        // La vente (compteur 2) arrive avant le passage (compteur 1) : elle attend, sans fausse anomalie de trou.
        var sale = await PostOkAsync(counter, counter.Next(Subscription(uid, null, "CIVIL", 60_000), cardCounter: 2));
        Assert.Contains(Result(sale[0]), new[] { SaleResults.Recorded, SaleResults.Anomaly }); // selon le catalogue de l'organisation de démonstration
        var passage = bench.Tap(card);
        using (var resp = await SendAsync(HttpMethod.Post, "/api/terminals/me/validation-batches", terminalToken, EdgeBench.Batch([EdgeBench.ToEvent(passage)])))
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        // Un sceau faux n'entre pas dans la suite.
        var forged = await PostOkAsync(counter, counter.Next(Subscription(uid, null, "CIVIL", 60_000, index: 1), cardCounter: 3, badSeal: true));
        Assert.Contains(SaleAnomalyTypes.CardSealInvalid, Anomalies(forged[0]));

        await using var check = _factory.CreateDbContext();
        var settlements = await check.EdgeSettlements.Where(s => s.CardId == cardId).OrderBy(s => s.Counter).ToListAsync();
        Assert.Equal([1L, 2L], settlements.Select(s => s.Counter));
        Assert.All(settlements, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        Assert.NotNull(settlements[0].EdgePassageId);
        Assert.NotNull(settlements[1].SaleId);
        Assert.False(await check.EdgeAnomalies.AnyAsync(a => a.CardUid == uid && a.Type == EdgeAnomalyTypes.CardCounterGap));
        Assert.False(await check.WalletLedgerEntries.AnyAsync(e => e.CardId == cardId));
    }

    [Fact]
    public async Task Sale10_AContractWithoutSale_IsRaisedAfterExactlySevenDays_Once_AndNotWhenTheSaleArrived()
    {
        var demo = OrganizationDefaults.DemoOrganizationCode;
        var counter = await EnrollCounterAsync(demo);
        var unknownCounter = "GX-" + Suffix();
        var (terminalCode, terminalToken) = await EnrollTerminalAsync(demo);
        var bench = new EdgeBench(terminalCode, _factory.SimulatedTime.GetUtcNow().AddMinutes(-30));
        var today = EdgeBench.ServiceDayOf(bench.Clock.GetUtcNow());
        SubscriptionContract Contract(string equipment) => new(0, "MONTH-NETWORK", today.AddDays(-1), today.AddDays(28),
            SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, new SaleReference(equipment, 1));

        // Vente 1 du guichet reçue : son contrat n'est pas orphelin. Vente 1 d'un guichet inconnu : jamais reçue.
        Assert.Equal(SaleResults.Recorded, Result((await PostOkAsync(counter, counter.Next(Issue(EdgeBench.NewUid(), null, null, "CIVIL"))))[0]));
        var sold = bench.Tap(bench.Issue(EdgeBench.NewUid(), [Contract(counter.Code)]));
        var orphan = bench.Tap(bench.Issue(EdgeBench.NewUid(), [Contract(unknownCounter)]));
        using (var resp = await SendAsync(HttpMethod.Post, "/api/terminals/me/validation-batches", terminalToken,
                   EdgeBench.Batch([EdgeBench.ToEvent(sold), EdgeBench.ToEvent(orphan)])))
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var detector = _factory.Services.GetRequiredService<ContractWithoutSaleDetector>();
        var receivedAt = _factory.SimulatedTime.GetUtcNow();
        async Task<int> CountAsync(string equipment)
        {
            await using var db = _factory.CreateDbContext();
            return await db.EdgeAnomalies.CountAsync(a => a.Type == EdgeAnomalyTypes.ContractWithoutSale && a.Detail == $"sale={equipment}/1");
        }

        _factory.SimulatedTime.SetUtcNow(receivedAt + TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1));
        await detector.DetectAsync(CancellationToken.None);
        Assert.Equal(0, await CountAsync(unknownCounter));

        _factory.SimulatedTime.SetUtcNow(receivedAt + TimeSpan.FromDays(7)); // délai figé par l'ADR (G12), pas lu dans le code testé
        await detector.DetectAsync(CancellationToken.None);
        await detector.DetectAsync(CancellationToken.None);
        Assert.Equal(1, await CountAsync(unknownCounter));
        Assert.Equal(0, await CountAsync(counter.Code));
    }

    // ---------------------------------------------------------------- concurrence

    [Fact]
    public async Task Sale11_TheSameBatchTwiceAtOnce_IsRecordedOnce()
    {
        var org = await SalesOrganizationAsync();
        var counter = await EnrollCounterAsync(org);
        var sales = Enumerable.Range(0, 5).Select(_ => counter.Next(Issue(EdgeBench.NewUid(), null, null, "CIVIL"))).ToArray();
        var batchId = Guid.NewGuid();

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => PostBatchAsync(counter, batchId, sales)));
        try
        {
            Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            var bodies = await Task.WhenAll(responses.Select(JsonAsync));
            Assert.All(bodies, b => Assert.All(b.GetProperty("results").EnumerateArray(), r =>
                Assert.Contains(Result(r), new[] { SaleResults.Recorded, SaleResults.Duplicate })));
        }
        finally
        {
            foreach (var r in responses) r.Dispose();
        }
        await using var db = _factory.CreateDbContext();
        Assert.Equal(5, await db.Sales.CountAsync(s => s.CounterCode == counter.Code));
        Assert.Equal(1, await db.SaleBatches.CountAsync(b => b.BatchId == batchId));
    }

    [Fact]
    public async Task Sale12_TwoCountersSellingTheSameSlotAtOnce_AreSerialized_TheSecondIsSlotInUse()
    {
        var org = await SalesOrganizationAsync();
        var first = await EnrollCounterAsync(org);
        var second = await EnrollCounterAsync(org);
        var uid = EdgeBench.NewUid();
        Assert.Equal(SaleResults.Recorded, Result((await PostOkAsync(first, first.Next(Issue(uid, null, null, "CIVIL"))))[0]));

        var a = first.Next(Subscription(uid, null, "CIVIL", 60_000), cardCounter: 1);
        var b = second.Next(Subscription(uid, null, "CIVIL", 60_000), cardCounter: 1);
        var results = await Task.WhenAll(PostOkAsync(first, a), PostOkAsync(second, b));
        var outcomes = results.Select(r => Anomalies(r[0])).ToList();
        Assert.Single(outcomes, o => o.Length == 0);
        Assert.Single(outcomes, o => o.SequenceEqual([SaleAnomalyTypes.SlotInUse]));
    }

    // ---------------------------------------------------------------- droits et triggers

    [Fact]
    public async Task Sale13_SalesTables_AreAppendOnly_ForTheRuntimeRole_AndProtectedByTriggers()
    {
        var org = await SalesOrganizationAsync();
        var counter = await EnrollCounterAsync(org);
        await PostOkAsync(counter, counter.Next(Issue(EdgeBench.NewUid(), null, null, "CIVIL")));

        foreach (var table in new[] { "Sales", "SaleBatches", "SaleAnomalies", "CardHolders" })
        {
            var update = await SqlFailsAsync(_factory.RuntimeConnectionString, $"UPDATE \"{table}\" SET \"OrganizationId\" = \"OrganizationId\"");
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, update.SqlState);
            var delete = await SqlFailsAsync(_factory.RuntimeConnectionString, $"DELETE FROM \"{table}\"");
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, delete.SqlState);
            var ownerUpdate = await SqlFailsAsync(_factory.MigrationConnectionString, $"UPDATE \"{table}\" SET \"OrganizationId\" = \"OrganizationId\"");
            Assert.Contains("append-only", ownerUpdate.MessageText, StringComparison.Ordinal);
            var ownerTruncate = await SqlFailsAsync(_factory.MigrationConnectionString, $"TRUNCATE \"{table}\" CASCADE");
            Assert.Contains("append-only", ownerTruncate.MessageText, StringComparison.Ordinal);
        }

        // Un guichet ne redevient pas une borne : le type et la clé du journal sont des colonnes d'identité.
        var retype = await SqlFailsAsync(_factory.MigrationConnectionString,
            $"UPDATE \"Terminals\" SET \"EquipmentType\" = 'TERMINAL', \"JournalPublicKey\" = NULL WHERE \"Code\" = '{counter.Code}'");
        Assert.Contains("immutable", retype.MessageText, StringComparison.Ordinal);
        var badType = await SqlFailsAsync(_factory.MigrationConnectionString,
            "INSERT INTO \"SaleAnomalies\" (\"OrganizationId\", \"CounterId\", \"Type\", \"DetectedAt\") SELECT 1, \"Id\", 'NOPE', now() FROM \"Terminals\" LIMIT 1");
        Assert.Equal(PostgresErrorCodes.CheckViolation, badType.SqlState);
    }

    // ---------------------------------------------------------------- journaux applicatifs

    [Fact]
    public async Task Sale14_ApplicationLogs_NeverContainPersonalValues_TheCardUid_OrTheSignedLine()
    {
        var org = await SalesOrganizationAsync();
        const string LastName = "Mabroukiqq";
        const string FirstName = "Ines";
        const string BirthDate = "2009-09-09";
        const string Reference = "REF-MABROUKIQQ";
        var holder = await NewHolderAsync(org, LastName, FirstName + "qq", BirthDate);
        var proof = await NewProofAsync(org, holder, reference: Reference);
        var counter = await EnrollCounterAsync(org);
        var uid = EdgeBench.NewUid();
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        // Parcours qui passe par chaque branche journalisée : enregistrement, anomalie, rejeu, conflit, refus.
        var issue = counter.Next(Issue(uid, holder, proof));
        var subscription = counter.Next(Subscription(uid, holder, amount: 1), cardCounter: 1);
        var results = await PostOkAsync(counter, issue, subscription);
        Assert.Equal([SaleResults.Recorded, SaleResults.Anomaly], results.Select(Result));
        Assert.Equal(SaleResults.Duplicate, Result((await PostOkAsync(counter, issue))[0]));
        var rewritten = Issue(uid, holder, proof) with { CounterCode = counter.Code, SaleNumber = 1, PreviousHash = SaleJournalFormat.GenesisHash, AmountMillimes = 7 };
        Assert.Equal(SaleResults.Conflict, Result((await PostOkAsync(counter, counter.Sign(rewritten)))[0]));
        var third = Subscription(uid, holder, index: 1) with { CounterCode = counter.Code, SaleNumber = 3, PreviousHash = counter.PreviousHash };
        var forged = CounterJournal.ToDto(CounterJournal.Sealed(third, 2), SaleJournalFormat.Sign(stranger, SaleJournalFormat.Canonical(CounterJournal.Sealed(third, 2))));
        Assert.Equal(SaleResults.Invalid, Result((await PostOkAsync(counter, forged))[0]));
        using (var link = await AdminAsync(HttpMethod.Get, $"/api/cards/{uid}/holder"))
            Assert.Equal(HttpStatusCode.OK, link.StatusCode);

        Assert.NotEmpty(_logs.Messages);
        Assert.Contains(_logs.Messages, m => m.Text.Contains("sale number conflict", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(_logs.Messages, m => m.Category.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal) && m.Level < LogLevel.Warning);
        var signature = (string)issue["signature"]!;
        var secrets = new Dictionary<string, string>
        {
            ["lastName"] = LastName, ["firstName"] = FirstName + "qq", ["birthDate"] = BirthDate, ["documentReference"] = Reference,
            ["cardUid"] = uid, ["signature"] = signature, ["lineHash"] = counter.PreviousHash,
        };
        foreach (var (name, value) in secrets)
        {
            // Sans exception : le framework web ne journalise plus le chemin des requêtes (filtre Warning), et l'UID que
            // portent les routes /api/cards/{uid}… n'apparaît donc dans aucun journal.
            var leak = _logs.Messages.FirstOrDefault(m => m.Text.Contains(value, StringComparison.OrdinalIgnoreCase));
            Assert.True(leak is null, $"{name} found in an application log ({leak?.Category}): {leak?.Text}");
        }
    }

    private sealed record LogLine(string Category, LogLevel Level, string Text);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogLine> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(CapturingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                owner.Messages.Enqueue(new LogLine(category, logLevel, formatter(state, exception) + (exception is null ? "" : " " + exception)));
        }
    }
}
