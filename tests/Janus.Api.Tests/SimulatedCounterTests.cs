using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Features.Cards;
using Janus.CardSecurity;
using Janus.Domain.Cards;
using Janus.Domain.EdgeSync;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Domain.Terminals;
using Janus.Edge.Counter;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.2b-1 — Le guichet simulé de <c>Janus.Edge.Core</c> contre la plateforme réelle (G15) : catalogue et réception des
/// lots par les routes du guichet, avec son jeton ; ventes enregistrées sans anomalie ; écriture carte dans la suite des
/// compteurs avec les passages d'une borne ; envoi différé, rejeu et numéro abandonné ; remplacement après perte ou vol.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class SimulatedCounterTests : IAsyncLifetime
{
    private static readonly ServiceDayClock Clock = ServiceDayClock.Default();

    private readonly JanusApiFactory _factory = new();
    private WebApplicationFactory<Program> _app = null!;
    private HttpClient _client = null!;
    private readonly List<IDisposable> _owned = [];

    public Task InitializeAsync()
    {
        _app = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimiting:AdminPermitLimit"] = "10000",
            ["RateLimiting:AnonymousPermitLimit"] = "10000",
            ["RateLimiting:CardsReadPermitLimit"] = "10000",
        })));
        _client = _app.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var owned in _owned)
            owned.Dispose();
        _client.Dispose();
        await _app.DisposeAsync();
        await _factory.DisposeAsync();
    }

    // ---------------------------------------------------------------- outils

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private DateOnly Today => Clock.ServiceDayOf(_factory.SimulatedTime.GetUtcNow());

    private async Task<HttpResponseMessage> AdminAsync(HttpMethod method, string url, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        return await _client.SendAsync(req);
    }

    private async Task<JsonElement> CreatedAsync(string url, object body)
    {
        using var resp = await AdminAsync(HttpMethod.Post, url, body);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.Created, $"{url}: {(int)resp.StatusCode} {text}");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// Organisation : profils SCOLAIRE (fin 30/06) et CIVIL, produit RESEAU-30, grille v1 (60 000 civil, 25 000 scolaire,
    /// carte neuve 5 000) en vigueur demain ; l'horloge passe à demain 9 h.
    /// </summary>
    private async Task<string> OrganizationAsync()
    {
        var org = "SIM-" + Suffix();
        await CreatedAsync("/api/organizations", new { code = org, name = "Guichet " + org });
        var tomorrow = Today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var (code, nature, endOfYear) in new[] { ("SCOLAIRE", "SCHOOL", (string?)"06-30"), ("CIVIL", "CIVIL", null) })
            await CreatedAsync($"/api/organizations/{org}/profiles", new { code, nature, name = "Profil " + code, endOfYear, effectiveFrom = tomorrow, reason = "Ouverture" });
        await CreatedAsync($"/api/organizations/{org}/products", new { code = "RESEAU-30", name = "Réseau 30 jours", durationDays = 30, wholeNetwork = true, reason = "Lancement" });
        await CreatedAsync($"/api/organizations/{org}/price-grids", new
        {
            baseVersion = 0, effectiveFrom = tomorrow, newCardFeeMillimes = 5_000, reason = "Tarifs",
            prices = new[]
            {
                new { productCode = "RESEAU-30", profileCode = "CIVIL", priceMillimes = 60_000 },
                new { productCode = "RESEAU-30", profileCode = "SCOLAIRE", priceMillimes = 25_000 },
            },
        });
        _factory.SimulatedTime.SetUtcNow(Clock.StartOf(Today.AddDays(1)).AddHours(9).ToUniversalTime());
        return org;
    }

    /// <summary>Guichet simulé enrôlé dans l'organisation, avec la clé publique de son SAM.</summary>
    private async Task<SimulatedCounter> CounterAsync(string org)
    {
        var sam = SoftwareCounterSam.CreateWithNewJournalKey(SimulationKeySet.Test);
        _owned.Add(sam);
        var code = "GUICHET-" + Suffix();
        var enrolled = await CreatedAsync($"/api/organizations/{org}/terminals",
            new { code, label = "Guichet " + code, type = EquipmentTypes.Counter, journalPublicKey = sam.JournalPublicKey });
        var platform = new SwitchablePlatform(new HttpCounterPlatform(_client, enrolled.GetProperty("token").GetString()!));
        return new SimulatedCounter(code, sam, platform, _factory.SimulatedTime);
    }

    private async Task<(string Code, string Token)> TerminalAsync(string org)
    {
        var code = "BORNE-" + Suffix();
        var body = await CreatedAsync($"/api/organizations/{org}/terminals", new { code, label = "Borne " + code });
        return (code, body.GetProperty("token").GetString()!);
    }

    private sealed class SimulatedCounter
    {
        public SimulatedCounter(string code, SoftwareCounterSam sam, SwitchablePlatform platform, TimeProvider time)
        {
            Code = code;
            Platform = platform;
            Service = new CounterSaleService(Reader, sam, Journal, Personalizer, time, Clock, code);
            Uploader = new CounterUploader(Journal, platform);
        }

        public string Code { get; }
        public SimulatedCardReader Reader { get; } = new();
        public InMemoryCounterJournal Journal { get; } = new();
        public SimulatedCardPersonalizer Personalizer { get; } = new(SimulationKeySet.Test);
        public SwitchablePlatform Platform { get; }
        public CounterSaleService Service { get; }
        public CounterUploader Uploader { get; }

        public VirtualDesfireCard Issue(CounterCatalog catalog, string uid, string profile = "CIVIL", CounterProof? proof = null, string? replaced = null)
        {
            var outcome = Service.IssueCard(new CardIssueRequest
            {
                CardUid = uid, ProfileCode = profile, CardLastServiceDay = new DateOnly(2031, 12, 31), Proof = proof, ReplacedCardUid = replaced,
            }, catalog);
            Assert.True(outcome.Succeeded, outcome.Refusal);
            return Personalizer.Issued[uid];
        }

        public CounterSaleOutcome Sell(VirtualDesfireCard card, CounterCatalog catalog, bool expectSuccess = true)
        {
            Reader.Present(card);
            try
            {
                var quote = Service.QuoteSubscription(new SubscriptionRequest("RESEAU-30"), catalog);
                Assert.True(quote.IsAllowed, quote.Refusal);
                var outcome = Service.SellSubscription(new SubscriptionRequest("RESEAU-30"), catalog, quote.AmountMillimes!.Value, quote.LastServiceDay!.Value);
                if (expectSuccess)
                    Assert.True(outcome.Succeeded, outcome.Refusal);
                return outcome;
            }
            finally
            {
                Reader.RemoveCard();
            }
        }
    }

    /// <summary>Plateforme réelle, avec une coupure réseau simulée.</summary>
    private sealed class SwitchablePlatform(ICounterPlatform inner) : ICounterPlatform
    {
        public bool Offline { get; set; }

        public Task<CounterCatalog> GetCatalogAsync(DateOnly? serviceDay, CancellationToken cancellationToken) =>
            Offline ? throw new CounterPlatformUnavailableException() : inner.GetCatalogAsync(serviceDay, cancellationToken);

        public Task<IReadOnlyList<CounterSaleResult>> SendSalesAsync(Guid batchId, IReadOnlyList<CounterJournalEntry> sales, CancellationToken cancellationToken) =>
            Offline ? throw new CounterPlatformUnavailableException() : inner.SendSalesAsync(batchId, sales, cancellationToken);

        public Task<CounterReplacementPlan?> GetReplacementPlanAsync(string cardUid, CancellationToken cancellationToken) =>
            Offline ? throw new CounterPlatformUnavailableException() : inner.GetReplacementPlanAsync(cardUid, cancellationToken);

        public Task<CounterCardStatus?> GetCardStatusAsync(string cardUid, CancellationToken cancellationToken) =>
            Offline ? throw new CounterPlatformUnavailableException() : inner.GetCardStatusAsync(cardUid, cancellationToken);
    }

    private async Task<List<Sale>> SalesOfAsync(string counterCode)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Sales.AsNoTracking().Where(s => s.CounterCode == counterCode).OrderBy(s => s.SaleNumber).ToListAsync();
    }

    private async Task<string[]> SaleAnomaliesOfAsync(string counterCode)
    {
        await using var db = _factory.CreateDbContext();
        var counterId = await db.Terminals.Where(t => t.Code == counterCode).Select(t => t.Id).SingleAsync();
        return await db.SaleAnomalies.AsNoTracking().Where(a => a.CounterId == counterId).Select(a => a.Type).ToArrayAsync();
    }

    // ---------------------------------------------------------------- tests

    [Fact]
    public async Task SimCtr01_TheSimulatedCounter_SellsThroughTheRealRoutes_AndItsWriteJoinsTheCardCounterSequence()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        Assert.Equal(Today, catalog.ServiceDay);
        Assert.Equal(1, catalog.Grid!.Version);

        var uid = EdgeBench.NewUid();
        var card = counter.Issue(catalog, uid);
        counter.Sell(card, catalog);
        var report = await counter.Uploader.SyncAsync();

        Assert.Equal(new CounterSyncReport(CounterSyncStatus.UpToDate, 2), report);
        var sales = await SalesOfAsync(counter.Code);
        Assert.Equal([SaleTypes.CardIssue, SaleTypes.Subscription], sales.Select(s => s.Type));
        Assert.All(sales, s => Assert.Equal(SaleResults.Recorded, s.Result));
        Assert.Equal(SaleCardSealStatuses.Valid, sales[1].CardSealStatus);
        Assert.Empty(await SaleAnomaliesOfAsync(counter.Code));

        // Passage à une borne de la même organisation : la vente (compteur 1) et le passage (compteur 2) forment une suite.
        var (terminalCode, terminalToken) = await TerminalAsync(org);
        var bench = new EdgeBench(terminalCode, _factory.SimulatedTime.GetUtcNow().AddMinutes(10));
        var passage = bench.Tap(card);
        Assert.Equal(new SaleReference(counter.Code, 2), passage.ContractSale);
        _factory.SimulatedTime.SetUtcNow(_factory.SimulatedTime.GetUtcNow().AddMinutes(15)); // lot reçu après le passage
        using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/terminals/me/validation-batches"))
        {
            req.Content = JsonContent.Create(EdgeBench.Batch([EdgeBench.ToEvent(passage)]));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", terminalToken);
            using var resp = await _client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        await using var db = _factory.CreateDbContext();
        var cardId = await db.Cards.Where(c => c.Uid == uid).Select(c => c.Id).SingleAsync();
        var settlements = await db.EdgeSettlements.Where(s => s.CardId == cardId).OrderBy(s => s.Counter).ToListAsync();
        Assert.Equal([1L, 2L], settlements.Select(s => s.Counter));
        Assert.All(settlements, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        Assert.Equal(sales[1].Id, settlements[0].SaleId);
        Assert.NotNull(settlements[1].EdgePassageId);
        Assert.Empty(await db.EdgeAnomalies.Where(a => a.CardUid == uid).Select(a => a.Type + ": " + a.Detail).ToListAsync());
        Assert.False(await db.WalletLedgerEntries.AnyAsync(e => e.CardId == cardId));
    }

    [Fact]
    public async Task SimCtr02_OfflineSales_AreSentLaterInOrder_AReplayIsADuplicate_AndAnAbandonedNumberLeavesNoGap()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        counter.Platform.Offline = true;

        var card = counter.Issue(catalog, EdgeBench.NewUid());
        card.TearOnNextCommit = true;
        Assert.Equal(CounterRefusals.CardWriteInterrupted, counter.Sell(card, catalog, expectSuccess: false).Refusal);
        counter.Service.AbandonPending();
        counter.Sell(card, catalog);
        counter.Sell(card, catalog);
        Assert.Equal(CounterSyncStatus.Offline, (await counter.Uploader.SyncAsync()).Status);
        Assert.Empty(await SalesOfAsync(counter.Code));

        counter.Platform.Offline = false;
        Assert.Equal(new CounterSyncReport(CounterSyncStatus.UpToDate, 3), await counter.Uploader.SyncAsync());

        // Rejeu des mêmes ventes dans un nouveau lot (réponse perdue) : déjà reçues, rien n'est enregistré deux fois.
        var confirmed = counter.Journal.Entries.Where(e => e.Status == CounterJournalStatus.Confirmed).ToList();
        var replay = await counter.Platform.SendSalesAsync(Guid.NewGuid(), confirmed, CancellationToken.None);
        Assert.All(replay, r => Assert.Equal(SaleResults.Duplicate, r.Result));

        var sales = await SalesOfAsync(counter.Code);
        Assert.Equal([1L, 2L, 3L], sales.Select(s => s.SaleNumber));
        Assert.All(sales, s => Assert.Equal(SaleResults.Recorded, s.Result));
        Assert.Equal(sales[1].LineHash, sales[2].PreviousHash);
        Assert.Empty(await SaleAnomaliesOfAsync(counter.Code)); // ni trou de numérotation ni chaîne rompue
    }

    private async Task PostPassagesAsync(string terminalToken, params EdgeJournalEntry[] passages)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/terminals/me/validation-batches");
        req.Content = JsonContent.Create(EdgeBench.Batch(passages.Select(p => (object)EdgeBench.ToEvent(p))));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", terminalToken);
        using var resp = await _client.SendAsync(req);
        Assert.True(resp.StatusCode == HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
    }

    private async Task DeclareAsync(string uid, string reason = "LOST")
    {
        using var resp = await AdminAsync(HttpMethod.Post, $"/api/cards/{uid}/loss-declarations", new { reason, requestId = Guid.NewGuid() });
        Assert.True(resp.StatusCode == HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
    }

    private async Task<string[]> EdgeAnomaliesOfAsync(string uid)
    {
        await using var db = _factory.CreateDbContext();
        return await db.EdgeAnomalies.AsNoTracking().Where(a => a.CardUid == uid).Select(a => a.Type).ToArrayAsync();
    }

    /// <summary>Porteur scolaire avec un justificatif, et la carte perdue émise puis vendue (vente 2) au guichet.</summary>
    private async Task<(long Holder, long Proof, VirtualDesfireCard Lost, SaleJournalLine Original)> LostSchoolCardAsync(string org, SimulatedCounter counter, CounterCatalog catalog)
    {
        var holder = (await CreatedAsync($"/api/organizations/{org}/holders",
            new { requestId = Guid.NewGuid(), lastName = "Ben Salah", firstName = "Amira", birthDate = "2010-05-04" })).GetProperty("id").GetInt64();
        var proof = (await CreatedAsync($"/api/organizations/{org}/holders/{holder}/proofs",
            new { requestId = Guid.NewGuid(), profileCode = "SCOLAIRE", documentReference = "CERT-" + Suffix() })).GetProperty("id").GetInt64();
        var lost = counter.Issue(catalog, EdgeBench.NewUid(), "SCOLAIRE", new CounterProof(holder, proof, null));
        var original = counter.Sell(lost, catalog).Entry!.Line;
        return (holder, proof, lost, original);
    }

    [Fact]
    public async Task SimCtr03_AReplacement_FromThePlatformPlan_IsRecordedWithoutAnomaly_TheHolderIsInherited_AndTheNewCardTravels()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var (holder, proof, lost, original) = await LostSchoolCardAsync(org, counter, catalog);
        Assert.Equal(25_000, original.AmountMillimes);
        await counter.Uploader.SyncAsync();
        Assert.Null(await counter.Platform.GetReplacementPlanAsync(lost.Uid, CancellationToken.None)); // pas encore déclarée

        await DeclareAsync(lost.Uid);
        _factory.SimulatedTime.SetUtcNow(_factory.SimulatedTime.GetUtcNow().AddDays(3));
        catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);

        // Le guichet lit le plan par sa route (vraie plateforme), émet la carte de remplacement, puis reconstitue et facture.
        var plan = await counter.Platform.GetReplacementPlanAsync(lost.Uid, CancellationToken.None);
        Assert.NotNull(plan);
        Assert.Equal(("SCOLAIRE", holder, proof), (plan.Profile!.ProfileCode, plan.Profile.HolderId, plan.Profile.ProofId));
        var contract = Assert.Single(plan.Contracts);
        Assert.Equal((new SaleReference(counter.Code, 2), original.FirstServiceDay!.Value, original.LastServiceDay!.Value), (contract.OriginalSale, contract.OriginalFirstServiceDay, contract.LastServiceDay));
        Assert.Equal((5_000, false, 0), (plan.NewCardFeeMillimes, plan.NewCardFeeCharged, plan.UnreceivedContracts));

        var newUid = EdgeBench.NewUid();
        var issue = counter.Service.IssueReplacementCard(plan, newUid, catalog);
        Assert.True(issue.Succeeded, issue.Refusal);
        var replacement = counter.Personalizer.Issued[newUid];
        counter.Reader.Present(replacement);
        var completion = counter.Service.CompleteReplacement(plan, catalog);
        counter.Reader.RemoveCard();
        Assert.All(completion, o => Assert.True(o.Succeeded, o.Refusal));
        Assert.Equal(new CounterSyncReport(CounterSyncStatus.UpToDate, 3), await counter.Uploader.SyncAsync());

        var sales = await SalesOfAsync(counter.Code);
        Assert.Equal([SaleTypes.CardIssue, SaleTypes.Subscription, SaleTypes.CardIssue, SaleTypes.Reconstitution, SaleTypes.NewCardFee],
            sales.Select(s => s.Type));
        Assert.Equal([1L, 2L, 3L, 4L, 5L], sales.Select(s => s.SaleNumber));
        Assert.All(sales, s => Assert.Equal(SaleResults.Recorded, s.Result));
        Assert.Empty(await SaleAnomaliesOfAsync(counter.Code));
        Assert.Equal(sales[1].Id, sales[3].OriginalSaleId);
        Assert.Equal(Today, sales[3].FirstServiceDay);
        Assert.Equal(5_000, sales[4].AmountMillimes);

        // Le plan relu indique la carte de remplacement, les frais facturés et plus aucun contrat à reconstituer.
        var after = await counter.Platform.GetReplacementPlanAsync(lost.Uid, CancellationToken.None);
        Assert.Equal((newUid, true, 0, 1), (after!.ReplacementCardUid, after.NewCardFeeCharged, after.Contracts.Count, 1));

        await using var db = _factory.CreateDbContext();
        var newCardId = await db.Cards.Where(c => c.Uid == newUid).Select(c => c.Id).SingleAsync();
        Assert.Equal(holder, await db.CardHolders.Where(l => l.CardId == newCardId).Select(l => l.HolderId).SingleAsync());

        // Bout en bout : la nouvelle carte passe à une borne ; la reconstitution (compteur 1) et le passage (2) se suivent.
        var (terminalCode, terminalToken) = await TerminalAsync(org);
        var bench = new EdgeBench(terminalCode, _factory.SimulatedTime.GetUtcNow().AddMinutes(10));
        var passage = bench.Tap(replacement);
        Assert.Equal(new SaleReference(counter.Code, 4), passage.ContractSale);
        _factory.SimulatedTime.SetUtcNow(_factory.SimulatedTime.GetUtcNow().AddMinutes(15));
        await PostPassagesAsync(terminalToken, passage);
        var settlements = await db.EdgeSettlements.AsNoTracking().Where(s => s.CardId == newCardId).OrderBy(s => s.Counter).ToListAsync();
        Assert.Equal([1L, 2L], settlements.Select(s => s.Counter));
        Assert.All(settlements, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        Assert.Empty(await EdgeAnomaliesOfAsync(newUid));
    }

    [Fact]
    public async Task SimCtr04_TheCounterPlan_LeavesOutASaleNotYetReceived_WarnsAboutIt_AndIncludesItOnceReceived()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var lost = counter.Issue(catalog, EdgeBench.NewUid());
        await counter.Uploader.SyncAsync();             // émission reçue : la carte est connue
        counter.Platform.Offline = true;
        counter.Sell(lost, catalog);                    // vente 2 pas encore envoyée

        // La carte passe à une borne : la plateforme voit le contrat de la vente 2 avant la vente elle-même.
        var (terminalCode, terminalToken) = await TerminalAsync(org);
        var bench = new EdgeBench(terminalCode, _factory.SimulatedTime.GetUtcNow().AddMinutes(10));
        var passage = bench.Tap(lost);
        _factory.SimulatedTime.SetUtcNow(_factory.SimulatedTime.GetUtcNow().AddMinutes(15));
        await PostPassagesAsync(terminalToken, passage);
        await DeclareAsync(lost.Uid, "STOLEN");

        counter.Platform.Offline = false;
        var before = await counter.Platform.GetReplacementPlanAsync(lost.Uid, CancellationToken.None);
        Assert.Empty(before!.Contracts);
        Assert.Equal(1, before.UnreceivedContracts);
        Assert.Equal("CIVIL", before.Profile!.ProfileCode);
        Assert.Null(before.Profile.HolderId);

        await counter.Uploader.SyncAsync();
        var after = await counter.Platform.GetReplacementPlanAsync(lost.Uid, CancellationToken.None);
        Assert.Equal(new SaleReference(counter.Code, 2), Assert.Single(after!.Contracts).OriginalSale);
        Assert.Equal(0, after.UnreceivedContracts);
    }

    [Fact]
    public async Task SimCtr05_ReplacementSales_WithoutDeclaration_TwiceRebuilt_OrOnAnotherCard_AreRecordedWithAnomalies()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var (holder, proof, lost, original) = await LostSchoolCardAsync(org, counter, catalog);
        var request = new ReconstitutionRequest(new SaleReference(counter.Code, original.SaleNumber), original.ProductCode!,
            original.ContractIndex!.Value, original.FirstServiceDay!.Value, original.LastServiceDay!.Value);

        await counter.Uploader.SyncAsync();

        // Carte de remplacement et frais sans déclaration (opposition seule) : vendus, mais signalés (H12).
        using (var revoke = await AdminAsync(HttpMethod.Put, $"/api/cards/{lost.Uid}", new { status = "Revoked", reason = "Opposition" }))
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        var first = counter.Issue(catalog, EdgeBench.NewUid(), "SCOLAIRE", new CounterProof(holder, proof, null), replaced: lost.Uid);
        counter.Reader.Present(first);
        Assert.True(counter.Service.Reconstitute(request, catalog).Succeeded);
        Assert.True(counter.Service.ChargeNewCardFee(first.Uid, lost.Uid, catalog).Succeeded);
        counter.Reader.RemoveCard();

        // Une carte émise sans remplacer la carte perdue reconstitue la même vente : déjà reconstituée et pas remplacée.
        var stranger = counter.Issue(catalog, EdgeBench.NewUid(), "SCOLAIRE", new CounterProof(holder, proof, null));
        counter.Reader.Present(stranger);
        Assert.True(counter.Service.Reconstitute(request, catalog).Succeeded);
        counter.Reader.RemoveCard();
        await counter.Uploader.SyncAsync();

        var sales = await SalesOfAsync(counter.Code);
        Assert.Equal([SaleResults.Recorded, SaleResults.Recorded, SaleResults.Anomaly, SaleResults.Recorded, SaleResults.Anomaly, SaleResults.Recorded, SaleResults.Anomaly],
            sales.Select(s => s.Result));
        string[] expected = [SaleAnomalyTypes.AlreadyReconstituted, SaleAnomalyTypes.FeeWithoutLoss, SaleAnomalyTypes.OriginalNotReplaced, SaleAnomalyTypes.ReplacementWithoutLoss];
        Assert.Equal(expected.Order(StringComparer.Ordinal), (await SaleAnomaliesOfAsync(counter.Code)).Order(StringComparer.Ordinal));
        // La première reconstitution, sur la carte qui remplace la carte perdue, n'est pas signalée.
        Assert.Equal(SaleResults.Recorded, sales[3].Result);
    }

    [Fact]
    public async Task SimCtr06_APassageAcceptedAfterTheDeclaration_IsFlaggedOpposed_ButNotOneAcceptedBefore()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var lost = counter.Issue(catalog, EdgeBench.NewUid());
        counter.Sell(lost, catalog);
        await counter.Uploader.SyncAsync();
        var (terminalCode, terminalToken) = await TerminalAsync(org);
        var bench = new EdgeBench(terminalCode, _factory.SimulatedTime.GetUtcNow().AddMinutes(10));

        var before = bench.Tap(lost);                                    // T + 10 min
        _factory.SimulatedTime.SetUtcNow(_factory.SimulatedTime.GetUtcNow().AddMinutes(20));
        await DeclareAsync(lost.Uid);                                     // T + 20 min
        await PostPassagesAsync(terminalToken, before);                   // reçu après la déclaration, mais passé avant
        Assert.DoesNotContain(EdgeAnomalyTypes.OpposedAtEventTime, await EdgeAnomaliesOfAsync(lost.Uid));

        bench.Clock.SetUtcNow(_factory.SimulatedTime.GetUtcNow().AddMinutes(30)); // borne sans la liste à jour
        var after = bench.Tap(lost);
        Assert.True(after.Decision == Domain.Validations.ValidationDecision.Accepted);
        _factory.SimulatedTime.SetUtcNow(_factory.SimulatedTime.GetUtcNow().AddMinutes(40));
        await PostPassagesAsync(terminalToken, after);
        Assert.Single(await EdgeAnomaliesOfAsync(lost.Uid), t => t == EdgeAnomalyTypes.OpposedAtEventTime);
    }

    // ---------------------------------------------------------------- carte bloquée (guichet guidé 1b-1)

    private async Task SetStatusAsync(string uid, string status)
    {
        using var resp = await AdminAsync(HttpMethod.Put, $"/api/cards/{uid}", new { status, reason = "Opposition de test" });
        Assert.True(resp.StatusCode == HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
    }

    private async Task<(string Type, string? Detail)[]> SaleAnomalyDetailsAsync(string counterCode)
    {
        await using var db = _factory.CreateDbContext();
        var counterId = await db.Terminals.Where(t => t.Code == counterCode).Select(t => t.Id).SingleAsync();
        return [.. (await db.SaleAnomalies.AsNoTracking().Where(a => a.CounterId == counterId).OrderBy(a => a.Id).Select(a => new { a.Type, a.Detail }).ToListAsync())
            .Select(a => (a.Type, a.Detail))];
    }

    private void Later(int minutes) => _factory.SimulatedTime.SetUtcNow(_factory.SimulatedTime.GetUtcNow().AddMinutes(minutes));

    private static CounterSaleOutcome Renew(SimulatedCounter counter, VirtualDesfireCard card, CounterCatalog catalog)
    {
        counter.Reader.Present(card);
        try
        {
            var outcome = counter.Service.RenewProfile(new ProfileRenewalRequest("CIVIL"), catalog);
            Assert.True(outcome.Succeeded, outcome.Refusal);
            return outcome;
        }
        finally
        {
            counter.Reader.RemoveCard();
        }
    }

    [Fact]
    public async Task SimCtr08_TheCardCheckRoute_GivesTheStateOfACardOfItsOrganizationOnly()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var usable = counter.Issue(catalog, EdgeBench.NewUid());
        var opposed = counter.Issue(catalog, EdgeBench.NewUid());
        var lost = counter.Issue(catalog, EdgeBench.NewUid());
        var stolen = counter.Issue(catalog, EdgeBench.NewUid());
        await counter.Uploader.SyncAsync();
        var unsent = counter.Issue(catalog, EdgeBench.NewUid());

        await SetStatusAsync(opposed.Uid, "Revoked");
        await DeclareAsync(lost.Uid);
        await SetStatusAsync(stolen.Uid, "Revoked");
        await DeclareAsync(stolen.Uid, "STOLEN");
        async Task<string?> State(VirtualDesfireCard card) => (await counter.Platform.GetCardStatusAsync(card.Uid, CancellationToken.None))?.State;
        Assert.Equal(CardBlockStates.Usable, await State(usable));
        Assert.Equal(CardBlockStates.Blocked, await State(opposed));
        Assert.Equal(CardBlockStates.Lost, await State(lost));
        Assert.Equal(CardBlockStates.Stolen, await State(stolen));
        Assert.Null(await State(unsent)); // émise ici, pas encore envoyée : inconnue, la vente reste permise
        await SetStatusAsync(opposed.Uid, "Active");
        Assert.Equal(CardBlockStates.Usable, await State(opposed));

        // Autre organisation : 404, sans révéler l'existence de la carte. Borne et administrateur : 403. UID invalide : 400.
        var foreign = await CounterAsync(await OrganizationAsync());
        Assert.Null(await foreign.Platform.GetCardStatusAsync(lost.Uid, CancellationToken.None));
        var (_, terminalToken) = await TerminalAsync(org);
        foreach (var (token, body, expected) in new[]
        {
            (terminalToken, (object)new { cardUid = lost.Uid }, HttpStatusCode.Forbidden),
            (JanusApiFactory.AdminToken, new { cardUid = lost.Uid }, HttpStatusCode.Forbidden),
        })
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/counters/me/card-checks") { Content = JsonContent.Create(body) };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await _client.SendAsync(req);
            Assert.Equal(expected, resp.StatusCode);
        }
        await Assert.ThrowsAsync<CounterPlatformException>(() => counter.Platform.GetCardStatusAsync("-BAD UID", CancellationToken.None));

        // Hors réseau : l'état n'est pas lu, la vente reste permise.
        counter.Platform.Offline = true;
        Assert.Equal(new CounterCardCheck(null, false), await CounterCardGuard.CheckAsync(counter.Platform, counter.Service, lost.Uid, CancellationToken.None));
    }

    [Fact]
    public async Task SimCtr09_ASaleMadeOfflineOnABlockedCard_IsRecordedWithAnAnomaly_AndTheQueueGoesOn()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var lost = counter.Issue(catalog, EdgeBench.NewUid());
        var opposed = counter.Issue(catalog, EdgeBench.NewUid());
        var other = counter.Issue(catalog, EdgeBench.NewUid());
        await counter.Uploader.SyncAsync();
        await DeclareAsync(lost.Uid);
        await SetStatusAsync(opposed.Uid, "Revoked");

        // Guichet hors réseau : il ne peut pas savoir, il vend (abonnement et renouvellement), puis une vente normale.
        Later(1);
        counter.Platform.Offline = true;
        counter.Sell(lost, catalog);
        Renew(counter, opposed, catalog);
        counter.Sell(other, catalog);
        counter.Platform.Offline = false;
        var report = await counter.Uploader.SyncAsync();

        Assert.Equal(CounterSyncStatus.UpToDate, report.Status); // une vente en anomalie n'arrête pas la file
        var sales = (await SalesOfAsync(counter.Code)).TakeLast(3).ToList();
        Assert.Equal([SaleResults.Anomaly, SaleResults.Anomaly, SaleResults.Recorded], sales.Select(s => s.Result));
        Assert.Equal(60_000, sales[0].AmountMillimes); // encaissée : elle compte dans la recette
        Assert.Equal([(SaleAnomalyTypes.CardBlocked, "state=LOST"), (SaleAnomalyTypes.CardBlocked, "state=BLOCKED")], await SaleAnomalyDetailsAsync(counter.Code));
    }

    [Fact]
    public async Task SimCtr10_ASaleMadeBeforeTheDeclaration_StaysNormal_EvenWhenReceivedAfterIt()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var cards = Enumerable.Range(0, 3).Select(_ => counter.Issue(catalog, EdgeBench.NewUid())).ToList();
        await counter.Uploader.SyncAsync();
        foreach (var card in cards)
        {
            counter.Sell(card, catalog);
            Renew(counter, card, catalog);
        }

        // Déclarations et réception en même temps : seule l'heure de la vente compte, pas l'ordre d'arrivée en base.
        Later(20);
        await Task.WhenAll([counter.Uploader.SyncAsync(), .. cards.Select(c => DeclareAsync(c.Uid))]);
        await counter.Uploader.SyncAsync();
        Assert.All((await SalesOfAsync(counter.Code)).TakeLast(6), s => Assert.Equal(SaleResults.Recorded, s.Result));
        Assert.Empty(await SaleAnomaliesOfAsync(counter.Code));
    }

    [Fact]
    public async Task SimCtr11_AnOpposition_IsJudgedAtSaleTime_EvenWhenLiftedBeforeTheSaleArrives()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var cards = Enumerable.Range(0, 3).Select(_ => counter.Issue(catalog, EdgeBench.NewUid())).ToList();
        await counter.Uploader.SyncAsync();
        foreach (var card in cards)
            await SetStatusAsync(card.Uid, "Revoked");
        Later(1);
        foreach (var card in cards)
            counter.Sell(card, catalog);

        // Opposition levée pendant la réception : les ventes faites pendant l'opposition restent signalées.
        Later(5);
        await Task.WhenAll([counter.Uploader.SyncAsync(), .. cards.Select(c => SetStatusAsync(c.Uid, "Active"))]);
        await counter.Uploader.SyncAsync();
        Assert.Equal(Enumerable.Repeat((SaleAnomalyTypes.CardBlocked, (string?)"state=BLOCKED"), 3), await SaleAnomalyDetailsAsync(counter.Code));

        // Après la levée, une vente est normale.
        Later(1);
        Renew(counter, cards[0], catalog);
        await counter.Uploader.SyncAsync();
        Assert.Equal(SaleResults.Recorded, (await SalesOfAsync(counter.Code))[^1].Result);
        Assert.Equal(3, (await SaleAnomaliesOfAsync(counter.Code)).Length);
    }

    [Fact]
    public async Task SimCtr07_TheCounterPlanRoute_IsLimitedToDeclaredCardsOfItsOrganization_AndCarriesNoHolderData()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var (_, _, lost, _) = await LostSchoolCardAsync(org, counter, catalog);
        var other = counter.Issue(catalog, EdgeBench.NewUid());
        await counter.Uploader.SyncAsync();
        await DeclareAsync(lost.Uid);

        var otherOrg = await OrganizationAsync();
        var foreign = await CounterAsync(otherOrg);
        Assert.Null(await foreign.Platform.GetReplacementPlanAsync(lost.Uid, CancellationToken.None)); // autre organisation : 404
        Assert.Null(await counter.Platform.GetReplacementPlanAsync(other.Uid, CancellationToken.None)); // non déclarée : 404

        var (_, terminalToken) = await TerminalAsync(org);
        foreach (var (token, expected) in new[] { (terminalToken, HttpStatusCode.Forbidden), (JanusApiFactory.AdminToken, HttpStatusCode.Forbidden) })
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/counters/me/replacement-plans") { Content = JsonContent.Create(new { cardUid = lost.Uid }) };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await _client.SendAsync(req);
            Assert.Equal(expected, resp.StatusCode);
        }

        // Ni nom, ni prénom, ni date de naissance, ni référence de justificatif : des identifiants seulement (G9).
        using var secondSam = SoftwareCounterSam.CreateWithNewJournalKey(SimulationKeySet.Test);
        var counterToken = (await CreatedAsync($"/api/organizations/{org}/terminals", new
        {
            code = "GUICHET-" + Suffix(), label = "Guichet bis", type = EquipmentTypes.Counter,
            journalPublicKey = secondSam.JournalPublicKey,
        })).GetProperty("token").GetString()!;
        using var plan = new HttpRequestMessage(HttpMethod.Post, "/api/counters/me/replacement-plans") { Content = JsonContent.Create(new { cardUid = lost.Uid }) };
        plan.Headers.Authorization = new AuthenticationHeaderValue("Bearer", counterToken);
        using var planResp = await _client.SendAsync(plan);
        var text = await planResp.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, planResp.StatusCode);
        foreach (var personal in new[] { "Ben Salah", "Amira", "2010-05-04", "CERT-", "lastName", "birthDate", "documentReference" })
            Assert.DoesNotContain(personal, text, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- remplacements à terminer (guichet guidé 1b-2)

    private async Task<JsonElement> JsonAsync(string url)
    {
        using var resp = await AdminAsync(HttpMethod.Get, url);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.OK, $"{url}: {(int)resp.StatusCode} {text}");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    private async Task<string[]> IncompleteAsync(string org) =>
        [.. (await JsonAsync($"/api/organizations/{org}/replacements/incomplete")).GetProperty("items").EnumerateArray().Select(i =>
            $"{i.GetProperty("lostCardUid").GetString()}>{i.GetProperty("replacementCardUid").GetString()} {i.GetProperty("state").GetString()}"
            + $" {i.GetProperty("contractsLeft").GetInt32()} {i.GetProperty("newCardFeeCharged").GetBoolean()} {i.GetProperty("unreceivedContracts").GetInt32()}")];

    private static async Task<CounterReplacementPlan> PlanAsync(SimulatedCounter counter, string uid) =>
        (await counter.Platform.GetReplacementPlanAsync(uid, CancellationToken.None))!;

    [Fact]
    public async Task SimCtr12_TheList_ShowsAReplacementUntilItIsFinished_AndTheHolderCards_ShowTheirStateAndReplacement()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var (holder, _, lost, _) = await LostSchoolCardAsync(org, counter, catalog);
        await counter.Uploader.SyncAsync();
        async Task<string[]> HolderCardsAsync() => [.. (await JsonAsync($"/api/organizations/{org}/holders/{holder}/cards")).EnumerateArray()
            .Select(c => $"{c.GetProperty("cardUid").GetString()} {c.GetProperty("state").GetString()} {c.GetProperty("replacementCardUid").GetString() ?? "-"}")];
        Assert.Equal([$"{lost.Uid} USABLE -"], await HolderCardsAsync());
        await SetStatusAsync(lost.Uid, "Revoked");
        Assert.Equal([$"{lost.Uid} BLOCKED -"], await HolderCardsAsync());

        // Déclarée mais pas remplacée : son client est à recevoir, il n'y a rien « à terminer ».
        await DeclareAsync(lost.Uid, "STOLEN");
        Assert.Empty(await IncompleteAsync(org));
        Assert.Equal([$"{lost.Uid} STOLEN -"], await HolderCardsAsync());

        // Émission reçue seule, puis reconstitution, puis frais : la ligne reste jusqu'au bout.
        var plan = await PlanAsync(counter, lost.Uid);
        var newUid = EdgeBench.NewUid();
        Assert.True(counter.Service.IssueReplacementCard(plan, newUid, catalog).Succeeded);
        await counter.Uploader.SyncAsync();
        Assert.Equal([$"{lost.Uid}>{newUid} READY 1 False 0"], await IncompleteAsync(org));
        Assert.Equal([$"{lost.Uid} STOLEN {newUid}", $"{newUid} USABLE -"], await HolderCardsAsync());

        // Un autre guichet, qui n'a rien au journal, apprend de la plateforme que la carte n'est pas terminée.
        var other = await CounterAsync(org);
        Assert.Equal(new CounterCardCheck(CardBlockStates.Usable, true, lost.Uid, true),
            await CounterCardGuard.CheckAsync(other.Platform, other.Service, newUid, CancellationToken.None));

        counter.Reader.Present(counter.Personalizer.Issued[newUid]);
        Assert.True(counter.Service.Reconstitute(Assert.Single(plan.Contracts), catalog).Succeeded);
        await counter.Uploader.SyncAsync();
        Assert.Equal([$"{lost.Uid}>{newUid} READY 0 False 0"], await IncompleteAsync(org));
        Assert.True(counter.Service.ChargeNewCardFee(newUid, lost.Uid, catalog).Succeeded);
        await counter.Uploader.SyncAsync();
        Assert.Empty(await IncompleteAsync(org));
        Assert.Equal(new CounterCardCheck(CardBlockStates.Usable, true, lost.Uid),
            await CounterCardGuard.CheckAsync(other.Platform, other.Service, newUid, CancellationToken.None));
        Assert.Empty(await SaleAnomaliesOfAsync(counter.Code));
    }

    [Fact]
    public async Task SimCtr13_AMissingSale_IsWaiting_AndBlocksNothing_ThenBecomesReadyWhenItArrives()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var second = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        var lost = counter.Issue(catalog, EdgeBench.NewUid());
        await counter.Uploader.SyncAsync();
        counter.Sell(lost, catalog); // pas envoyée
        var (terminalCode, terminalToken) = await TerminalAsync(org);
        var passage = new EdgeBench(terminalCode, _factory.SimulatedTime.GetUtcNow().AddMinutes(10)).Tap(lost);
        _factory.SimulatedTime.Advance(TimeSpan.FromMinutes(15));
        await PostPassagesAsync(terminalToken, passage);
        await DeclareAsync(lost.Uid);

        var newUid = EdgeBench.NewUid();
        var plan = await PlanAsync(second, lost.Uid);
        Assert.True(second.Service.IssueReplacementCard(plan, newUid, catalog).Succeeded);
        var card = second.Personalizer.Issued[newUid];
        second.Reader.Present(card);
        Assert.All(second.Service.CompleteReplacement(plan, catalog), o => Assert.True(o.Succeeded, o.Refusal));
        // Le remplacement terminé d'une autre carte n'attend pas la vente manquante de celle-ci.
        var other = second.Issue(catalog, EdgeBench.NewUid());
        await second.Uploader.SyncAsync();
        await DeclareAsync(other.Uid);
        var otherUid = EdgeBench.NewUid();
        var otherPlan = await PlanAsync(second, other.Uid);
        Assert.True(second.Service.IssueReplacementCard(otherPlan, otherUid, catalog).Succeeded);
        second.Reader.Present(second.Personalizer.Issued[otherUid]);
        Assert.All(second.Service.CompleteReplacement(otherPlan, catalog), o => Assert.True(o.Succeeded, o.Refusal));
        await second.Uploader.SyncAsync();
        Assert.Equal([$"{lost.Uid}>{newUid} WAITING 0 True 1"], await IncompleteAsync(org));
        async Task<string?> RefusalAsync() => CounterCardGuard.SubscriptionRefusal(await CounterCardGuard.CheckAsync(second.Platform, second.Service, newUid, CancellationToken.None));
        Assert.Null(await RefusalAsync());

        await counter.Uploader.SyncAsync();
        Assert.Equal([$"{lost.Uid}>{newUid} READY 1 True 0"], await IncompleteAsync(org));
        Assert.Equal(CounterRefusals.ReplacementIncomplete, await RefusalAsync());

        // Autre organisation : rien de celle-ci. Borne et guichet : 403. Curseur illisible : 400. Organisation inconnue : 404.
        Assert.Empty(await IncompleteAsync(await OrganizationAsync()));
        var url = $"/api/organizations/{org}/replacements/incomplete";
        using (var req = new HttpRequestMessage(HttpMethod.Get, url))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", terminalToken);
            using var resp = await _client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }
        foreach (var after in new[] { "x", "0", "-1", "99999999999999999999" })
        {
            using var bad = await AdminAsync(HttpMethod.Get, $"{url}?after={after}");
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }
        using var unknown = await AdminAsync(HttpMethod.Get, "/api/organizations/NOPE-1/replacements/incomplete");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    /// <summary>Compte les commandes SQL d'un contexte.</summary>
    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task SimCtr14_AnEmptyPage_CanHaveANextOne_AndTheNumberOfQueries_DoesNotDependOnTheNumberOfDeclarations()
    {
        var org = await OrganizationAsync();
        var counter = await CounterAsync(org);
        var catalog = await counter.Platform.GetCatalogAsync(null, CancellationToken.None);
        int organizationId;
        await using (var db = _factory.CreateDbContext())
        {
            organizationId = await db.Organizations.Where(o => o.Code == org).Select(o => o.Id).SingleAsync();
            // Une page pleine de cartes déclarées et jamais remplacées.
            var cards = Enumerable.Range(0, ReplacementPlans.PageSize)
                .Select(_ => new TransitCard { OrganizationId = organizationId, Uid = EdgeBench.NewUid(), Status = CardStatus.Revoked, Label = "Perdue" }).ToList();
            db.Cards.AddRange(cards);
            await db.SaveChangesAsync();
            db.CardLossDeclarations.AddRange(cards.Select(c => new CardLossDeclaration
            {
                OrganizationId = organizationId, CardId = c.Id, Reason = CardLossReasons.Lost, RequestId = Guid.NewGuid(),
                DeclaredAt = _factory.SimulatedTime.GetUtcNow(), ServiceDay = Today, Actor = "test",
            }));
            await db.SaveChangesAsync();
        }
        var url = $"/api/organizations/{org}/replacements/incomplete";
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(url)).GetProperty("nextAfter").ValueKind); // page pleine, rien après

        async Task ReplaceAsync()
        {
            var lost = counter.Issue(catalog, EdgeBench.NewUid());
            counter.Sell(lost, catalog);
            await counter.Uploader.SyncAsync();
            await DeclareAsync(lost.Uid);
            Assert.True(counter.Service.IssueReplacementCard(await PlanAsync(counter, lost.Uid), EdgeBench.NewUid(), catalog).Succeeded);
            await counter.Uploader.SyncAsync();
        }
        async Task<(int Items, int Queries)> SecondPageAsync(long after)
        {
            var commands = new CommandCounter();
            await using var db = new JanusDbContext(new DbContextOptionsBuilder<JanusDbContext>()
                .UseNpgsql(_factory.RuntimeConnectionString).AddInterceptors(commands).Options);
            var page = await ReplacementPlans.IncompleteAsync(db, organizationId, after, Today, CancellationToken.None);
            Assert.Null(page.NextAfter);
            return (page.Items.Count, commands.Count);
        }

        await ReplaceAsync();
        var first = await JsonAsync(url);
        Assert.Equal(0, first.GetProperty("items").GetArrayLength());
        var next = first.GetProperty("nextAfter").GetInt64();
        Assert.Equal(1, (await JsonAsync($"{url}?after={next}")).GetProperty("items").GetArrayLength());

        var one = await SecondPageAsync(next);
        for (var i = 0; i < 4; i++)
            await ReplaceAsync();
        Assert.Equal((1, 5), one);
        Assert.Equal((5, 5), await SecondPageAsync(next));
    }
}
