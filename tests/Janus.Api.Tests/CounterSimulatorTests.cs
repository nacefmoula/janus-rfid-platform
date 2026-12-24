using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Features.Simulator;
using Janus.Domain.Cards;
using Janus.Domain.Sales;
using Janus.Edge.Counter;
using Janus.Edge.Hardware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.2b-2 — Guichet de démonstration <c>COUNTER-DEMO-01</c> hébergé par l'API (décisions H16 à H19) : routes montées en
/// Development avec les clés de simulation seulement, administrateur seulement, ventes par la vraie route du guichet avec
/// un journal signé par la clé de démonstration, reprise de la chaîne au redémarrage et passage de remplacement.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class CounterSimulatorTests : IAsyncDisposable
{
    private static string DemoCounterToken => Environment.GetEnvironmentVariable("COUNTER_DEMO_TOKEN") ?? "dev-counter-token-change-me";

    private readonly List<IAsyncDisposable> _owned = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var owned in Enumerable.Reverse(_owned))
            await owned.DisposeAsync();
    }

    /// <summary>
    /// API de test avec le guichet de démonstration enrôlé ; son client de plateforme passe par le serveur de test (la vraie
    /// route du guichet, sans socket).
    /// </summary>
    private (JanusApiFactory Factory, HttpClient Client) Start(Action<JanusApiFactory>? configure = null, Func<ICounterPlatform, ICounterPlatform>? platform = null)
    {
        var factory = new JanusApiFactory();
        factory.ExtraSettings["CounterAuth:DemoToken"] = DemoCounterToken;
        factory.ExtraSettings["RateLimiting:AdminPermitLimit"] = "10000";
        factory.ExtraSettings["RateLimiting:CardsReadPermitLimit"] = "10000";
        configure?.Invoke(factory);
        _owned.Add(factory);
        var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddSingleton(sp => new CounterSimulatorPlatformFactory(token =>
            {
                var real = new HttpCounterPlatform(((TestServer)sp.GetRequiredService<IServer>()).CreateClient(), token);
                return platform?.Invoke(real) ?? real;
            }))));
        _owned.Add(app);
        return (factory, app.CreateClient());
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string? token = null, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? JanusApiFactory.AdminToken);
        return await client.SendAsync(req);
    }

    private static async Task<JsonElement> OkAsync(HttpClient client, HttpMethod method, string url, object? body = null)
    {
        using var resp = await SendAsync(client, method, url, body: body);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.OK, $"{url}: {(int)resp.StatusCode} {text}");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    /// <summary>Émet une carte civile (organisation de démonstration) et lui vend l'abonnement au prix du devis.</summary>
    private static async Task<(string Uid, JsonElement Sale)> IssueAndSellAsync(HttpClient client, bool offlineAfterIssue = false)
    {
        var issued = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/cards", new { requestId = Guid.NewGuid(), profileCode = "CIVIL" });
        Assert.True(issued.GetProperty("outcome").GetProperty("succeeded").GetBoolean(), issued.ToString());
        var uid = issued.GetProperty("cardUid").GetString()!;
        if (offlineAfterIssue)
            await OkAsync(client, HttpMethod.Put, "/api/simulator/counter/network", new { online = false });
        var quote = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/quotes", new { cardUid = uid, productCode = "RESEAU-30" });
        Assert.True(quote.GetProperty("isAllowed").GetBoolean(), quote.ToString());
        var sale = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sales", new
        {
            requestId = Guid.NewGuid(), cardUid = uid, productCode = "RESEAU-30",
            expectedAmountMillimes = quote.GetProperty("amountMillimes").GetInt32(),
            expectedLastServiceDay = quote.GetProperty("lastServiceDay").GetString(),
        });
        Assert.True(sale.GetProperty("succeeded").GetBoolean(), sale.ToString());
        return (uid, sale);
    }

    private static async Task<List<Sale>> DemoSalesAsync(JanusApiFactory factory)
    {
        await using var db = factory.CreateDbContext();
        return await db.Sales.AsNoTracking().Where(s => s.CounterCode == "COUNTER-DEMO-01").OrderBy(s => s.SaleNumber).ToListAsync();
    }

    private static async Task<string[]> DemoAnomaliesSinceAsync(JanusApiFactory factory, long afterSaleNumber)
    {
        await using var db = factory.CreateDbContext();
        var ids = await db.Sales.Where(s => s.CounterCode == "COUNTER-DEMO-01" && s.SaleNumber > afterSaleNumber).Select(s => (long?)s.Id).ToListAsync();
        return await db.SaleAnomalies.AsNoTracking().Where(a => ids.Contains(a.SaleId)).Select(a => a.Type).ToArrayAsync();
    }

    // ---------------------------------------------------------------- tests

    [Fact]
    public void SimDemo01_TheSimulator_IsMountedOnlyInDevelopment_WithSimulationKeys()
    {
        IConfiguration Settings(string? mode) => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["CardSecurity:Mode"] = mode }).Build();
        IHostEnvironment Env(string name) => new TestHostEnvironment(name);

        Assert.True(CounterSimulatorServiceCollectionExtensions.IsEnabled(Env(Environments.Development), Settings("Simulation")));
        Assert.False(CounterSimulatorServiceCollectionExtensions.IsEnabled(Env(Environments.Development), Settings(null)));
        Assert.False(CounterSimulatorServiceCollectionExtensions.IsEnabled(Env(Environments.Staging), Settings("Simulation")));
        Assert.False(CounterSimulatorServiceCollectionExtensions.IsEnabled(Env(Environments.Production), Settings("Simulation")));
    }

    [Fact]
    public async Task SimDemo02_WithoutSimulationKeys_TheRoutesDoNotExist_AndOtherwiseTheyAreAdminOnly()
    {
        var (_, without) = Start(f => f.ExtraSettings["CardSecurity:Mode"] = null);
        using (var journal = await SendAsync(without, HttpMethod.Get, "/api/simulator/counter/journal"))
            Assert.Equal(HttpStatusCode.NotFound, journal.StatusCode);
        using (var issue = await SendAsync(without, HttpMethod.Post, "/api/simulator/counter/cards", body: new { profileCode = "CIVIL" }))
            Assert.Equal(HttpStatusCode.NotFound, issue.StatusCode);

        var (_, client) = Start();
        using (var terminal = await SendAsync(client, HttpMethod.Get, "/api/simulator/counter/journal", JanusApiFactory.TerminalToken))
            Assert.Equal(HttpStatusCode.Forbidden, terminal.StatusCode);
        using (var counter = await SendAsync(client, HttpMethod.Get, "/api/simulator/counter/journal", DemoCounterToken))
            Assert.Equal(HttpStatusCode.Forbidden, counter.StatusCode);
        using var anonymous = await client.GetAsync(new Uri("/api/simulator/counter/journal", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task SimDemo03_TheDemoCounter_SellsThroughTheRealRoute_WithLinesSignedByTheDemoKey()
    {
        var (factory, client) = Start();
        var before = (await DemoSalesAsync(factory)).LastOrDefault()?.SaleNumber ?? 0;

        var (uid, sale) = await IssueAndSellAsync(client);
        var image = await OkAsync(client, HttpMethod.Get, $"/api/simulator/cards/{uid}/image");
        Assert.Equal("RESEAU-30", Assert.Single(image.GetProperty("contracts").EnumerateArray()).GetProperty("productCode").GetString());
        var sync = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        Assert.Equal(("UpToDate", 0), (sync.GetProperty("status").GetString(), sync.GetProperty("unsent").GetInt32()));

        var journal = await OkAsync(client, HttpMethod.Get, "/api/simulator/counter/journal");
        Assert.Equal(SaleJournalKeys.DemoCounterPublicKey, journal.GetProperty("journalPublicKey").GetString());
        foreach (var entry in journal.GetProperty("entries").EnumerateArray())
            Assert.True(SaleJournalFormat.VerifySignature(SaleJournalKeys.DemoCounterPublicKey, entry.GetProperty("canonical").GetString()!, entry.GetProperty("signature").GetString()));

        var sales = (await DemoSalesAsync(factory)).Where(s => s.SaleNumber > before).ToList();
        Assert.Equal([before + 1, before + 2], sales.Select(s => s.SaleNumber));
        Assert.Equal([SaleTypes.CardIssue, SaleTypes.Subscription], sales.Select(s => s.Type));
        Assert.All(sales, s => Assert.Equal(SaleResults.Recorded, s.Result));
        Assert.Equal(sale.GetProperty("sale").GetProperty("lineHash").GetString(), sales[1].LineHash);
        Assert.Empty(await DemoAnomaliesSinceAsync(factory, before));

        // Carte inconnue du simulateur, UID invalide : 404 et 400, sans écriture.
        using (var unknown = await SendAsync(client, HttpMethod.Get, $"/api/simulator/cards/{EdgeBench.NewUid()}/image"))
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using (var invalid = await SendAsync(client, HttpMethod.Post, "/api/simulator/counter/quotes", body: new { cardUid = "XYZ", productCode = "RESEAU-30" }))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task SimDemo04_AfterARestart_TheJournalResumesAtTheLastReceivedSale_AndOfflineSalesWaitForTheNetwork()
    {
        var (factory, client) = Start();
        await IssueAndSellAsync(client);
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        var last = (await DemoSalesAsync(factory))[^1];

        // Redémarrage : nouvelle API, journal vide en mémoire, chaîne reprise à la dernière vente reçue.
        var (restarted, client2) = Start();
        var journal = await OkAsync(client2, HttpMethod.Get, "/api/simulator/counter/journal");
        Assert.Equal(last.SaleNumber, journal.GetProperty("origin").GetProperty("saleNumber").GetInt64());
        Assert.Equal(last.LineHash, journal.GetProperty("origin").GetProperty("lineHash").GetString());

        await IssueAndSellAsync(client2, offlineAfterIssue: true); // la vente se fait avec le catalogue reçu avant la coupure
        var offline = await OkAsync(client2, HttpMethod.Post, "/api/simulator/counter/sync");
        Assert.Equal(("Offline", 2), (offline.GetProperty("status").GetString(), offline.GetProperty("unsent").GetInt32()));
        Assert.Equal(last.SaleNumber, (await DemoSalesAsync(restarted))[^1].SaleNumber);

        await OkAsync(client2, HttpMethod.Put, "/api/simulator/counter/network", new { online = true });
        Assert.Equal("UpToDate", (await OkAsync(client2, HttpMethod.Post, "/api/simulator/counter/sync")).GetProperty("status").GetString());
        var resumed = (await DemoSalesAsync(restarted)).Where(s => s.SaleNumber > last.SaleNumber).ToList();
        Assert.Equal([last.SaleNumber + 1, last.SaleNumber + 2], resumed.Select(s => s.SaleNumber));
        Assert.Equal(last.LineHash, resumed[0].PreviousHash);
        Assert.Empty(await DemoAnomaliesSinceAsync(restarted, last.SaleNumber)); // ni trou ni chaîne rompue
    }

    [Fact]
    public async Task SimDemo05_TheReplacementPassage_FollowsTheDeclaration_WithConsecutiveNumbers()
    {
        var (factory, client) = Start();
        var (lostUid, _) = await IssueAndSellAsync(client);
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        using (var notDeclared = await SendAsync(client, HttpMethod.Post, "/api/simulator/counter/replacements", body: new { lostCardUid = lostUid }))
            Assert.Equal(HttpStatusCode.NotFound, notDeclared.StatusCode);
        using (var declared = await SendAsync(client, HttpMethod.Post, $"/api/cards/{lostUid}/loss-declarations", body: new { reason = "LOST", requestId = Guid.NewGuid() }))
            Assert.Equal(HttpStatusCode.Created, declared.StatusCode);
        var before = (await DemoSalesAsync(factory))[^1].SaleNumber;

        var replacement = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/replacements", new { lostCardUid = lostUid });
        var outcomes = replacement.GetProperty("outcomes").EnumerateArray().ToList();
        Assert.All(outcomes, o => Assert.True(o.GetProperty("succeeded").GetBoolean(), o.ToString()));
        Assert.Equal([SaleTypes.CardIssue, SaleTypes.Reconstitution, SaleTypes.NewCardFee], outcomes.Select(o => o.GetProperty("sale").GetProperty("type").GetString()));
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");

        var sales = (await DemoSalesAsync(factory)).Where(s => s.SaleNumber > before).ToList();
        Assert.Equal([before + 1, before + 2, before + 3], sales.Select(s => s.SaleNumber));
        Assert.Equal(lostUid, sales[0].ReplacedCardUid);
        Assert.All(sales, s => Assert.Equal(SaleResults.Recorded, s.Result));

        // Relancé, le passage ne refait rien et rend la carte déjà émise, même si la carte virtuelle a disparu (API redémarrée).
        Assert.False(replacement.GetProperty("resumed").GetBoolean());
        var issued = replacement.GetProperty("newCardUid").GetString()!;
        Assert.Equal(sales[0].CardUid, issued);
        await AssertNothingLeftAsync(client, lostUid, issued);
        var (_, restarted) = Start();
        await AssertNothingLeftAsync(restarted, lostUid, issued);
        Assert.Equal(before + 3, (await DemoSalesAsync(factory))[^1].SaleNumber);
    }

    [Fact]
    public async Task SimDemo20_ACardBlockedByTheManager_IsDeclaredThenReplacedAtTheCounter_AndNeverComesBack()
    {
        var (_, client) = Start();
        var (blocked, _) = await IssueAndSellAsync(client);
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        await OkAsync(client, HttpMethod.Put, $"/api/cards/{blocked}", new { status = "Revoked", reason = "Signalée par le client" });
        Assert.Equal((CardBlockStates.Blocked, true), await CheckAsync(client, blocked));
        // Seulement bloquée : ni plan ni remplacement.
        using (var plan = await SendAsync(client, HttpMethod.Get, $"/api/cards/{blocked}/replacement-plan"))
            Assert.Equal(HttpStatusCode.Conflict, plan.StatusCode);
        using (var refused = await SendAsync(client, HttpMethod.Post, Replacements, body: new { lostCardUid = blocked }))
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);

        await DeclareLostAsync(client, blocked);
        Assert.Equal((CardBlockStates.Lost, true), await CheckAsync(client, blocked));
        using (var lift = await SendAsync(client, HttpMethod.Put, $"/api/cards/{blocked}", body: new { status = "Active", reason = "Retrouvée" }))
            Assert.Equal(HttpStatusCode.Conflict, lift.StatusCode);

        var replacement = await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = blocked });
        Assert.Equal("CARD_ISSUE, RECONSTITUTION, NEW_CARD_FEE", Describe(replacement));
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        // Ce que lit la fiche : la nouvelle carte depuis l'ancienne, et l'ancienne depuis la vente de la nouvelle.
        var issued = replacement.GetProperty("newCardUid").GetString();
        var done = await OkAsync(client, HttpMethod.Get, $"/api/cards/{blocked}/replacement-plan");
        Assert.Equal((issued, true, 0), (done.GetProperty("replacementCardUid").GetString(), done.GetProperty("newCardFeeCharged").GetBoolean(), done.GetProperty("contracts").GetArrayLength()));
        var issue = (await OkAsync(client, HttpMethod.Get, $"/api/organizations/DEMO-TRANSIT/sales?type=CARD_ISSUE&cardUid={issued}")).GetProperty("items");
        Assert.Equal(blocked, Assert.Single(issue.EnumerateArray()).GetProperty("replacedCardUid").GetString());
    }

    // ---------------------------------------------------------------- carte bloquée (guichet guidé 1b-1)

    private static async Task<int> JournalLengthAsync(HttpClient client) =>
        (await OkAsync(client, HttpMethod.Get, "/api/simulator/counter/journal")).GetProperty("entries").GetArrayLength();

    private static async Task<(string? State, bool Checked)> CheckAsync(HttpClient client, string uid)
    {
        var check = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/card-checks", new { cardUid = uid });
        Assert.Equal(uid, check.GetProperty("cardUid").GetString());
        var state = check.GetProperty("state");
        return (state.ValueKind == JsonValueKind.Null ? null : state.GetString(), check.GetProperty("checked").GetBoolean());
    }

    private static async Task AssertRefusedAsync(HttpClient client, string uid, string refusal)
    {
        var length = await JournalLengthAsync(client);
        var quote = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/quotes", new { cardUid = uid, productCode = "RESEAU-30" });
        Assert.Equal((false, refusal), (quote.GetProperty("isAllowed").GetBoolean(), quote.GetProperty("refusal").GetString()));
        var sale = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sales", new
        {
            requestId = Guid.NewGuid(), cardUid = uid, productCode = "RESEAU-30", expectedAmountMillimes = 60_000, expectedLastServiceDay = "2099-01-01",
        });
        Assert.Equal((false, refusal), (sale.GetProperty("succeeded").GetBoolean(), sale.GetProperty("refusal").GetString()));
        Assert.Equal(JsonValueKind.Null, sale.GetProperty("sale").ValueKind);
        var renewal = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/profile-renewals", new { requestId = Guid.NewGuid(), cardUid = uid, profileCode = "CIVIL" });
        Assert.Equal((false, refusal), (renewal.GetProperty("succeeded").GetBoolean(), renewal.GetProperty("refusal").GetString()));
        Assert.Equal(length, await JournalLengthAsync(client)); // rien n'est écrit
    }

    [Fact]
    public async Task SimDemo15_Online_TheDemoCounter_RefusesToSellOnABlockedCard_BeforeWritingAnything()
    {
        var (_, client) = Start();
        var (lost, _) = await IssueAndSellAsync(client);
        var (opposed, _) = await IssueAndSellAsync(client);
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        Assert.Equal((CardBlockStates.Usable, true), await CheckAsync(client, lost));

        await DeclareLostAsync(client, lost);
        Assert.Equal((CardBlockStates.Lost, true), await CheckAsync(client, lost));
        await AssertRefusedAsync(client, lost, CounterRefusals.CardDeclaredLost);

        using (var revoke = await SendAsync(client, HttpMethod.Put, $"/api/cards/{opposed}", body: new { status = "Revoked", reason = "Opposition" }))
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        Assert.Equal((CardBlockStates.Blocked, true), await CheckAsync(client, opposed));
        await AssertRefusedAsync(client, opposed, CounterRefusals.CardBlocked);
        using (var lift = await SendAsync(client, HttpMethod.Put, $"/api/cards/{opposed}", body: new { status = "Active", reason = "Levée" }))
            Assert.Equal(HttpStatusCode.OK, lift.StatusCode);
        var renewal = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/profile-renewals", new { requestId = Guid.NewGuid(), cardUid = opposed, profileCode = "CIVIL" });
        Assert.True(renewal.GetProperty("succeeded").GetBoolean(), renewal.ToString());

        // Une carte émise ici et pas encore envoyée est inconnue de la plateforme : vérifiée, sans état, la vente est permise.
        var fresh = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/cards", new { requestId = Guid.NewGuid(), profileCode = "CIVIL" });
        Assert.Equal((null, true), await CheckAsync(client, fresh.GetProperty("cardUid").GetString()!));
        using (var invalid = await SendAsync(client, HttpMethod.Post, "/api/simulator/counter/card-checks", body: new { cardUid = "XYZ" }))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using (var counterToken = await SendAsync(client, HttpMethod.Post, "/api/simulator/counter/card-checks", DemoCounterToken, new { cardUid = lost }))
            Assert.Equal(HttpStatusCode.Forbidden, counterToken.StatusCode);
    }

    [Fact]
    public async Task SimDemo16_Offline_TheDemoCounter_CannotCheck_Sells_AndThePlatformFlagsTheSaleWithoutStoppingTheQueue()
    {
        var (factory, client) = Start();
        var (lost, first) = await IssueAndSellAsync(client);
        var firstRequest = Guid.NewGuid();
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        var renewalBefore = new { requestId = firstRequest, cardUid = lost, profileCode = "CIVIL" };
        Assert.True((await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/profile-renewals", renewalBefore)).GetProperty("succeeded").GetBoolean());
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        await DeclareLostAsync(client, lost);
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(1)); // vente faite après la déclaration (heure figée sinon)
        var before = (await DemoSalesAsync(factory))[^1].SaleNumber;

        // Une demande déjà aboutie avant la déclaration et renvoyée ensuite rend la vente d'origine, sans refus.
        var replay = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/profile-renewals", renewalBefore);
        Assert.True(replay.GetProperty("duplicate").GetBoolean(), replay.ToString());

        await OkAsync(client, HttpMethod.Put, "/api/simulator/counter/network", new { online = false });
        Assert.Equal((null, false), await CheckAsync(client, lost));
        var offline = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/profile-renewals", new { requestId = Guid.NewGuid(), cardUid = lost, profileCode = "CIVIL" });
        Assert.True(offline.GetProperty("succeeded").GetBoolean(), offline.ToString());
        var (other, _) = await IssueAndSellAsync(client);
        await OkAsync(client, HttpMethod.Put, "/api/simulator/counter/network", new { online = true });
        var sync = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        Assert.Equal(("UpToDate", 0), (sync.GetProperty("status").GetString(), sync.GetProperty("unsent").GetInt32()));

        var sales = (await DemoSalesAsync(factory)).Where(s => s.SaleNumber > before).ToList();
        Assert.Equal([SaleResults.Anomaly, SaleResults.Recorded, SaleResults.Recorded], sales.Select(s => s.Result));
        Assert.Equal([SaleAnomalyTypes.CardBlocked], await DemoAnomaliesSinceAsync(factory, before));
        var entry = (await OkAsync(client, HttpMethod.Get, "/api/simulator/counter/journal")).GetProperty("entries").EnumerateArray()
            .Single(e => e.GetProperty("saleNumber").GetInt64() == sales[0].SaleNumber);
        Assert.Equal(SaleResults.Anomaly, entry.GetProperty("uploadResult").GetString()); // l'écran le lit dans le journal
        Assert.NotNull(first.GetProperty("sale").GetProperty("lineHash").GetString());
        Assert.NotEqual(lost, other);
    }

    // ---------------------------------------------------------------- reprise d'un remplacement interrompu (7.2e-2)

    /// <summary>Vraie plateforme, dont le catalogue peut perdre ses produits : la reconstitution est alors refusée.</summary>
    private sealed class CatalogWithoutProducts(ICounterPlatform inner) : ICounterPlatform
    {
        public bool Hidden { get; set; }
        public async Task<CounterCatalog> GetCatalogAsync(DateOnly? serviceDay, CancellationToken cancellationToken)
        {
            var catalog = await inner.GetCatalogAsync(serviceDay, cancellationToken);
            return Hidden ? catalog with { Products = [] } : catalog;
        }
        public Task<IReadOnlyList<CounterSaleResult>> SendSalesAsync(Guid batchId, IReadOnlyList<CounterJournalEntry> sales, CancellationToken cancellationToken) =>
            inner.SendSalesAsync(batchId, sales, cancellationToken);
        public Task<CounterReplacementPlan?> GetReplacementPlanAsync(string cardUid, CancellationToken cancellationToken) =>
            inner.GetReplacementPlanAsync(cardUid, cancellationToken);
        public Task<CounterCardStatus?> GetCardStatusAsync(string cardUid, CancellationToken cancellationToken) =>
            inner.GetCardStatusAsync(cardUid, cancellationToken);
    }

    private static async Task DeclareLostAsync(HttpClient client, string uid)
    {
        using var declared = await SendAsync(client, HttpMethod.Post, $"/api/cards/{uid}/loss-declarations", body: new { reason = "LOST", requestId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Created, declared.StatusCode);
    }

    private static string Describe(JsonElement replacement) => string.Join(", ", replacement.GetProperty("outcomes").EnumerateArray().Select(o =>
        o.GetProperty("succeeded").GetBoolean() ? o.GetProperty("sale").GetProperty("type").GetString() : "refus " + o.GetProperty("refusal").GetString()));

    private const string Replacements = "/api/simulator/counter/replacements";

    private static async Task AssertNothingLeftAsync(HttpClient client, string lost, string issued)
    {
        var again = await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = lost });
        Assert.Equal((issued, true, 0), (again.GetProperty("newCardUid").GetString(), again.GetProperty("resumed").GetBoolean(), again.GetProperty("outcomes").GetArrayLength()));
    }

    private static async Task<string[]> ConfirmedSalesAsync(HttpClient client, string uid) =>
        (await OkAsync(client, HttpMethod.Get, "/api/simulator/counter/journal")).GetProperty("entries").EnumerateArray()
            .Where(e => e.GetProperty("status").GetString() == "Confirmed" && e.GetProperty("cardUid").GetString() == uid)
            .Select(e => e.GetProperty("type").GetString()!).ToArray();

    /// <summary>Relance : seul ce qui manque est fait, sur la carte déjà émise ; une relance de plus ne fait rien.</summary>
    private static async Task AssertResumedAsync(HttpClient client, string lost, string issued, string expected, string[] sales)
    {
        var again = await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = lost, newCardUid = issued });
        Assert.Equal((expected, issued, true), (Describe(again), again.GetProperty("newCardUid").GetString(), again.GetProperty("resumed").GetBoolean()));
        await AssertNothingLeftAsync(client, lost, issued);
        Assert.Equal(sales, await ConfirmedSalesAsync(client, issued));
        Assert.Equal(1, (await OkAsync(client, HttpMethod.Get, $"/api/simulator/cards/{issued}/image")).GetProperty("contracts").GetArrayLength());
    }

    [Fact]
    public async Task SimDemo09_AReplacementStoppedByARefusedReconstitution_IsFinishedByRunningItAgain()
    {
        CatalogWithoutProducts? platform = null;
        var (_, client) = Start(platform: real => platform = new CatalogWithoutProducts(real));
        var (lost, _) = await IssueAndSellAsync(client);
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        await DeclareLostAsync(client, lost);

        platform!.Hidden = true;
        var first = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/replacements", new { lostCardUid = lost });
        platform.Hidden = false;
        Assert.Equal("CARD_ISSUE, refus NOT_IN_GRID", Describe(first));
        // Rien n'a été envoyé : la plateforme ignore encore la carte de remplacement, seul le journal du guichet la connaît.
        await AssertResumedAsync(client, lost, first.GetProperty("newCardUid").GetString()!, "RECONSTITUTION, NEW_CARD_FEE",
            [SaleTypes.CardIssue, SaleTypes.Reconstitution, SaleTypes.NewCardFee]);
    }

    [Fact]
    public async Task SimDemo10_ASaleReceivedAfterTheReplacement_IsReconstitutedByRunningItAgain()
    {
        // Abonnement vendu hors réseau et jamais envoyé quand la perte est déclarée : absent du premier plan (ADR-010 §6.4).
        var (_, client) = Start();
        var issue = await OkAsync(client, HttpMethod.Post, Cards, new { requestId = Guid.NewGuid(), profileCode = "CIVIL" });
        var lost = issue.GetProperty("cardUid").GetString()!;
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        Assert.True((await OkAsync(client, HttpMethod.Post, Sales, await SaleRequestAsync(client, lost, Guid.NewGuid()))).GetProperty("succeeded").GetBoolean());
        await DeclareLostAsync(client, lost);
        var first = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/replacements", new { lostCardUid = lost });
        Assert.Equal("CARD_ISSUE, NEW_CARD_FEE", Describe(first));

        Assert.Equal("UpToDate", (await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync")).GetProperty("status").GetString());
        var plan = await OkAsync(client, HttpMethod.Get, $"/api/cards/{lost}/replacement-plan");
        Assert.Equal(1, plan.GetProperty("contracts").GetArrayLength());
        await AssertResumedAsync(client, lost, first.GetProperty("newCardUid").GetString()!, "RECONSTITUTION",
            [SaleTypes.CardIssue, SaleTypes.NewCardFee, SaleTypes.Reconstitution]);
    }

    [Fact]
    public async Task SimDemo11_TwoSimultaneousReplacements_IssueOneCard_AndAnotherUidIsRefused()
    {
        var (_, client) = Start();
        var (lost, _) = await IssueAndSellAsync(client);
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        await DeclareLostAsync(client, lost);

        var both = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = lost })));
        var issued = Assert.Single(both.Select(r => r.GetProperty("newCardUid").GetString()!).Distinct());
        Assert.Equal(["", "CARD_ISSUE, RECONSTITUTION, NEW_CARD_FEE"], both.Select(Describe).Order(StringComparer.Ordinal));
        Assert.Single(both, r => r.GetProperty("resumed").GetBoolean());
        string[] expected = [SaleTypes.CardIssue, SaleTypes.Reconstitution, SaleTypes.NewCardFee];
        Assert.Equal(expected, await ConfirmedSalesAsync(client, issued));

        using var other = await SendAsync(client, HttpMethod.Post, Replacements, body: new { lostCardUid = lost, newCardUid = "04AABBCCDDEE01" });
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        var refusal = await other.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("replacement_card_mismatch", issued), (refusal.GetProperty("error").GetString(), refusal.GetProperty("newCardUid").GetString()));
        Assert.Equal(expected, await ConfirmedSalesAsync(client, issued));
    }

    [Fact]
    public async Task SimDemo12_AfterARestart_AnUnfinishedReplacement_CannotBeResumed_AndIsNeverReissued()
    {
        CatalogWithoutProducts? platform = null;
        var (factory, client) = Start(platform: real => platform = new CatalogWithoutProducts(real));
        var (lost, _) = await IssueAndSellAsync(client);
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        await DeclareLostAsync(client, lost);
        platform!.Hidden = true;
        Assert.Equal("CARD_ISSUE, refus NOT_IN_GRID", Describe(await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = lost })));
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        var last = (await DemoSalesAsync(factory))[^1].SaleNumber;

        var (_, restarted) = Start();
        using var resumed = await SendAsync(restarted, HttpMethod.Post, Replacements, body: new { lostCardUid = lost });
        Assert.Equal(HttpStatusCode.NotFound, resumed.StatusCode);
        Assert.Equal("card_not_in_simulator", (await resumed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal("UpToDate", (await OkAsync(restarted, HttpMethod.Post, "/api/simulator/counter/sync")).GetProperty("status").GetString());
        Assert.Equal(last, (await DemoSalesAsync(factory))[^1].SaleNumber);
    }

    [Fact]
    public async Task SimDemo13_ARefusedIssue_NamesNoCard_AndCanBeRunAgain()
    {
        var (_, client) = Start();
        var (lost, _) = await IssueAndSellAsync(client);
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        await DeclareLostAsync(client, lost);
        // La carte demandée est déjà encodée : l'émission est refusée.
        var refused = await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = lost, newCardUid = lost });
        Assert.False(Assert.Single(refused.GetProperty("outcomes").EnumerateArray()).GetProperty("succeeded").GetBoolean());
        Assert.Equal((JsonValueKind.Null, false), (refused.GetProperty("newCardUid").ValueKind, refused.GetProperty("resumed").GetBoolean()));
        Assert.Equal("CARD_ISSUE, RECONSTITUTION, NEW_CARD_FEE", Describe(await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = lost })));
    }

    [Fact]
    public async Task SimDemo14_ALateSale_FollowsTheChain_WhenTheReplacementCardIsLostToo()
    {
        var (factory, client) = Start();
        var first = (await OkAsync(client, HttpMethod.Post, Cards, new { requestId = Guid.NewGuid(), profileCode = "CIVIL" })).GetProperty("cardUid").GetString()!;
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        var start = (await DemoSalesAsync(factory))[^1].SaleNumber;
        Assert.True((await OkAsync(client, HttpMethod.Post, Sales, await SaleRequestAsync(client, first, Guid.NewGuid()))).GetProperty("succeeded").GetBoolean());
        factory.SimulatedTime.Advance(TimeSpan.FromSeconds(1)); // vendue, puis perdue : pas au même instant
        await DeclareLostAsync(client, first);
        var second = (await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = first })).GetProperty("newCardUid").GetString()!;
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        await DeclareLostAsync(client, second);
        var third = (await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = second })).GetProperty("newCardUid").GetString()!;

        // Reprise de la première perte, puis de la seconde : l'abonnement arrive sur la carte que le client a en main.
        Assert.Equal("RECONSTITUTION", Describe(await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = first })));
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        await AssertResumedAsync(client, second, third, "RECONSTITUTION", [SaleTypes.CardIssue, SaleTypes.NewCardFee, SaleTypes.Reconstitution]);
        Assert.Equal("UpToDate", (await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync")).GetProperty("status").GetString());
        Assert.Empty(await DemoAnomaliesSinceAsync(factory, start));
    }

    // ---------------------------------------------------------------- remplacement à terminer (guichet guidé 1b-2)

    private static async Task<(string? Lost, bool Incomplete)> ReplacementCheckAsync(HttpClient client, string uid)
    {
        var check = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/card-checks", new { cardUid = uid });
        return (check.GetProperty("replacementOf").GetString(), check.GetProperty("replacementIncomplete").GetBoolean());
    }

    private static async Task<string?> ListedAsync(HttpClient client, string lost)
    {
        string? after = null;
        do
        {
            var page = await OkAsync(client, HttpMethod.Get, "/api/organizations/DEMO-TRANSIT/replacements/incomplete" + (after is null ? "" : $"?after={after}"));
            foreach (var item in page.GetProperty("items").EnumerateArray())
                if (item.GetProperty("lostCardUid").GetString() == lost)
                    return item.GetProperty("state").GetString();
            after = page.GetProperty("nextAfter").ValueKind == JsonValueKind.Null ? null : page.GetProperty("nextAfter").GetRawText();
        }
        while (after is not null);
        return null;
    }

    private static async Task SyncAsync(HttpClient client) =>
        Assert.Equal("UpToDate", (await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync")).GetProperty("status").GetString());

    private static async Task<string> ContractIndexesAsync(HttpClient client, string uid) =>
        string.Join(",", (await OkAsync(client, HttpMethod.Get, $"/api/simulator/cards/{uid}/image")).GetProperty("contracts").EnumerateArray().Select(c => c.GetProperty("index").GetInt32()).Order());

    [Fact]
    public async Task SimDemo17_ASubscription_WaitsForTheEndOfTheReplacement_ARenewalDoesNot()
    {
        CatalogWithoutProducts? platform = null;
        var (factory, client) = Start(platform: real => platform = new CatalogWithoutProducts(real));
        var (lost, _) = await IssueAndSellAsync(client);
        await SyncAsync(client);
        await DeclareLostAsync(client, lost);
        var before = (await DemoSalesAsync(factory))[^1].SaleNumber;
        platform!.Hidden = true;
        var issued = (await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = lost })).GetProperty("newCardUid").GetString()!;
        platform.Hidden = false;

        // En ligne, hors réseau, envoyée ou non : l'abonnement est refusé avant toute écriture.
        async Task AssertRefusedAsync()
        {
            Assert.Equal((lost, true), await ReplacementCheckAsync(client, issued));
            var length = await JournalLengthAsync(client);
            var quote = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/quotes", new { cardUid = issued, productCode = "RESEAU-30" });
            Assert.Equal(CounterRefusals.ReplacementIncomplete, quote.GetProperty("refusal").GetString());
            var sale = await OkAsync(client, HttpMethod.Post, Sales, new
            {
                requestId = Guid.NewGuid(), cardUid = issued, productCode = "RESEAU-30", expectedAmountMillimes = 60_000, expectedLastServiceDay = "2099-01-01",
            });
            Assert.Equal(CounterRefusals.ReplacementIncomplete, sale.GetProperty("refusal").GetString());
            Assert.Equal(length, await JournalLengthAsync(client));
        }
        await AssertRefusedAsync();
        await OkAsync(client, HttpMethod.Put, "/api/simulator/counter/network", new { online = false });
        await AssertRefusedAsync();
        await OkAsync(client, HttpMethod.Put, "/api/simulator/counter/network", new { online = true });
        await SyncAsync(client);
        Assert.Equal("READY", await ListedAsync(client, lost));
        await AssertRefusedAsync();

        // Le renouvellement ne prend pas d'emplacement.
        var renewal = await OkAsync(client, HttpMethod.Post, Renewals, new { requestId = Guid.NewGuid(), cardUid = issued, profileCode = "CIVIL" });
        Assert.True(renewal.GetProperty("succeeded").GetBoolean(), renewal.ToString());

        Assert.Equal("RECONSTITUTION, NEW_CARD_FEE", Describe(await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = lost, newCardUid = issued })));
        Assert.Equal((lost, false), await ReplacementCheckAsync(client, issued));
        Assert.True((await OkAsync(client, HttpMethod.Post, Sales, await SaleRequestAsync(client, issued, Guid.NewGuid()))).GetProperty("succeeded").GetBoolean());
        await SyncAsync(client);
        Assert.Null(await ListedAsync(client, lost));
        Assert.Equal("0,1", await ContractIndexesAsync(client, issued));
        Assert.Empty(await DemoAnomaliesSinceAsync(factory, before));
    }

    [Fact]
    public async Task SimDemo18_ALateSaleOfTheOldCard_TakesTheFirstFreeSlot_AndWaitsWhenTheNewCardIsFull()
    {
        var (factory, client) = Start();
        var old = new List<string>();
        for (var i = 0; i < 2; i++)
            old.Add((await OkAsync(client, HttpMethod.Post, Cards, new { requestId = Guid.NewGuid(), profileCode = "CIVIL" })).GetProperty("cardUid").GetString()!);
        await SyncAsync(client);
        var before = (await DemoSalesAsync(factory))[^1].SaleNumber;
        async Task SellAsync(string uid, int times = 1)
        {
            for (var i = 0; i < times; i++)
                Assert.True((await OkAsync(client, HttpMethod.Post, Sales, await SaleRequestAsync(client, uid, Guid.NewGuid()))).GetProperty("succeeded").GetBoolean());
        }
        // Vendus sur les anciennes cartes et pas encore reçus : les remplacements se terminent sans eux.
        await SellAsync(old[0]);
        await SellAsync(old[1]);
        var replaced = new List<string>();
        foreach (var lost in old)
        {
            factory.SimulatedTime.Advance(TimeSpan.FromSeconds(1)); // vendue, puis perdue : pas au même instant
            await DeclareLostAsync(client, lost);
            var replacement = await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = lost });
            Assert.Equal("CARD_ISSUE, NEW_CARD_FEE", Describe(replacement));
            replaced.Add(replacement.GetProperty("newCardUid").GetString()!);
        }
        await SellAsync(replaced[0]);           // prend l'emplacement 0, celui de la vente en retard
        await SellAsync(replaced[1], times: 4); // carte pleine
        await SyncAsync(client);
        Assert.Equal(("READY", "READY"), (await ListedAsync(client, old[0]), await ListedAsync(client, old[1])));

        Assert.Equal("RECONSTITUTION", Describe(await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = old[0] })));
        Assert.Equal("0,1", await ContractIndexesAsync(client, replaced[0]));
        await SyncAsync(client);
        Assert.Null(await ListedAsync(client, old[0]));

        var length = await JournalLengthAsync(client);
        Assert.Equal("refus CARD_FULL", Describe(await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = old[1] })));
        Assert.Equal(length, await JournalLengthAsync(client));
        await SyncAsync(client);
        Assert.Equal("READY", await ListedAsync(client, old[1])); // toujours dû
        Assert.Empty(await DemoAnomaliesSinceAsync(factory, before));
    }

    [Fact]
    public async Task SimDemo19_AfterARestart_TheScreenCanTell_TheReplacementStaysListed_OrIsDoneAgainWhenNothingWasReceived()
    {
        CatalogWithoutProducts? platform = null;
        var (factory, client) = Start(platform: real => platform = new CatalogWithoutProducts(real));
        async Task<string> StartedAtAsync(HttpClient c) => (await OkAsync(c, HttpMethod.Get, "/api/simulator/counter/journal")).GetProperty("startedAt").GetString()!;
        var (received, _) = await IssueAndSellAsync(client);
        var (unsent, _) = await IssueAndSellAsync(client);
        await SyncAsync(client);
        await DeclareLostAsync(client, received);
        await DeclareLostAsync(client, unsent);
        platform!.Hidden = true;
        await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = received });
        await SyncAsync(client);
        platform.Hidden = false;
        var last = (await DemoSalesAsync(factory))[^1].SaleNumber;
        // Remplacement complet, mais rien n'est envoyé avant le redémarrage.
        var forgotten = (await OkAsync(client, HttpMethod.Post, Replacements, new { lostCardUid = unsent })).GetProperty("newCardUid").GetString()!;
        var startedAt = await StartedAtAsync(client);
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(startedAt, await StartedAtAsync(client));

        var (restartedFactory, restarted) = Start(f => f.SimulatedTime.SetUtcNow(factory.SimulatedTime.GetUtcNow()));
        Assert.NotEqual(startedAt, await StartedAtAsync(restarted));
        Assert.Equal("READY", await ListedAsync(restarted, received));
        await AssertErrorAsync(restarted, Replacements, new { lostCardUid = received }, HttpStatusCode.NotFound, "card_not_in_simulator");

        Assert.Null(await ListedAsync(restarted, unsent)); // jamais reçue : la carte est de nouveau à remplacer
        var again = await OkAsync(restarted, HttpMethod.Post, Replacements, new { lostCardUid = unsent, newCardUid = forgotten });
        Assert.Equal(("CARD_ISSUE, RECONSTITUTION, NEW_CARD_FEE", false), (Describe(again), again.GetProperty("resumed").GetBoolean()));
        await SyncAsync(restarted);
        Assert.Equal([SaleTypes.CardIssue, SaleTypes.Reconstitution, SaleTypes.NewCardFee],
            (await DemoSalesAsync(restartedFactory)).Where(s => s.SaleNumber > last).Select(s => s.Type));
        Assert.Empty(await DemoAnomaliesSinceAsync(restartedFactory, last));
    }

    // ---------------------------------------------------------------- demandes renvoyées (requestId)

    private const string Cards = "/api/simulator/counter/cards";
    private const string Sales = "/api/simulator/counter/sales";
    private const string Renewals = "/api/simulator/counter/profile-renewals";

    private static async Task<object> SaleRequestAsync(HttpClient client, string uid, Guid? requestId, int amountDelta = 0)
    {
        var quote = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/quotes", new { cardUid = uid, productCode = "RESEAU-30" });
        return new
        {
            requestId, cardUid = uid, productCode = "RESEAU-30",
            expectedAmountMillimes = quote.GetProperty("amountMillimes").GetInt32() + amountDelta,
            expectedLastServiceDay = quote.GetProperty("lastServiceDay").GetString(),
        };
    }

    /// <summary>
    /// Envoie six fois la même demande pendant que le guichet est occupé : toutes attendent son verrou avant que la première
    /// n'aboutisse (un contrôle de l'identifiant fait avant ce verrou les laisserait toutes passer).
    /// </summary>
    private async Task<JsonElement[]> SendTogetherAsync(HttpClient client, string url, object body)
    {
        var simulator = ((WebApplicationFactory<Program>)_owned[^1]).Services.GetRequiredService<DevelopmentCounterSimulator>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busy = simulator.RunAsync(async _ => { await release.Task; return true; }, CancellationToken.None);
        var sends = Enumerable.Range(0, 6).Select(_ => OkAsync(client, HttpMethod.Post, url, body)).ToArray();
        await Task.Delay(500);
        Assert.All(sends, s => Assert.False(s.IsCompleted));
        release.SetResult();
        await busy;
        return await Task.WhenAll(sends);
    }

    private static async Task<int> JournalCountAsync(HttpClient client) =>
        (await OkAsync(client, HttpMethod.Get, "/api/simulator/counter/journal")).GetProperty("entries").GetArrayLength();

    private static async Task AssertErrorAsync(HttpClient client, string url, object body, HttpStatusCode status, string error)
    {
        using var resp = await SendAsync(client, HttpMethod.Post, url, body: body);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == status, $"{url}: {(int)resp.StatusCode} {text}");
        using var doc = JsonDocument.Parse(text);
        Assert.Equal(error, doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task SimDemo06_AResentRequest_ReturnsTheOriginalOperation_EvenOffline_AndWritesNothing()
    {
        var (_, client) = Start();
        // Émission sans UID : le renvoi rend la carte déjà émise, pas une seconde carte.
        var issueRequest = new { requestId = Guid.NewGuid(), profileCode = "CIVIL" };
        var issued = await OkAsync(client, HttpMethod.Post, Cards, issueRequest);
        var uid = issued.GetProperty("cardUid").GetString()!;
        var saleRequest = await SaleRequestAsync(client, uid, Guid.NewGuid());
        var sold = await OkAsync(client, HttpMethod.Post, Sales, saleRequest);
        var renewalRequest = new { requestId = Guid.NewGuid(), cardUid = uid, profileCode = "CIVIL" };
        var renewed = await OkAsync(client, HttpMethod.Post, Renewals, renewalRequest);
        foreach (var outcome in new[] { issued.GetProperty("outcome"), sold, renewed })
        {
            Assert.True(outcome.GetProperty("succeeded").GetBoolean(), outcome.ToString());
            Assert.False(outcome.GetProperty("duplicate").GetBoolean());
        }
        await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        await OkAsync(client, HttpMethod.Put, "/api/simulator/counter/network", new { online = false });

        var issuedAgain = await OkAsync(client, HttpMethod.Post, Cards, issueRequest);
        Assert.Equal(uid, issuedAgain.GetProperty("cardUid").GetString());
        // Même contenu écrit autrement (casse, espaces) : c'est la même demande.
        var renewedAgain = await OkAsync(client, HttpMethod.Post, Renewals, new { renewalRequest.requestId, cardUid = $" {uid.ToLowerInvariant()} ", profileCode = " civil " });
        var soldAgain = await OkAsync(client, HttpMethod.Post, Sales, saleRequest);
        foreach (var (first, again) in new[] { (issued.GetProperty("outcome"), issuedAgain.GetProperty("outcome")), (sold, soldAgain), (renewed, renewedAgain) })
        {
            Assert.True(again.GetProperty("succeeded").GetBoolean(), again.ToString());
            Assert.True(again.GetProperty("duplicate").GetBoolean(), again.ToString());
            Assert.Equal(first.GetProperty("sale").GetProperty("lineHash").GetString(), again.GetProperty("sale").GetProperty("lineHash").GetString());
            Assert.Equal("Accepted", again.GetProperty("sale").GetProperty("upload").GetString()); // état d'envoi actuel
        }

        Assert.Equal(3, await JournalCountAsync(client));
        var image = await OkAsync(client, HttpMethod.Get, $"/api/simulator/cards/{uid}/image");
        Assert.Equal(2, image.GetProperty("transactionCounter").GetInt64());
        Assert.Single(image.GetProperty("contracts").EnumerateArray());
    }

    [Fact]
    public async Task SimDemo07_SimultaneousSendsOfOneRequest_SellOnce_AndTwoRequests_SellTwice()
    {
        var (_, client) = Start();
        var issue = new { requestId = Guid.NewGuid(), profileCode = "CIVIL" };
        var issues = await SendTogetherAsync(client, Cards, issue);
        var uid = Assert.Single(issues.Select(i => i.GetProperty("cardUid").GetString()!).Distinct());

        var request = await SaleRequestAsync(client, uid, Guid.NewGuid());
        var sales = await SendTogetherAsync(client, Sales, request);
        Assert.Single(sales.Select(s => s.GetProperty("sale").GetProperty("saleNumber").GetInt64()).Distinct());
        Assert.Single(sales, s => !s.GetProperty("duplicate").GetBoolean());
        Assert.Equal(2, await JournalCountAsync(client));

        // Un autre identifiant est une autre vente, même avec un contenu identique.
        var other = await OkAsync(client, HttpMethod.Post, Sales, await SaleRequestAsync(client, uid, Guid.NewGuid()));
        Assert.True(other.GetProperty("succeeded").GetBoolean(), other.ToString());
        Assert.False(other.GetProperty("duplicate").GetBoolean());
        Assert.Equal(3, await JournalCountAsync(client));
    }

    [Fact]
    public async Task SimDemo08_ARequestId_IsRequired_BoundToItsContent_AndARefusalIsNotKept()
    {
        var (_, client) = Start();
        foreach (Guid? missing in new Guid?[] { null, Guid.Empty })
        {
            await AssertErrorAsync(client, Cards, new { requestId = missing, profileCode = "CIVIL" }, HttpStatusCode.BadRequest, "invalid_request_id");
            await AssertErrorAsync(client, Sales, new { requestId = missing, cardUid = "04A1B2C3D4E5F6", productCode = "RESEAU-30", expectedAmountMillimes = 1, expectedLastServiceDay = "2027-01-01" }, HttpStatusCode.BadRequest, "invalid_request_id");
            await AssertErrorAsync(client, Renewals, new { requestId = missing, cardUid = "04A1B2C3D4E5F6", profileCode = "CIVIL" }, HttpStatusCode.BadRequest, "invalid_request_id");
        }

        var issueId = Guid.NewGuid();
        var uid = (await OkAsync(client, HttpMethod.Post, Cards, new { requestId = issueId, profileCode = "CIVIL" })).GetProperty("cardUid").GetString()!;
        await AssertErrorAsync(client, Cards, new { requestId = issueId, profileCode = "CIVIL", cardUid = uid }, HttpStatusCode.Conflict, "request_id_conflict");
        // L'identifiant d'une émission ne vaut pas pour un renouvellement.
        await AssertErrorAsync(client, Renewals, new { requestId = issueId, cardUid = uid, profileCode = "CIVIL" }, HttpStatusCode.Conflict, "request_id_conflict");

        // Refus : rien n'est retenu, la même demande corrigée aboutit.
        var saleId = Guid.NewGuid();
        var refused = await OkAsync(client, HttpMethod.Post, Sales, await SaleRequestAsync(client, uid, saleId, amountDelta: 1));
        Assert.Equal(CounterRefusals.QuoteChanged, refused.GetProperty("refusal").GetString());
        var sold = await OkAsync(client, HttpMethod.Post, Sales, await SaleRequestAsync(client, uid, saleId));
        Assert.True(sold.GetProperty("succeeded").GetBoolean(), sold.ToString());
        Assert.False(sold.GetProperty("duplicate").GetBoolean());
        await AssertErrorAsync(client, Sales, await SaleRequestAsync(client, uid, saleId, amountDelta: 1), HttpStatusCode.Conflict, "request_id_conflict");
        Assert.Equal(2, await JournalCountAsync(client));
    }

    private sealed class TestHostEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Janus.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
