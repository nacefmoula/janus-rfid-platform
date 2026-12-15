using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Features.Simulator;
using Janus.Domain.Sales;
using Janus.Edge.Counter;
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
    private (JanusApiFactory Factory, HttpClient Client) Start(Action<JanusApiFactory>? configure = null)
    {
        var factory = new JanusApiFactory();
        factory.ExtraSettings["CounterAuth:DemoToken"] = DemoCounterToken;
        factory.ExtraSettings["RateLimiting:AdminPermitLimit"] = "10000";
        factory.ExtraSettings["RateLimiting:CardsReadPermitLimit"] = "10000";
        configure?.Invoke(factory);
        _owned.Add(factory);
        var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddSingleton(sp => new CounterSimulatorPlatformFactory(token =>
                new HttpCounterPlatform(((TestServer)sp.GetRequiredService<IServer>()).CreateClient(), token)))));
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

        // Relancé, le passage ne refait rien : la carte perdue est déjà remplacée.
        var again = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/replacements", new { lostCardUid = lostUid });
        Assert.Equal(CounterRefusals.AlreadyReplaced, Assert.Single(again.GetProperty("outcomes").EnumerateArray()).GetProperty("refusal").GetString());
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
