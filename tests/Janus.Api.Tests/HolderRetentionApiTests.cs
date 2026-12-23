using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Janus.Api.Features.Holders;
using Janus.CardSecurity;
using Janus.Domain.Cards;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Domain.Terminals;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.2c — Conservation des porteurs (ADR-010 §2.5 ; décisions G9 et G10, plan P1 à P8) : fin du but, purge exactement
/// après la durée de conservation, effacement manuel refusé tant qu'un contrat est en cours, purge qui attend une vente
/// en cours (clé étrangère Sales → Holders) et vente qui attend une purge (verrou explicite), lots bornés, idempotence,
/// aperçu sans nom, métrique, journaux sans valeur personnelle. Chaque test a sa propre organisation et purge seulement
/// celle-ci : la base de test est partagée.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class HolderRetentionApiTests : IAsyncLifetime
{
    private const string BatchUrl = "/api/counters/me/sale-batches";
    private const string LastName = "Retentionxyz";
    private static readonly ServiceDayClock Clock = ServiceDayClock.Default();
    private static readonly EndOfYear SchoolEnd = new(6, 30);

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

    // ---------------------------------------------------------------- outils

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private DateTimeOffset Now => DateTimeOffset.FromUnixTimeMilliseconds(_factory.SimulatedTime.GetUtcNow().ToUnixTimeMilliseconds());

    private DateOnly Today => Clock.ServiceDayOf(_factory.SimulatedTime.GetUtcNow());

    /// <summary>Place l'horloge simulée à 9 h la journée <paramref name="day"/>.</summary>
    private void SetDay(DateOnly day) => _factory.SimulatedTime.SetUtcNow(Clock.StartOf(day).AddHours(9).ToUniversalTime());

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

    private async Task CreatedAsync(string url, object body)
    {
        using var resp = await AdminAsync(HttpMethod.Post, url, body);
        Assert.True(resp.StatusCode == HttpStatusCode.Created, $"{url}: {(int)resp.StatusCode} {await resp.Content.ReadAsStringAsync()}");
    }

    /// <summary>
    /// Organisation propre au test : profils SCOLAIRE (fin 30/06), GRAT et CIVIL, produit RESEAU-30 et grille v1, en vigueur
    /// demain ; l'horloge passe à demain 9 h.
    /// </summary>
    private async Task<string> OrganizationAsync()
    {
        var org = "RET-" + Suffix();
        await CreatedAsync("/api/organizations", new { code = org, name = "Conservation " + org });
        var tomorrow = Iso(Today.AddDays(1));
        foreach (var (code, nature, endOfYear) in new[] { ("SCOLAIRE", "SCHOOL", (string?)"06-30"), ("GRAT", "FREE", null), ("CIVIL", "CIVIL", null) })
            await CreatedAsync($"/api/organizations/{org}/profiles", new { code, nature, name = "Profil " + code, endOfYear, effectiveFrom = tomorrow, reason = "Ouverture" });
        await CreatedAsync($"/api/organizations/{org}/products", new { code = "RESEAU-30", name = "Réseau 30 jours", durationDays = 30, wholeNetwork = true, reason = "Lancement" });
        await CreatedAsync($"/api/organizations/{org}/price-grids", new
        {
            baseVersion = 0, effectiveFrom = tomorrow, newCardFeeMillimes = 5_000, reason = "Tarifs",
            prices = new[]
            {
                new { productCode = "RESEAU-30", profileCode = "CIVIL", priceMillimes = 60_000 },
                new { productCode = "RESEAU-30", profileCode = "SCOLAIRE", priceMillimes = 25_000 },
                new { productCode = "RESEAU-30", profileCode = "GRAT", priceMillimes = 0 },
            },
        });
        SetDay(Today.AddDays(1));
        return org;
    }

    private async Task<int> OrganizationIdAsync(string org)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Organizations.Where(o => o.Code == org).Select(o => o.Id).SingleAsync();
    }

    private async Task<long> NewHolderAsync(string org)
    {
        using var resp = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders",
            new { requestId = Guid.NewGuid(), lastName = LastName, firstName = "Amira", birthDate = "2010-05-04" });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await JsonAsync(resp)).GetProperty("id").GetInt64();
    }

    private async Task<long> NewProofAsync(string org, long holderId, string profileCode = "SCOLAIRE", DateOnly? validUntil = null)
    {
        using var resp = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{holderId}/proofs",
            new { requestId = Guid.NewGuid(), profileCode, documentReference = "CERT-" + Suffix(), validUntil });
        Assert.True(resp.StatusCode == HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await JsonAsync(resp)).GetProperty("id").GetInt64();
    }

    private async Task<JsonElement> HolderAsync(string org, long holderId)
    {
        using var resp = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/{holderId}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return await JsonAsync(resp);
    }

    private async Task<DateOnly> RetentionEndsOnAsync(string org, long holderId) =>
        DateOnly.ParseExact((await HolderAsync(org, holderId)).GetProperty("retentionEndsOn").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task<bool> ErasedAsync(string org, long holderId) => (await HolderAsync(org, holderId)).GetProperty("erased").GetBoolean();

    private Task<HttpResponseMessage> EraseAsync(string org, long holderId, string reasonCode = HolderReasonCodes.HolderRequest) =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{holderId}/erasure", new { reasonCode });

    private async Task<HolderPurgeReport> PurgeAsync(string org) =>
        await _app.Services.GetRequiredService<HolderRetentionService>().PurgeDueAsync(await OrganizationIdAsync(org), CancellationToken.None);

    private async Task<JsonElement> PreviewAsync(string org)
    {
        using var resp = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/purge-preview");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return await JsonAsync(resp);
    }

    private static long[] Ids(JsonElement preview) => [.. preview.GetProperty("holderIds").EnumerateArray().Select(i => i.GetInt64())];

    private async Task<CounterJournal> EnrollCounterAsync(string org)
    {
        var code = "GUICHET-" + Suffix();
        var counter = new CounterJournal(code, ECDsa.Create(ECCurve.NamedCurves.nistP256));
        _counters.Add(counter);
        using var resp = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/terminals",
            new { code, label = "Guichet " + code, type = EquipmentTypes.Counter, journalPublicKey = SaleJournalKeys.Export(counter.Key) });
        Assert.True(resp.StatusCode == HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        counter.Token = (await JsonAsync(resp)).GetProperty("token").GetString()!;
        return counter;
    }

    private async Task<JsonElement[]> PostOkAsync(string counterToken, params object[] sales)
    {
        using var resp = await SendAsync(HttpMethod.Post, BatchUrl, counterToken, new { batchId = Guid.NewGuid(), sales });
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.OK, $"{(int)resp.StatusCode}: {text}");
        using var doc = JsonDocument.Parse(text);
        return [.. doc.RootElement.Clone().GetProperty("results").EnumerateArray()];
    }

    private static string Result(JsonElement result) => result.GetProperty("result").GetString()!;

    private static string[] Anomalies(JsonElement result) => [.. result.GetProperty("anomalies").EnumerateArray().Select(a => a.GetString()!)];

    private DateOnly SchoolProfileEnd => ProfileEndRule.EndOfYearAfter(Today, SchoolEnd);

    private SaleJournalLine Issue(string uid, long? holderId, long? proofId, string? replacedUid = null) => new()
    {
        CounterCode = "", SaleNumber = 1, PreviousHash = "", SoldAt = Now, Type = SaleTypes.CardIssue, CardUid = uid,
        HolderId = holderId, ProofId = proofId, ProfileCode = "SCOLAIRE", ProfileLastServiceDay = SchoolProfileEnd,
        CardLastServiceDay = Today.AddYears(5), ReplacedCardUid = replacedUid, AmountMillimes = 0,
    };

    private SaleJournalLine Subscription(string uid, long holderId)
    {
        var last = Today.AddDays(29);
        if (SchoolProfileEnd < last)
            last = SchoolProfileEnd;
        return new()
        {
            CounterCode = "", SaleNumber = 1, PreviousHash = "", SoldAt = Now, Type = SaleTypes.Subscription, CardUid = uid,
            HolderId = holderId, ProfileCode = "SCOLAIRE", ProfileLastServiceDay = SchoolProfileEnd, ProductCode = "RESEAU-30",
            ContractIndex = 0, FirstServiceDay = Today, LastServiceDay = last, AmountMillimes = 25_000, GridVersion = 1,
        };
    }

    /// <summary>Carte émise au porteur avec un abonnement de 30 journées : retourne l'UID et la dernière journée du contrat.</summary>
    private async Task<(string Uid, DateOnly ContractLast, long SubscriptionNumber)> SubscribedCardAsync(CounterJournal counter, long holderId, long proofId)
    {
        var uid = EdgeBench.NewUid();
        var subscription = Subscription(uid, holderId);
        var results = await PostOkAsync(counter.Token, counter.Next(Issue(uid, holderId, proofId)), counter.Next(subscription, cardCounter: 1));
        Assert.All(results, r => Assert.Equal(SaleResults.Recorded, Result(r)));
        return (uid, subscription.LastServiceDay!.Value, counter.NextNumber - 1);
    }

    // SQL de test écrit dans ce fichier, à partir de constantes et d'identifiants renvoyés par l'API : aucune entrée externe.
#pragma warning disable CA2100
    private static async Task<long> CountAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }
#pragma warning restore CA2100

    // ---------------------------------------------------------------- fin du but et échéance (P1, P2, P3)

    [Fact]
    public async Task Rtn01_AHolderNeverLinked_IsKeptExactlyRetentionDays_ThenPurgedBySystem_WithAnAuditWithoutValues()
    {
        var org = await OrganizationAsync();
        var created = Today;
        var holder = await NewHolderAsync(org);
        Assert.Equal(created.AddDays(365), await RetentionEndsOnAsync(org, holder));

        // Dernière journée de conservation : gardé, et l'aperçu n'annonce rien.
        SetDay(created.AddDays(365));
        Assert.Empty(Ids(await PreviewAsync(org)));
        Assert.Equal(new HolderPurgeReport(0, 0, 0), await PurgeAsync(org));
        Assert.False(await ErasedAsync(org, holder));

        // Le lendemain : annoncé par l'aperçu, puis purgé.
        SetDay(created.AddDays(366));
        var preview = await PreviewAsync(org);
        Assert.Equal([holder], Ids(preview));
        Assert.Equal(1, preview.GetProperty("dueCount").GetInt32());
        Assert.Equal(365, preview.GetProperty("retentionDays").GetInt32());
        Assert.Equal(Iso(created.AddDays(1)), preview.GetProperty("endOfPurposeBefore").GetString());
        Assert.Equal(new HolderPurgeReport(1, 0, 0), await PurgeAsync(org));

        var after = await HolderAsync(org, holder);
        Assert.True(after.GetProperty("erased").GetBoolean());
        Assert.Equal(JsonValueKind.Null, after.GetProperty("lastName").ValueKind);
        Assert.Equal(JsonValueKind.Null, after.GetProperty("retentionEndsOn").ValueKind);
        await using var db = _factory.CreateDbContext();
        var stored = await db.Holders.AsNoTracking().SingleAsync(h => h.Id == holder);
        Assert.Equal(HolderRetention.SystemActor, stored.ErasedBy);
        var audit = await db.HolderAuditLogs.AsNoTracking().Where(a => a.HolderId == holder).OrderBy(a => a.Id).LastAsync();
        Assert.Equal((HolderAuditActions.Erased, HolderReasonCodes.PurposeEnded, "lastName,firstName,birthDate", HolderRetention.SystemActor),
            (audit.Action, audit.ReasonCode, audit.ChangedFields, audit.CreatedBy));

        // Rejeu : sans effet (idempotent), aucun second audit.
        Assert.Equal(new HolderPurgeReport(0, 0, 0), await PurgeAsync(org));
        Assert.Equal(1, await db.HolderAuditLogs.CountAsync(a => a.HolderId == holder && a.Action == HolderAuditActions.Erased));
        Assert.Empty(Ids(await PreviewAsync(org)));
    }

    [Fact]
    public async Task Rtn02_AProofExtendsThePurpose_UntilItsEnd_OrUntilItsWithdrawalDay()
    {
        var org = await OrganizationAsync();
        var holderKept = await NewHolderAsync(org);
        var holderWithdrawn = await NewHolderAsync(org);
        var documentEnd = Today.AddDays(100);
        await NewProofAsync(org, holderKept, "GRAT", documentEnd);
        var withdrawnProof = await NewProofAsync(org, holderWithdrawn, "GRAT", documentEnd);
        Assert.Equal(documentEnd.AddDays(365), await RetentionEndsOnAsync(org, holderKept));

        // Retrait 10 journées plus tard, avant la fin du document : la fin du but recule à la journée du retrait.
        var withdrawalDay = Today.AddDays(10);
        SetDay(withdrawalDay);
        using (var withdrawal = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{holderWithdrawn}/proofs/{withdrawnProof}/withdrawal",
                   new { reasonCode = HolderReasonCodes.DocumentInvalid }))
            Assert.Equal(HttpStatusCode.Created, withdrawal.StatusCode);
        Assert.Equal(withdrawalDay.AddDays(365), await RetentionEndsOnAsync(org, holderWithdrawn));

        SetDay(withdrawalDay.AddDays(365));
        Assert.Equal(new HolderPurgeReport(0, 0, 0), await PurgeAsync(org));
        SetDay(withdrawalDay.AddDays(366));
        Assert.Equal(new HolderPurgeReport(1, 0, 0), await PurgeAsync(org));
        Assert.True(await ErasedAsync(org, holderWithdrawn));
        Assert.False(await ErasedAsync(org, holderKept));

        // Le justificatif effacé garde son profil, sans référence ni émetteur.
        var proofs = (await HolderAsync(org, holderWithdrawn)).GetProperty("proofs");
        Assert.Equal(JsonValueKind.Null, proofs[0].GetProperty("documentReference").ValueKind);
        Assert.Equal("GRAT", proofs[0].GetProperty("profileCode").GetString());

        SetDay(documentEnd.AddDays(365));
        Assert.Equal(new HolderPurgeReport(0, 0, 0), await PurgeAsync(org));
        SetDay(documentEnd.AddDays(366));
        Assert.Equal(new HolderPurgeReport(1, 0, 0), await PurgeAsync(org));
        Assert.True(await ErasedAsync(org, holderKept));
    }

    [Fact]
    public async Task Rtn03_TheProfileEndAndTheContract_ExtendThePurpose_NotTheFiveYearCardEnd_AndThePurgeKeepsTheLinkAndTheSales()
    {
        var org = await OrganizationAsync();
        var holder = await NewHolderAsync(org);
        var proof = await NewProofAsync(org, holder);
        var counter = await EnrollCounterAsync(org);
        var (uid, contractLast, _) = await SubscribedCardAsync(counter, holder, proof);
        var profileEnd = SchoolProfileEnd;
        Assert.True(profileEnd > contractLast);

        // Fin du but : la fin du profil (et du justificatif scolaire), pas la fin de vie de la carte dans 5 ans.
        Assert.Equal(profileEnd.AddDays(365), await RetentionEndsOnAsync(org, holder));
        SetDay(profileEnd.AddDays(365));
        Assert.Equal(new HolderPurgeReport(0, 0, 0), await PurgeAsync(org));
        SetDay(profileEnd.AddDays(366));
        Assert.Equal(new HolderPurgeReport(1, 0, 0), await PurgeAsync(org));

        // P4 : le lien ne relie plus la carte qu'à un identifiant anonyme ; les ventes sont intactes.
        await using var db = _factory.CreateDbContext();
        var cardId = await db.Cards.Where(c => c.Uid == uid).Select(c => c.Id).SingleAsync();
        Assert.Equal(holder, await db.CardHolders.Where(l => l.CardId == cardId).Select(l => l.HolderId).SingleAsync());
        Assert.Equal(2, await db.Sales.CountAsync(s => s.CardId == cardId && s.HolderId == holder));
        Assert.True((await db.Holders.AsNoTracking().SingleAsync(h => h.Id == holder)).IsErased);
        var audit = await db.HolderAuditLogs.AsNoTracking().Where(a => a.HolderId == holder && a.Action == HolderAuditActions.Erased).SingleAsync();
        Assert.Equal("lastName,firstName,birthDate,documentReference,issuer", audit.ChangedFields);
    }

    [Fact]
    public async Task Rtn12_ACivilHoldersContractAlone_SetsThePurpose_ThePreviewAndThePurgeAgreeOnTheExactDay()
    {
        var org = await OrganizationAsync();
        var holder = await NewHolderAsync(org);
        var counter = await EnrollCounterAsync(org);
        var uid = EdgeBench.NewUid();
        var issue = Issue(uid, holder, null) with { ProfileCode = "CIVIL", ProfileLastServiceDay = null };
        var contractLast = Today.AddDays(29);
        var subscription = Subscription(uid, holder) with
        {
            ProfileCode = "CIVIL",
            ProfileLastServiceDay = null,
            LastServiceDay = contractLast,
            AmountMillimes = 60_000,
        };
        var results = await PostOkAsync(counter.Token, counter.Next(issue), counter.Next(subscription, cardCounter: 1));
        Assert.All(results, r => Assert.Equal(SaleResults.Recorded, Result(r)));
        Assert.Equal(contractLast.AddDays(365), await RetentionEndsOnAsync(org, holder));

        // Sans justificatif, seule la vente fixe la fin du but : la présélection SQL et la règle tombent le même jour.
        SetDay(contractLast.AddDays(365));
        Assert.Empty(Ids(await PreviewAsync(org)));
        Assert.Equal(new HolderPurgeReport(0, 0, 0), await PurgeAsync(org));
        SetDay(contractLast.AddDays(366));
        Assert.Equal([holder], Ids(await PreviewAsync(org)));
        Assert.Equal(new HolderPurgeReport(1, 0, 0), await PurgeAsync(org));
    }

    // ---------------------------------------------------------------- effacement manuel (P5, G9)

    [Fact]
    public async Task Rtn04_ErasureIsRefused_WhileALinkedCardHasARunningContract_WhateverTheReason_ThenAllowedAfterItsLastDay()
    {
        var org = await OrganizationAsync();
        var holder = await NewHolderAsync(org);
        var proof = await NewProofAsync(org, holder);
        var counter = await EnrollCounterAsync(org);
        var (_, contractLast, _) = await SubscribedCardAsync(counter, holder, proof);

        foreach (var reason in new[] { HolderReasonCodes.HolderRequest, HolderReasonCodes.DataEntryError, HolderReasonCodes.FraudSuspected })
        {
            using var refused = await EraseAsync(org, holder, reason);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var body = await JsonAsync(refused);
            Assert.Equal("holder_has_running_contracts", body.GetProperty("error").GetString());
            Assert.Equal(1, body.GetProperty("runningContracts").GetInt32());
            Assert.Equal(Iso(contractLast), body.GetProperty("lastServiceDay").GetString());
            Assert.DoesNotContain(LastName, body.ToString(), StringComparison.Ordinal);
        }
        Assert.False(await ErasedAsync(org, holder));

        // Dernière journée du contrat : toujours en cours ; le lendemain, l'effacement est accepté.
        SetDay(contractLast);
        using (var stillRunning = await EraseAsync(org, holder))
            Assert.Equal(HttpStatusCode.Conflict, stillRunning.StatusCode);
        SetDay(contractLast.AddDays(1));
        using (var erased = await EraseAsync(org, holder))
            Assert.Equal(HttpStatusCode.OK, erased.StatusCode);
        Assert.True(await ErasedAsync(org, holder));
    }

    [Fact]
    public async Task Rtn05_TheContractOfADeclaredCard_NoLongerBlocks_ButItsReconstitutionOnTheReplacementCard_Does()
    {
        var org = await OrganizationAsync();
        var counter = await EnrollCounterAsync(org);

        // Porteur A : carte déclarée perdue, sans remplacement : son contrat ne bloque plus l'effacement.
        var holderA = await NewHolderAsync(org);
        var (uidA, _, _) = await SubscribedCardAsync(counter, holderA, await NewProofAsync(org, holderA));
        using (var declared = await AdminAsync(HttpMethod.Post, $"/api/cards/{uidA}/loss-declarations", new { reason = CardLossReasons.Lost, requestId = Guid.NewGuid() }))
            Assert.Equal(HttpStatusCode.Created, declared.StatusCode);
        using (var erased = await EraseAsync(org, holderA))
            Assert.Equal(HttpStatusCode.OK, erased.StatusCode);

        // Porteur B : carte déclarée, remplacée, contrat reconstitué : la carte de remplacement (liée) bloque.
        var holderB = await NewHolderAsync(org);
        var proofB = await NewProofAsync(org, holderB);
        var (lostUid, contractLast, originalNumber) = await SubscribedCardAsync(counter, holderB, proofB);
        using (var declared = await AdminAsync(HttpMethod.Post, $"/api/cards/{lostUid}/loss-declarations", new { reason = CardLossReasons.Stolen, requestId = Guid.NewGuid() }))
            Assert.Equal(HttpStatusCode.Created, declared.StatusCode);
        SetDay(Today.AddDays(2));
        var newUid = EdgeBench.NewUid();
        var reconstitution = new SaleJournalLine
        {
            CounterCode = "", SaleNumber = 1, PreviousHash = "", SoldAt = Now, Type = SaleTypes.Reconstitution, CardUid = newUid,
            HolderId = holderB, ProfileCode = "SCOLAIRE", ProfileLastServiceDay = SchoolProfileEnd, ProductCode = "RESEAU-30", ContractIndex = 0, FirstServiceDay = Today, LastServiceDay = contractLast,
            OriginalSaleCounterCode = counter.Code, OriginalSaleNumber = originalNumber, AmountMillimes = 0,
        };
        var results = await PostOkAsync(counter.Token, counter.Next(Issue(newUid, holderB, proofB, lostUid)), counter.Next(reconstitution, cardCounter: 1));
        Assert.All(results, r => Assert.Equal(SaleResults.Recorded, Result(r)));

        using (var refused = await EraseAsync(org, holderB))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var body = await JsonAsync(refused);
            Assert.Equal(1, body.GetProperty("runningContracts").GetInt32()); // celui de la carte de remplacement seulement
            Assert.Equal(Iso(contractLast), body.GetProperty("lastServiceDay").GetString());
        }
    }

    // ---------------------------------------------------------------- concurrence (P7)

    [Fact]
    public async Task Rtn06_ThePurgeWaitsForASaleInProgressCitingTheHolder_ThenKeepsHim()
    {
        var org = await OrganizationAsync();
        var organizationId = await OrganizationIdAsync(org);
        var holder = await NewHolderAsync(org);
        var counter = await EnrollCounterAsync(org);
        int counterId;
        await using (var db = _factory.CreateDbContext())
            counterId = await db.Terminals.Where(t => t.Code == counter.Code).Select(t => t.Id).SingleAsync();
        var purgeDay = Today.AddDays(400);
        SetDay(purgeDay);
        Assert.Equal([holder], Ids(await PreviewAsync(org)));

        // Une vente citant le porteur, en cours d'enregistrement : son insertion tient le FOR KEY SHARE de la clé étrangère
        // composite FK_Sales_Holders_HolderId_OrganizationId jusqu'à son COMMIT.
        await using var conn = new NpgsqlConnection(_factory.RuntimeConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO "Sales" ("OrganizationId", "CounterId", "CounterCode", "BatchId", "SaleNumber", "Type", "SoldAt", "ServiceDay", "CardUid",
                "HolderId", "AmountMillimes", "CardSealStatus", "PreviousHash", "LineHash", "Line", "Signature", "ReceivedAt", "Result")
            VALUES (@org, @counter, @code, @batch, 1, 'NEW_CARD_FEE', @now, @day, @uid, @holder, 5000, 'ABSENT',
                repeat('0', 64), repeat('A', 64), 'concurrent sale', repeat('B', 128), @now, 'ANOMALY')
            """, conn, tx))
        {
            insert.Parameters.AddWithValue("org", organizationId);
            insert.Parameters.AddWithValue("counter", counterId);
            insert.Parameters.AddWithValue("code", counter.Code);
            insert.Parameters.AddWithValue("batch", Guid.NewGuid());
            insert.Parameters.AddWithValue("now", Now.UtcDateTime);
            insert.Parameters.AddWithValue("day", purgeDay);
            insert.Parameters.AddWithValue("uid", EdgeBench.NewUid());
            insert.Parameters.AddWithValue("holder", holder);
            Assert.Equal(1, await insert.ExecuteNonQueryAsync());
        }

        var purge = PurgeAsync(org);
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.False(purge.IsCompleted, "The purge must wait for the sale in progress (FOR UPDATE against FOR KEY SHARE).");
        await tx.CommitAsync();

        // Recalcul sous le verrou : la vente du jour repousse la fin du but, le porteur est gardé.
        Assert.Equal(new HolderPurgeReport(0, 1, 0), await purge);
        Assert.False(await ErasedAsync(org, holder));
        Assert.Equal(purgeDay.AddDays(365), await RetentionEndsOnAsync(org, holder));
    }

    [Fact]
    public async Task Rtn07_ASaleWaitsForAnErasureInProgress_ThenSeesTheHolderErased_AndRaisesTheMissingProof()
    {
        var org = await OrganizationAsync();
        var holder = await NewHolderAsync(org);
        var proof = await NewProofAsync(org, holder);
        var counter = await EnrollCounterAsync(org);

        // Un effacement (ou une purge) en cours tient le porteur en FOR UPDATE.
        await using var conn = new NpgsqlConnection(_factory.RuntimeConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var lockHolder = new NpgsqlCommand("SELECT 1 FROM \"Holders\" WHERE \"Id\" = @id FOR UPDATE", conn, tx))
        {
            lockHolder.Parameters.AddWithValue("id", holder);
            await lockHolder.ExecuteScalarAsync();
        }

        var uid = EdgeBench.NewUid();
        var sale = PostOkAsync(counter.Token, counter.Next(Issue(uid, holder, proof)));
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.False(sale.IsCompleted, "The sale must wait for the erasure in progress before reading the holder.");

        await using (var erase = new NpgsqlCommand(
            """
            UPDATE "Holders" SET "LastName" = NULL, "FirstName" = NULL, "BirthDate" = NULL, "ErasedAt" = now(), "ErasedBy" = 'SYSTEM',
                "IdentityRevision" = "IdentityRevision" + 1 WHERE "Id" = @id;
            UPDATE "HolderProofs" SET "DocumentReference" = NULL, "Issuer" = NULL WHERE "HolderId" = @id;
            """, conn, tx))
        {
            erase.Parameters.AddWithValue("id", holder);
            await erase.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();

        // La vente lit le porteur après le verrou : effacé, son justificatif ne justifie plus rien. Elle reste enregistrée.
        var result = (await sale).Single();
        Assert.Equal(SaleResults.Anomaly, Result(result));
        Assert.Contains(SaleAnomalyTypes.ProofMissing, Anomalies(result));
    }

    // ---------------------------------------------------------------- lots, aperçu, métrique, journaux (P6, P8)

    [Fact]
    public async Task Rtn08_APassPurgesAtMost200Holders_TheNextPassTakesTheRest()
    {
        var org = await OrganizationAsync();
        var created = Today;
        var holders = new List<long>();
        for (var i = 0; i < HolderRetention.MaxPurgesPerPass + 1; i++)
            holders.Add(await NewHolderAsync(org));
        SetDay(created.AddDays(366));

        var preview = await PreviewAsync(org);
        Assert.Equal(HolderRetention.MaxPurgesPerPass + 1, preview.GetProperty("dueCount").GetInt32());
        Assert.Equal(holders.Order().Take(HolderRetention.MaxPurgesPerPass), Ids(preview));

        Assert.Equal(new HolderPurgeReport(HolderRetention.MaxPurgesPerPass, 0, 0), await PurgeAsync(org));
        var rest = await PreviewAsync(org);
        Assert.Equal([holders.Max()], Ids(rest));
        Assert.Equal(new HolderPurgeReport(1, 0, 0), await PurgeAsync(org));
        Assert.Equal(0, (await PreviewAsync(org)).GetProperty("dueCount").GetInt32());
    }

    [Fact]
    public async Task Rtn09_ThePreviewIsAdminOnly_AndShowsIdentifiersNeverNames_TheMetricCounts_AndLogsHoldNoPersonalValue()
    {
        var org = await OrganizationAsync();
        var created = Today;
        var holder = await NewHolderAsync(org);
        await NewProofAsync(org, holder, "GRAT", Today);

        using (var terminal = await SendAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/purge-preview", JanusApiFactory.TerminalToken))
            Assert.Equal(HttpStatusCode.Forbidden, terminal.StatusCode);
        using (var anonymous = await SendAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/purge-preview", null))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using (var unknown = await AdminAsync(HttpMethod.Get, "/api/organizations/NOPE-" + Suffix() + "/holders/purge-preview"))
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        SetDay(created.AddDays(366));
        using (var resp = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/purge-preview"))
        {
            var text = await resp.Content.ReadAsStringAsync();
            Assert.Contains(holder.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal);
            Assert.DoesNotContain(LastName, text, StringComparison.Ordinal);
            Assert.DoesNotContain("Amira", text, StringComparison.Ordinal);
        }
        _logs.Messages.Clear();
        Assert.Equal(new HolderPurgeReport(1, 0, 0), await PurgeAsync(org));

        var purgeLogs = _logs.Messages.Where(m => m.Category.Contains("HolderRetention", StringComparison.Ordinal)).ToList();
        Assert.Contains(purgeLogs, m => m.Text.Contains("1 holder(s) purged", StringComparison.Ordinal));
        Assert.All(_logs.Messages, m =>
        {
            Assert.DoesNotContain(LastName, m.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Amira", m.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("2010-05-04", m.Text, StringComparison.Ordinal);
        });

        using var metrics = await AdminAsync(HttpMethod.Get, "/metrics");
        var raw = await metrics.Content.ReadAsStringAsync();
        var line = raw.Split('\n').Single(l => l.StartsWith("janus_holders_purged_total", StringComparison.Ordinal));
        Assert.DoesNotContain("holder", line[..line.LastIndexOf(' ')].Replace("janus_holders_purged_total", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rtn10_TheDailyTask_RunsAPassAtStartup_WhenEnabled()
    {
        _logs.Messages.Clear();
        await using var enabled = _factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Holders:PurgeIntervalHours"] = "24" }));
            b.ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Information).AddProvider(_logs));
        });
        using var client = enabled.CreateClient();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!_logs.Messages.Any(m => m.Text.StartsWith("Holder retention purge:", StringComparison.Ordinal)) && DateTime.UtcNow < deadline)
            await Task.Delay(100);
        Assert.Contains(_logs.Messages, m => m.Text.StartsWith("Holder retention purge:", StringComparison.Ordinal));
        Assert.DoesNotContain(_logs.Messages, m => m.Text.Contains("Holder retention purge disabled", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rtn11_ThePurgeChangesNoPrivilege_AndTheRuntimeRoleStillCannotDeleteAHolderOrALink()
    {
        var org = await OrganizationAsync();
        var holder = await NewHolderAsync(org);
        SetDay(Today.AddDays(366));
        Assert.Equal(new HolderPurgeReport(1, 0, 0), await PurgeAsync(org));

        // Ajout seul (P4) : ni DELETE sur Holders ni sur CardHolders pour janus_runtime.
        foreach (var table in new[] { "Holders", "CardHolders", "HolderAuditLogs" })
            Assert.Equal(0, await CountAsync(_factory.RuntimeConnectionString,
                $"SELECT count(*) FROM information_schema.role_table_grants WHERE grantee = current_user AND table_name = '{table}' AND privilege_type IN ('DELETE', 'TRUNCATE', 'UPDATE')"));
        Assert.Equal(1, await CountAsync(_factory.RuntimeConnectionString,
            $"SELECT count(*) FROM \"Holders\" WHERE \"Id\" = {holder} AND \"ErasedBy\" = 'SYSTEM' AND \"LastName\" IS NULL"));
    }

    // ---------------------------------------------------------------- guichet simulé

    /// <summary>Le guichet simulé : sa clé de signature, son numéro suivant et l'empreinte de sa dernière ligne.</summary>
    private sealed class CounterJournal(string code, ECDsa key) : IDisposable
    {
        public string Code { get; } = code;
        public string Token { get; set; } = "";
        public ECDsa Key { get; } = key;
        public long NextNumber { get; set; } = 1;
        public string PreviousHash { get; set; } = SaleJournalFormat.GenesisHash;

        public void Dispose() => Key.Dispose();

        public Dictionary<string, object?> Next(SaleJournalLine template, long? cardCounter = null)
        {
            var line = template with { CounterCode = Code, SaleNumber = NextNumber, PreviousHash = PreviousHash };
            if (SaleTypes.WritesCard(line.Type))
            {
                var keys = SimulationKeySet.Test;
                var write = new SealedCardWrite(line.SoldAt, line.CounterCode, cardCounter ?? 1, line.SaleNumber, line.ContractIndex);
                var seal = Convert.ToHexString(JanusCardSeals.ComputeCardWriteSeal(JanusCardKeys.DeriveCardKey(keys.MacMasterKey(), line.CardUid), line.CardUid, write));
                line = line with { CardCounter = cardCounter ?? 1, CardSeal = seal, KeyVersion = keys.KeyVersion };
            }
            var canonical = SaleJournalFormat.Canonical(line);
            NextNumber++;
            PreviousHash = SaleJournalFormat.Hash(canonical);
            var l = line;
            return new()
            {
                ["saleNumber"] = l.SaleNumber, ["previousHash"] = l.PreviousHash, ["soldAt"] = l.SoldAt, ["type"] = l.Type, ["cardUid"] = l.CardUid,
                ["holderId"] = l.HolderId, ["proofId"] = l.ProofId, ["profileCode"] = l.ProfileCode, ["profileLastServiceDay"] = l.ProfileLastServiceDay,
                ["cardLastServiceDay"] = l.CardLastServiceDay, ["productCode"] = l.ProductCode, ["contractIndex"] = l.ContractIndex,
                ["firstServiceDay"] = l.FirstServiceDay, ["lastServiceDay"] = l.LastServiceDay, ["originalSaleCounterCode"] = l.OriginalSaleCounterCode,
                ["originalSaleNumber"] = l.OriginalSaleNumber, ["replacedCardUid"] = l.ReplacedCardUid, ["amountMillimes"] = l.AmountMillimes,
                ["gridVersion"] = l.GridVersion, ["cardCounter"] = l.CardCounter, ["cardSeal"] = l.CardSeal, ["keyVersion"] = l.KeyVersion,
                ["signature"] = SaleJournalFormat.Sign(Key, canonical),
            };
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
                owner.Messages.Enqueue(new LogLine(category, logLevel, formatter(state, exception)));
        }
    }
}
