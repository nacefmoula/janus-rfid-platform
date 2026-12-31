using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Features.Simulator;
using Janus.Domain.EdgeSync;
using Janus.Domain.Subscriptions;
using Janus.Edge.Counter;
using Janus.Edge.Hardware;
using Janus.Edge.Upload;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.3a — Borne de démonstration <c>TERMINAL-DEMO-01</c> hébergée par l'API (décision R8) : route montée dans les mêmes
/// conditions que le guichet de démonstration, administrateur seulement ; la borne lit et écrit les cartes virtuelles du guichet,
/// applique la règle en 6 étapes, puis envoie le passage par la vraie route des lots avec son jeton.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class TerminalSimulatorTests : IAsyncDisposable
{
    private const string PassagesUrl = "/api/simulator/terminal/passages";
    private static string DemoCounterToken => Environment.GetEnvironmentVariable("COUNTER_DEMO_TOKEN") ?? "dev-counter-token-change-me";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly List<IAsyncDisposable> _owned = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var owned in Enumerable.Reverse(_owned))
            await owned.DisposeAsync();
    }

    /// <summary>Plateforme de la borne avec une coupure réseau simulée.</summary>
    private sealed class SwitchableEdgePlatform(ITerminalPlatform inner) : ITerminalPlatform
    {
        public bool Offline { get; set; }

        public bool Refusing { get; set; }

        public Task<IReadOnlyList<EdgeUploadResult>> SendBatchAsync(Guid batchId, long listVersion, IReadOnlyList<EdgeBatchEventBody> events, CancellationToken cancellationToken)
        {
            if (Offline) throw new EdgePlatformUnavailableException();
            if (Refusing) throw new EdgePlatformException(401, "invalid_token");
            return inner.SendBatchAsync(batchId, listVersion, events, cancellationToken);
        }

        public Task<IReadOnlyList<PassPassageAnswer>> SendPassesAsync(IReadOnlyList<PassPassageBody> events, CancellationToken cancellationToken)
        {
            if (Offline) throw new EdgePlatformUnavailableException();
            if (Refusing) throw new EdgePlatformException(401, "invalid_token");
            return inner.SendPassesAsync(events, cancellationToken);
        }

        /// <summary>Document servi à la place des vraies listes : un faux, ou un ancien rejoué.</summary>
        public string? ForgedLists { get; set; }

        public async Task<string> GetListsAsync(CancellationToken cancellationToken)
        {
            if (Offline) throw new EdgePlatformUnavailableException();
            return ForgedLists ?? await inner.GetListsAsync(cancellationToken);
        }
    }

    /// <summary>Plateforme de la borne, créée par l'API au premier passage.</summary>
    private sealed class PlatformHolder
    {
        public SwitchableEdgePlatform? Platform { get; set; }

        public bool StartOffline { get; set; }

        public Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>? App { get; set; }
    }

    /// <summary>
    /// API de test avec le guichet et la borne de démonstration ; leurs clients de plateforme passent par le serveur de test
    /// (les vraies routes, sans socket).
    /// </summary>
    private (JanusApiFactory Factory, HttpClient Client, PlatformHolder Holder) Start(Action<JanusApiFactory>? configure = null)
    {
        var factory = new JanusApiFactory();
        factory.ExtraSettings["CounterAuth:DemoToken"] = DemoCounterToken;
        factory.ExtraSettings["RateLimiting:AdminPermitLimit"] = "10000";
        factory.ExtraSettings["RateLimiting:CardsReadPermitLimit"] = "10000";
        configure?.Invoke(factory);
        _owned.Add(factory);
        var holder = new PlatformHolder();
        var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddSingleton(sp => new CounterSimulatorPlatformFactory(token =>
                new HttpCounterPlatform(((TestServer)sp.GetRequiredService<IServer>()).CreateClient(), token)));
            services.AddSingleton(sp => new TerminalSimulatorPlatformFactory(token => holder.Platform = new SwitchableEdgePlatform(
                new HttpEdgePlatform(((TestServer)sp.GetRequiredService<IServer>()).CreateClient(), token, DevelopmentTerminalSimulator.SoftwareVersion))
            { Offline = holder.StartOffline }));
        }));
        _owned.Add(app);
        holder.App = app;
        return (factory, app.CreateClient(), holder);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string? token = null, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (token is not null || !client.DefaultRequestHeaders.Contains("X-Janus-Csrf")) // un compte connecté a sa session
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

    private static Task<JsonElement> TapAsync(HttpClient client, string uid, string? sectionSource = null) =>
        OkAsync(client, HttpMethod.Post, PassagesUrl, new { cardUid = uid, lineId = "L1", sectionId = "S1", sectionSource });

    /// <summary>
    /// Émet une carte civile au guichet de démonstration ; avec <paramref name="sell"/>, lui vend l'abonnement réseau 30 jours.
    /// Les ventes sont ensuite envoyées à la plateforme (la carte y existe alors).
    /// </summary>
    private static async Task<string> IssueAsync(HttpClient client, bool sell = true)
    {
        var issued = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/cards", new { requestId = Guid.NewGuid(), profileCode = "CIVIL" });
        Assert.True(issued.GetProperty("outcome").GetProperty("succeeded").GetBoolean(), issued.ToString());
        var uid = issued.GetProperty("cardUid").GetString()!;
        if (!sell)
            return await SyncAsync(client, uid);
        var quote = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/quotes", new { cardUid = uid, productCode = "RESEAU-30" });
        var sale = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sales", new
        {
            requestId = Guid.NewGuid(), cardUid = uid, productCode = "RESEAU-30",
            expectedAmountMillimes = quote.GetProperty("amountMillimes").GetInt32(),
            expectedLastServiceDay = quote.GetProperty("lastServiceDay").GetString(),
        });
        Assert.True(sale.GetProperty("succeeded").GetBoolean(), sale.ToString());
        return await SyncAsync(client, uid);
    }

    private static async Task<string> SyncAsync(HttpClient client, string uid)
    {
        var sync = await OkAsync(client, HttpMethod.Post, "/api/simulator/counter/sync");
        Assert.Equal("UpToDate", sync.GetProperty("status").GetString());
        return uid;
    }

    private static async Task<EdgePassage> PassageAsync(JanusApiFactory factory, Guid? eventId = null, string? uid = null)
    {
        await using var db = factory.CreateDbContext();
        var query = db.EdgePassages.AsNoTracking().Where(p => p.TerminalId == DevelopmentTerminalSimulator.TerminalCode);
        if (uid is not null)
            query = query.Where(p => p.CardUid == uid);
        if (eventId is not null)
            query = query.Where(p => p.EventId == eventId);
        return await query.OrderByDescending(p => p.Id).FirstAsync();
    }

    private static async Task<int> CardCounterAsync(HttpClient client, string uid) =>
        (await OkAsync(client, HttpMethod.Get, $"/api/simulator/cards/{uid}/image")).GetProperty("transactionCounter").GetInt32();

    // ---------------------------------------------------------------- tests

    [Fact]
    public async Task TermSim01_WithoutSimulationKeys_TheRouteDoesNotExist_AndOtherwiseItIsAdminOnly()
    {
        var body = new { cardUid = "04A1B2C3D4E5F6", lineId = "L1", sectionId = "S1" };
        var (_, without, _) = Start(f => f.ExtraSettings["CardSecurity:Mode"] = null);
        // Un corps invalide donnerait 400 si la route existait ; une route absente répond 404 sans code d'erreur JSON.
        using (var absent = await SendAsync(without, HttpMethod.Post, PassagesUrl, body: new { cardUid = "zz", lineId = "L1", sectionId = "S1" }))
        {
            Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
            Assert.DoesNotContain("error", await absent.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        using (var absentValid = await SendAsync(without, HttpMethod.Post, PassagesUrl, body: body))
        {
            Assert.Equal(HttpStatusCode.NotFound, absentValid.StatusCode);
            Assert.DoesNotContain("card_not_in_simulator", await absentValid.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var (_, client, _) = Start();
        using (var terminal = await SendAsync(client, HttpMethod.Post, PassagesUrl, JanusApiFactory.TerminalToken, body))
            Assert.Equal(HttpStatusCode.Forbidden, terminal.StatusCode);
        using (var counter = await SendAsync(client, HttpMethod.Post, PassagesUrl, DemoCounterToken, body))
            Assert.Equal(HttpStatusCode.Forbidden, counter.StatusCode);
        using var anonymous = await client.PostAsJsonAsync(new Uri(PassagesUrl, UriKind.Relative), body);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task TermSim02_ASubscriptionSoldAtTheCounter_IsAccepted_WrittenOnTheCard_AndSentThroughTheRealBatchRoute()
    {
        var (factory, client, _) = Start();
        var uid = await IssueAsync(client);
        var counterBefore = await CardCounterAsync(client, uid);

        var tap = await TapAsync(client, uid);

        Assert.Equal("TERMINAL-DEMO-01", tap.GetProperty("terminalCode").GetString());
        Assert.Equal("ACCEPTED", tap.GetProperty("decision").GetString());
        Assert.Equal(SubscriptionValidationReasons.SubscriptionValid, tap.GetProperty("reason").GetString());
        Assert.True(tap.GetProperty("signal").GetProperty("accepted").GetBoolean());
        Assert.Equal(0, tap.GetProperty("contractIndex").GetInt32());
        Assert.Equal("COUNTER-DEMO-01", tap.GetProperty("contractSale").GetProperty("counterCode").GetString());
        Assert.Equal(counterBefore + 1, tap.GetProperty("cardTransactionCounter").GetInt32());
        Assert.Equal(counterBefore + 1, await CardCounterAsync(client, uid));
        Assert.Equal(EdgeEventResults.Recorded, tap.GetProperty("upload").GetProperty("result").GetString());
        Assert.Empty(tap.GetProperty("upload").GetProperty("anomalies").EnumerateArray());
        Assert.Equal(0, tap.GetProperty("unsent").GetInt32());
        Assert.False(tap.TryGetProperty("balanceMillimes", out _));

        // Reçu par la vraie route, sous l'identité de la borne : sceau de la carte vérifié, aucune anomalie.
        var passage = await PassageAsync(factory, uid: uid);
        Assert.Equal(tap.GetProperty("sequence").GetInt64(), passage.Sequence);
        Assert.Equal("CONFIRMED", passage.Status);
        Assert.Equal("ACCEPTED", passage.EdgeDecision);
        Assert.Equal("GPS", passage.SectionSource);
        Assert.Equal(factory.SimulatedTime.GetUtcNow().ToUnixTimeSeconds(), passage.ListVersion);
        await using var db = factory.CreateDbContext();
        Assert.Empty(await db.EdgeAnomalies.AsNoTracking().Where(a => a.EventId == passage.EventId).ToListAsync());
        var batch = await db.EdgeBatches.AsNoTracking().SingleAsync(b => b.BatchId == passage.BatchId);
        Assert.Equal("TERMINAL-DEMO-01", batch.TerminalId);
        Assert.Equal(1, batch.EventCount);
    }

    [Fact]
    public async Task TermSim02b_TheStatistics_NameTheProduct_OnceTheSaleHasReachedThePlatform()
    {
        var (_, client, _) = Start();
        var uid = await IssueAsync(client);
        await TapAsync(client, uid);
        const string passages = "/api/organizations/DEMO-TRANSIT/passages";
        var statistics = await OkAsync(client, HttpMethod.Get, $"{passages}/statistics?product=RESEAU-30&line=L1");
        Assert.True(statistics.GetProperty("accepted").GetInt32() >= 1);
        Assert.Equal("RESEAU-30", Assert.Single(statistics.GetProperty("products").EnumerateArray()).GetProperty("productCode").GetString());
        var live = await OkAsync(client, HttpMethod.Get, $"{passages}/live");
        Assert.Contains(live.GetProperty("terminals").EnumerateArray(), t => t.GetProperty("terminalCode").GetString() == DevelopmentTerminalSimulator.TerminalCode);
        Assert.Contains(live.GetProperty("recent").EnumerateArray(), r => r.GetProperty("cardEnd").GetString() == uid[^4..] && r.GetProperty("productCode").GetString() == "RESEAU-30");
    }

    [Fact]
    public async Task TermSim03_ASecondTapWithinAMinute_IsRefusedWithoutWritingTheCard_ThenAcceptedTwoMinutesLater()
    {
        var (factory, client, _) = Start();
        var uid = await IssueAsync(client);
        await TapAsync(client, uid);
        var counter = await CardCounterAsync(client, uid);

        var again = await TapAsync(client, uid);
        Assert.Equal("REJECTED", again.GetProperty("decision").GetString());
        Assert.Equal(SubscriptionValidationReasons.AlreadyValidated, again.GetProperty("reason").GetString());
        Assert.False(again.GetProperty("signal").GetProperty("accepted").GetBoolean());
        Assert.Equal(JsonValueKind.Null, again.GetProperty("cardTransactionCounter").ValueKind);
        Assert.Equal(counter, await CardCounterAsync(client, uid));
        Assert.Equal(EdgeEventResults.Recorded, again.GetProperty("upload").GetProperty("result").GetString());
        Assert.Equal("FINAL", (await PassageAsync(factory, uid: uid)).Status);

        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(2));
        var later = await TapAsync(client, uid, "DRIVER");
        Assert.Equal("ACCEPTED", later.GetProperty("decision").GetString());
        Assert.Equal(counter + 1, await CardCounterAsync(client, uid));
        Assert.Equal("DRIVER", (await PassageAsync(factory, uid: uid)).SectionSource);
    }

    [Fact]
    public async Task TermSim04_ACardWithoutSubscription_IsRefused()
    {
        var (_, client, _) = Start();
        var uid = await IssueAsync(client, sell: false);
        var tap = await TapAsync(client, uid);
        Assert.Equal("REJECTED", tap.GetProperty("decision").GetString());
        Assert.Equal(SubscriptionValidationReasons.NoSubscription, tap.GetProperty("reason").GetString());
        Assert.Equal(EdgeEventResults.Recorded, tap.GetProperty("upload").GetProperty("result").GetString());
    }

    [Fact]
    public async Task TermSim05_ACardDeclaredLost_IsOpposedAtTheTerminal()
    {
        var (_, client, _) = Start();
        var uid = await IssueAsync(client);
        Assert.Equal("ACCEPTED", (await TapAsync(client, uid)).GetProperty("decision").GetString());

        using (var declared = await SendAsync(client, HttpMethod.Post, $"/api/cards/{uid}/loss-declarations", body: new { reason = "LOST", requestId = Guid.NewGuid() }))
            Assert.Equal(HttpStatusCode.Created, declared.StatusCode);
        var tap = await TapAsync(client, uid);
        Assert.Equal("REJECTED", tap.GetProperty("decision").GetString());
        Assert.Equal(SubscriptionValidationReasons.CardOpposed, tap.GetProperty("reason").GetString());
        // Refus de la borne : la plateforme l'enregistre sans anomalie (OPPOSED_AT_EVENT_TIME ne vise qu'un passage accepté).
        Assert.Equal(EdgeEventResults.Recorded, tap.GetProperty("upload").GetProperty("result").GetString());
    }

    [Fact]
    public async Task TermSim06_ARevokedCard_IsOpposedAtTheTerminal()
    {
        var (_, client, _) = Start();
        var uid = await IssueAsync(client);
        using (var revoke = await SendAsync(client, HttpMethod.Put, $"/api/cards/{uid}", body: new { status = "Revoked", reason = "Fraude" }))
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        var tap = await TapAsync(client, uid);
        Assert.Equal("REJECTED", tap.GetProperty("decision").GetString());
        Assert.Equal(SubscriptionValidationReasons.CardOpposed, tap.GetProperty("reason").GetString());
    }

    [Theory]
    [InlineData("04ZZ", "L1", "S1", null, HttpStatusCode.BadRequest, "invalid_card_uid")]
    [InlineData("04A1B2C3D4E5F6", "", "S1", null, HttpStatusCode.BadRequest, "invalid_boarding")]
    [InlineData("04A1B2C3D4E5F6", "L1", "S 1", null, HttpStatusCode.BadRequest, "invalid_boarding")]
    [InlineData("04A1B2C3D4E5F6", "LIGNE-BEAUCOUP-TROP-LONGUE", "S1", null, HttpStatusCode.BadRequest, "invalid_boarding")]
    [InlineData("04A1B2C3D4E5F6", "L1", "S1", "WIFI", HttpStatusCode.BadRequest, "invalid_section_source")]
    [InlineData("04A1B2C3D4E5F6", "L1", "S1", "gps", HttpStatusCode.NotFound, "card_not_in_simulator")]
    public async Task TermSim07_InvalidInputs_AndCardsNotIssuedByTheDemoCounter_AreRefused(
        string uid, string line, string section, string? source, HttpStatusCode expected, string error)
    {
        var (_, client, _) = Start();
        using var resp = await SendAsync(client, HttpMethod.Post, PassagesUrl, body: new { cardUid = uid, lineId = line, sectionId = section, sectionSource = source });
        Assert.Equal(expected, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(error, doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task TermSim07b_ANullBody_IsAnInvalidCardUid()
    {
        var (_, client, _) = Start();
        using var req = new HttpRequestMessage(HttpMethod.Post, PassagesUrl) { Content = new StringContent("null", System.Text.Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        using var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal("invalid_card_uid", doc.RootElement.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("TerminalAuth:DemoToken", "terminal_simulator_unavailable")]
    [InlineData("CounterAuth:DemoToken", "counter_simulator_unavailable")]
    public async Task TermSim07c_AnUnenrolledDemoTerminalOrCounter_IsUnavailable(string missingToken, string error)
    {
        var (_, client, _) = Start(f => f.ExtraSettings[missingToken] = null);
        using var resp = await SendAsync(client, HttpMethod.Post, PassagesUrl, body: new { cardUid = "04A1B2C3D4E5F6", lineId = "L1", sectionId = "S1" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(error, doc.RootElement.GetProperty("error").GetString());
        Assert.Contains("DemoToken", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TermSim07d_ABatchRefusedByThePlatform_IsReportedAs502_WithItsStatusAndCode()
    {
        var (_, client, holder) = Start();
        var uid = await IssueAsync(client);
        await TapAsync(client, uid);
        holder.Platform!.Refusing = true;

        using var resp = await SendAsync(client, HttpMethod.Post, PassagesUrl, body: new { cardUid = uid, lineId = "L1", sectionId = "S1" });

        Assert.Equal(HttpStatusCode.BadGateway, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal("platform_refused", doc.RootElement.GetProperty("error").GetString());
        Assert.Equal(401, doc.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("invalid_token", doc.RootElement.GetProperty("platformError").GetString());
    }

    [Fact]
    public void TermSim07e_TheUnavailableException_KeepsItsMessageAndCause()
    {
        var cause = new InvalidOperationException("cause");
        Assert.NotNull(new TerminalSimulatorUnavailableException().Message);
        Assert.Equal("m", new TerminalSimulatorUnavailableException("m").Message);
        Assert.Same(cause, new TerminalSimulatorUnavailableException("m", cause).InnerException);
    }

    [Fact]
    public async Task TermSim08_AfterARestart_TheSequenceResumesAtTheLastReceivedPassage_WithoutAGap()
    {
        var (_, client, _) = Start();
        var first = await TapAsync(client, await IssueAsync(client));
        var sequence = first.GetProperty("sequence").GetInt64();

        var (restarted, client2, _) = Start();
        var lastReceived = (await PassageAsync(restarted)).Sequence; // un autre client a pu envoyer entre-temps
        var resumed = await TapAsync(client2, await IssueAsync(client2));

        Assert.True(lastReceived >= sequence);
        Assert.Equal(lastReceived + 1, resumed.GetProperty("sequence").GetInt64());
        Assert.DoesNotContain(EdgeAnomalyTypes.TerminalSequenceGap, resumed.GetProperty("upload").GetProperty("anomalies").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task TermSim09_WhenThePlatformIsUnreachable_ThePassageWaits_AndLeavesWithTheNextOne()
    {
        var (factory, client, holder) = Start();
        var first = await IssueAsync(client);
        var second = await IssueAsync(client);
        Assert.Equal("ACCEPTED", (await TapAsync(client, first)).GetProperty("decision").GetString());

        holder.Platform!.Offline = true;
        var waiting = await TapAsync(client, second);
        Assert.Equal("ACCEPTED", waiting.GetProperty("decision").GetString()); // la borne décide seule, carte en main
        Assert.Equal(JsonValueKind.Null, waiting.GetProperty("upload").ValueKind);
        Assert.Equal(1, waiting.GetProperty("unsent").GetInt32());
        await using (var db = factory.CreateDbContext())
            Assert.False(await db.EdgePassages.AnyAsync(p => p.CardUid == second));

        holder.Platform.Offline = false;
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(2));
        var next = await TapAsync(client, first);
        Assert.Equal(0, next.GetProperty("unsent").GetInt32());
        Assert.Equal(EdgeEventResults.Recorded, next.GetProperty("upload").GetProperty("result").GetString());
        var sent = await PassageAsync(factory, uid: second);
        Assert.Equal(waiting.GetProperty("sequence").GetInt64(), sent.Sequence);
        Assert.Equal(sent.Sequence + 1, (await PassageAsync(factory, uid: first)).Sequence);
    }

    [Fact]
    public async Task TermSim09b_ForgedLists_AreNeverApplied_TheLastGoodOnesStay()
    {
        var (factory, client, holder) = Start();
        var uid = await IssueAsync(client);
        Assert.Equal("ACCEPTED", (await TapAsync(client, uid)).GetProperty("decision").GetString());
        var version = (await PassageAsync(factory, uid: uid)).ListVersion;

        // Quelqu'un sur le réseau veut bloquer cette carte : ses listes ne sont pas signées par la plateforme.
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(2));
        var now = factory.SimulatedTime.GetUtcNow().ToUnixTimeSeconds();
        holder.Platform!.ForgedLists = Janus.Domain.EdgeSync.SignedLists.Sign(new Janus.Domain.EdgeSync.EquipmentLists("DEMO-TRANSIT", now, now, [uid], [], [], "Africa/Tunis", 180), key);
        Assert.Equal("ACCEPTED", (await TapAsync(client, uid)).GetProperty("decision").GetString());
        await using var db = factory.CreateDbContext();
        Assert.Equal(version, await db.EdgePassages.AsNoTracking().Where(p => p.CardUid == uid).MaxAsync(p => p.ListVersion));

        // Une borne qui n'a encore jamais reçu de vraies listes ne décide rien.
        var (_, fresh, freshHolder) = Start();
        var card = await IssueAsync(fresh);
        freshHolder.StartOffline = true;
        using var refused = await SendAsync(fresh, HttpMethod.Post, PassagesUrl, body: new { cardUid = card, lineId = "L1", sectionId = "S1" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
    }

    // ---- ADR-022 : titres QR devant la borne ----

    private const string PassesUrl = "/api/simulator/terminal/passes";
    private const string ScansUrl = "/api/simulator/terminal/pass-passages";

    /// <summary>API et responsable connecté de la société de démonstration : les titres ne sont montrés qu'à leur société.</summary>
    private async Task<(JanusApiFactory Factory, HttpClient Client, PlatformHolder Holder)> StartAsManagerAsync()
    {
        var (factory, _, holder) = Start();
        await using var db = factory.CreateDbContext();
        var organization = await db.Organizations.Where(o => o.Code == "DEMO-TRANSIT").Select(o => o.Id).SingleAsync();
        var account = await AccountSessionClient.CreateAccountAsync(factory, Janus.Domain.Accounts.AccountRoles.Manager, organization);
        return (factory, await AccountSessionClient.SignInAsync(holder.App!, account.Login), holder);
    }

    /// <summary>Un titre réseau, commencé aujourd'hui, au nom d'un voyageur créé par <paramref name="createdBy"/>.</summary>
    private static async Task<long> PassAsync(JanusApiFactory factory, string createdBy = Janus.Api.Features.Demo.DemoActivitySeeder.Actor)
    {
        var now = factory.SimulatedTime.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        await using var db = factory.CreateDbContext();
        var organization = await db.Organizations.Where(o => o.Code == "DEMO-TRANSIT").Select(o => o.Id).SingleAsync();
        var holder = new Janus.Domain.Holders.Holder
        {
            OrganizationId = organization, RequestId = Guid.NewGuid(), LastName = "Trabelsi", FirstName = "Sami", BirthDate = new DateOnly(1990, 1, 1), IdentityRevision = 1, CreatedBy = createdBy, CreatedAt = now
        };
        db.Holders.Add(holder);
        await db.SaveChangesAsync();
        var application = new Janus.Domain.OnlineSales.SubscriptionApplication
        {
            OrganizationId = organization, HolderId = holder.Id, RequestId = Guid.NewGuid(), ProductId = await db.Products.Where(p => p.OrganizationId == organization && p.Code == "RESEAU-30").Select(p => p.Id).SingleAsync(),
            ProfileId = await db.Profiles.Where(p => p.OrganizationId == organization && p.Code == "CIVIL").Select(p => p.Id).SingleAsync(), RequestedFirstDay = today,
            Status = Janus.Domain.OnlineSales.ApplicationStatuses.Issued, PriceMillimes = 60_000, GridVersion = 1, CreatedAt = now
        };
        db.SubscriptionApplications.Add(application);
        await db.SaveChangesAsync();
        var pass = new Janus.Domain.Passes.DigitalPass
        {
            OrganizationId = organization, HolderId = holder.Id, ApplicationId = application.Id, ProductCode = "RESEAU-30", ProfileCode = "CIVIL", ProfileNature = "CIVIL", Variant = "ALL_DAYS", Perimeter = "*",
            FirstServiceDay = today, LastServiceDay = today.AddDays(3_000), AmountMillimes = 60_000, GridVersion = 1, SoldOn = today, CreatedAt = now
        };
        db.DigitalPasses.Add(pass);
        await db.SaveChangesAsync();
        return pass.Id;
    }

    private static async Task<(bool Accepted, string Reason, bool CheckPhoto, bool Received, int Unsent)> ScanAsync(HttpClient client, long passId, string presentation = "PHONE")
    {
        var result = await OkAsync(client, HttpMethod.Post, ScansUrl, new { passId, presentation, lineId = "L1", sectionId = "S1" });
        var signal = result.GetProperty("signal");
        return (signal.GetProperty("accepted").GetBoolean(), signal.GetProperty("reason").GetString()!, signal.GetProperty("checkPhoto").GetBoolean(),
            result.GetProperty("received").GetBoolean(), result.GetProperty("unsent").GetInt32());
    }

    [Fact]
    public async Task TermSim12_EachWayToShowAPass_GetsItsLight_AndASecondPassageIsRefusedForTenMinutes()
    {
        var (factory, client, _) = await StartAsManagerAsync();
        var passId = await PassAsync(factory);
        var shown = (await OkAsync(client, HttpMethod.Get, PassesUrl)).EnumerateArray().Single(p => p.GetProperty("passId").GetInt64() == passId);
        Assert.Equal("Sami T.", shown.GetProperty("displayName").GetString());

        Assert.Equal((false, "FORGED", false, true, 0), await ScanAsync(client, passId, "FORGED"));
        Assert.Equal((false, "STALE", false, true, 0), await ScanAsync(client, passId, "SCREENSHOT"));
        Assert.Equal((false, "WRONG_DEVICE", false, true, 0), await ScanAsync(client, passId, "COPY"));
        Assert.Equal((true, "VALID", false, true, 0), await ScanAsync(client, passId));
        Assert.Equal((false, "ALREADY_USED", false, true, 0), await ScanAsync(client, passId));
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal((true, "VALID", true, true, 0), await ScanAsync(client, passId, "PAPER"));

        await using var db = factory.CreateDbContext();
        var stored = await db.PassPassages.AsNoTracking().Where(p => p.PassId == passId).OrderBy(p => p.Id).ToListAsync();
        Assert.Equal(["STALE", "WRONG_DEVICE", "VALID", "ALREADY_USED", "VALID"], stored.Select(p => p.Reason)); // un titre faux n'accuse personne
        Assert.All(stored, p => Assert.Equal(DevelopmentTerminalSimulator.TerminalCode, p.TerminalId));
    }

    [Fact]
    public async Task TermSim13_WithoutANetwork_ThePassIsStillDecided_ThenSent()
    {
        var (factory, client, holder) = await StartAsManagerAsync();
        var (first, second) = (await PassAsync(factory), await PassAsync(factory));
        Assert.Equal((true, "VALID", false, true, 0), await ScanAsync(client, first));
        holder.Platform!.Offline = true;
        Assert.Equal((true, "VALID", false, false, 1), await ScanAsync(client, second));
        holder.Platform.Offline = false;
        Assert.Equal((false, "ALREADY_USED", false, true, 0), await ScanAsync(client, second));
        await using var db = factory.CreateDbContext();
        Assert.Equal(2, await db.PassPassages.CountAsync(p => p.PassId == second));
    }

    [Fact]
    public async Task TermSim14_ARealTraveller_IsNeverUsed_AndBadRequestsAreRefused()
    {
        var (factory, client, holder) = await StartAsManagerAsync();
        var real = await PassAsync(factory, createdBy: "agent@janus.tn");
        Assert.DoesNotContain((await OkAsync(client, HttpMethod.Get, PassesUrl)).EnumerateArray(), p => p.GetProperty("passId").GetInt64() == real);
        async Task RefusedAsync(object body, HttpStatusCode status, string error)
        {
            using var response = await SendAsync(client, HttpMethod.Post, ScansUrl, body: body);
            Assert.Equal(status, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(error, doc.RootElement.GetProperty("error").GetString());
        }
        await RefusedAsync(new { passId = real, presentation = "PHONE", lineId = "L1", sectionId = "S1" }, HttpStatusCode.NotFound, "pass_not_in_simulator");
        await RefusedAsync(new { passId = real, presentation = "FAX", lineId = "L1", sectionId = "S1" }, HttpStatusCode.BadRequest, "invalid_presentation");
        await RefusedAsync(new { passId = real, presentation = "PHONE", lineId = "", sectionId = "S1" }, HttpStatusCode.BadRequest, "invalid_boarding");
        await using (var db = factory.CreateDbContext())
            Assert.False(await db.PassCredentials.AnyAsync(c => c.PassId == real));

        using var platform = holder.App!.CreateClient();
        Assert.Empty((await OkAsync(platform, HttpMethod.Get, PassesUrl)).EnumerateArray()); // un jeton sans société
        using var terminal = await SendAsync(platform, HttpMethod.Get, PassesUrl, JanusApiFactory.TerminalToken);
        Assert.Equal(HttpStatusCode.Forbidden, terminal.StatusCode);
        var (_, without, _) = Start(f => f.ExtraSettings["CardSecurity:Mode"] = null);
        using var absent = await SendAsync(without, HttpMethod.Get, PassesUrl);
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
    }

    // ---- lot 6C : mémoire durable de la borne ----

    /// <summary>API avec le fichier de la borne et, à côté, la clé des listes : comme en service, elle ne change pas d'un démarrage à l'autre.</summary>
    private (JanusApiFactory Factory, HttpClient Client, PlatformHolder Holder) StartOnDisk(string path)
    {
        var keyPath = Path.Combine(Path.GetDirectoryName(path)!, "lists.key");
        if (!File.Exists(keyPath))
        {
            using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
            File.WriteAllText(keyPath, key.ExportPkcs8PrivateKeyPem());
        }
        return Start(f =>
        {
            f.ExtraSettings[DevelopmentTerminalSimulator.JournalPathKey] = path;
            f.ExtraSettings["EquipmentTls:ListSigningKeyPath"] = keyPath;
        });
    }

    /// <summary>Éteint toutes les API de ce test : le fichier de la borne se ferme.</summary>
    private async Task StopAsync()
    {
        await DisposeAsync();
        _owned.Clear();
    }

    [Fact]
    public async Task TermSim11_APassageNotSentYet_SurvivesARestart_AndLeavesWithTheNextOne()
    {
        var directory = Directory.CreateTempSubdirectory("janus-terminal-");
        try
        {
            var path = Path.Combine(directory.FullName, "terminal-demo-01.db");
            var (before, client, holder) = StartOnDisk(path);
            var first = await IssueAsync(client);
            var second = await IssueAsync(client);
            long received;
            await using (var db = before.CreateDbContext())
                received = await db.EdgePassages.Where(p => p.TerminalId == DevelopmentTerminalSimulator.TerminalCode).MaxAsync(p => (long?)p.Sequence) ?? 0;
            // Disque neuf : la suite reprend au dernier passage reçu par la plateforme.
            Assert.Equal(received + 1, (await TapAsync(client, first)).GetProperty("sequence").GetInt64());
            holder.Platform!.Offline = true;
            var waiting = await TapAsync(client, second);
            Assert.Equal(1, waiting.GetProperty("unsent").GetInt32());
            await StopAsync();

            var (factory, restarted, _) = StartOnDisk(path);
            var next = await TapAsync(restarted, await IssueAsync(restarted));

            Assert.Equal(0, next.GetProperty("unsent").GetInt32());
            Assert.Equal(EdgeEventResults.Recorded, next.GetProperty("upload").GetProperty("result").GetString());
            var sent = await PassageAsync(factory, uid: second);
            Assert.Equal(waiting.GetProperty("sequence").GetInt64(), sent.Sequence);
            Assert.Equal("CONFIRMED", sent.Status);
            Assert.Equal(sent.Sequence + 1, next.GetProperty("sequence").GetInt64());
        }
        finally
        {
            await StopAsync();
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TermSim12_RestartedWithoutNetwork_TheTerminalDecidesWithTheListsItKept()
    {
        var directory = Directory.CreateTempSubdirectory("janus-terminal-");
        try
        {
            var path = Path.Combine(directory.FullName, "terminal-demo-01.db");
            var (_, client, _) = StartOnDisk(path);
            await TapAsync(client, await IssueAsync(client));
            await StopAsync();

            var (_, restarted, holder) = StartOnDisk(path);
            var uid = await IssueAsync(restarted);
            holder.StartOffline = true;
            var tap = await TapAsync(restarted, uid);

            Assert.Equal("ACCEPTED", tap.GetProperty("decision").GetString());
            Assert.Equal(JsonValueKind.Null, tap.GetProperty("upload").ValueKind);
            Assert.Equal(1, tap.GetProperty("unsent").GetInt32());

            // Rien ne doit rester en attente pour les autres tests : la même base sert à toute la collection.
            holder.Platform!.Offline = false;
            Assert.Equal(0, (await TapAsync(restarted, uid)).GetProperty("unsent").GetInt32());
        }
        finally
        {
            await StopAsync();
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TermSim13_AnUnreadableMemory_StopsTheTerminal_AndIsNeverErased()
    {
        var directory = Directory.CreateTempSubdirectory("janus-terminal-");
        try
        {
            var path = Path.Combine(directory.FullName, "terminal-demo-01.db");
            var damaged = new string('x', 5000);
            await File.WriteAllTextAsync(path, damaged);
            var (_, client, _) = StartOnDisk(path);
            var uid = await IssueAsync(client);

            using var resp = await SendAsync(client, HttpMethod.Post, PassagesUrl, body: new { cardUid = uid, lineId = "L1", sectionId = "S1" });

            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.Equal("terminal_simulator_unavailable", doc.RootElement.GetProperty("error").GetString());
            Assert.Equal(damaged, await File.ReadAllTextAsync(path));
        }
        finally
        {
            await StopAsync();
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void TermSim10_TheBatchEventWriter_MatchesTheContractUsedByTheTestBench()
    {
        var bench = new EdgeBench("TERMINAL-DEMO-01", DateTimeOffset.UtcNow);
        var card = bench.Issue(EdgeBench.NewUid());
        var accepted = bench.Tap(card);
        var refused = bench.Tap(bench.Issue(EdgeBench.NewUid(), contracts: []));
        card.TearOnNextCommit = true;
        var aborted = bench.Tap(card);
        Assert.Equal(EdgeJournalStatus.Aborted, aborted.Status);

        foreach (var entry in new[] { accepted, refused, aborted })
        {
            var written = JsonSerializer.SerializeToElement(EdgeBatchEvents.ToEvent(entry), Web);
            var expected = JsonSerializer.SerializeToElement(EdgeBench.ToEvent(entry), Web);
            Assert.Equal(expected.ToString(), written.ToString());
        }
        Assert.Equal("CONFIRMED", EdgeBatchEvents.ToEvent(accepted).Status);
        Assert.Equal("FINAL", EdgeBatchEvents.ToEvent(refused).Status);

        var inProgress = accepted with { Status = EdgeJournalStatus.InProgress };
        Assert.Throws<InvalidOperationException>(() => EdgeBatchEvents.ToEvent(inProgress));
    }
}
