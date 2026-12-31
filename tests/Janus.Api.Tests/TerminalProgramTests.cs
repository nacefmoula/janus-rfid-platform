using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Configuration;
using Janus.Api.Features.Simulator;
using Janus.Api.Security;
using Janus.Domain.EdgeSync;
using Janus.Domain.Passes;
using Janus.Edge.Counter;
using Janus.Edge.Hardware;
using Janus.Edge.Identity;
using Janus.Edge.Terminal;
using Janus.Edge.Terminal.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Janus.Api.Tests;

/// <summary>
/// ADR-016 — le programme de la borne face à la vraie API, avec les certificats exigés comme en production : mise en service, carte
/// vendue au guichet, passages, renouvellement, blocage et révocation.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class TerminalProgramTests : IAsyncDisposable
{
    private const string Proxy = "172.28.0.10";
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("janus-terminal-api-");
    private readonly JanusApiFactory _factory = new();
    private WebApplicationFactory<Program> _app = null!;
    private HttpClient _client = null!;
    private IHost? _terminal;

    /// <summary>Démarre l'API ; <paramref name="certificates"/> exige les certificats, comme en production.</summary>
    private void OpenApi(bool certificates)
    {
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["CounterAuth:DemoToken"] = Environment.GetEnvironmentVariable("COUNTER_DEMO_TOKEN") ?? "dev-counter-token-change-me",
            [EquipmentTlsConfiguration.RequiredName] = certificates ? "true" : "false", ["ReverseProxy:TrustedProxies"] = Proxy,
            ["RateLimiting:AdminPermitLimit"] = "10000", ["RateLimiting:CardsReadPermitLimit"] = "10000", ["RateLimiting:AnonymousPermitLimit"] = "10000"
        })
            _factory.ExtraSettings[key] = value;
        _app = _factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddTransient<IStartupFilter, FromProxy>();
            services.AddSingleton(sp => new CounterSimulatorPlatformFactory(token => new HttpCounterPlatform(((TestServer)sp.GetRequiredService<IServer>()).CreateClient(), token)));
        }));
        _client = _app.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        _terminal?.Dispose();
        _client?.Dispose();
        if (_app is not null)
            await _app.DisposeAsync();
        await _factory.DisposeAsync();
        _folder.Delete(recursive: true);
    }

    private sealed class FromProxy : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(Proxy);
                return following(context);
            });
            next(app);
        };
    }

    /// <summary>Le proxy : il annonce à l'API le certificat que la borne a présenté.</summary>
    private sealed class ProxyHandler(HttpMessageHandler api, EquipmentIdentity? identity) : DelegatingHandler(api)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (identity is not null)
                request.Headers.TryAddWithoutValidation(ClientCertificate.HeaderName, Uri.EscapeDataString(identity.Certificate.ExportCertificatePem()));
            return base.SendAsync(request, cancellationToken);
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            SendAsync(request, cancellationToken).GetAwaiter().GetResult();
    }

    private async Task<JsonElement> AdminAsync(HttpMethod method, string url, object? body, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        using var response = await _client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{url}: {(int)response.StatusCode} {text}");
        using var document = JsonDocument.Parse(text.Length > 0 ? text : "{}");
        return document.RootElement.Clone();
    }

    private IHost Start(string code)
    {
        _terminal?.Dispose();
        _terminal = TerminalHost.Build(
            [
                "--environment=Development", $"--Terminal:Code={code}", $"--Terminal:Organization={OrganizationDefaults.DemoOrganizationCode}",
                "--Terminal:Platform=https://janus.example:8444", $"--Terminal:DataDirectory={_folder.FullName}", "--Terminal:Hardware=Simulated",
                "--Terminal:Line=L1", "--Terminal:Section=S1"
            ],
            builder =>
            {
                builder.Logging.ClearProviders();
                builder.Services.AddSingleton<Func<EquipmentIdentity?, HttpMessageHandler>>(_ => identity => new ProxyHandler(_app.Server.CreateHandler(), identity));
            });
        TerminalHost.Resume(_terminal.Services);
        return _terminal;
    }

    private T Service<T>() where T : IHostedService => _terminal!.Services.GetServices<IHostedService>().OfType<T>().Single();

    private Task<bool> SyncAsync() => Service<SyncService>().StepAsync(CancellationToken.None);

    private async Task<TerminalSnapshot> TapAsync(string uid)
    {
        var files = _terminal!.Services.GetRequiredService<TerminalFiles>();
        await File.WriteAllTextAsync(files.Field, uid);
        Assert.True(Service<PassageService>().Step());
        File.Delete(files.Field);
        await Task.Delay(PassageService.RemovalDelay + TimeSpan.FromMilliseconds(50));
        Assert.True(Service<PassageService>().Step());
        Service<StatusService>().Step();
        return TerminalSnapshot.Read(files.Status)!;
    }

    /// <summary>Enrôle une borne par la vraie route, l'allume et échange sa clé contre son identité.</summary>
    private async Task<string> EnterServiceAsync()
    {
        var code = "BORNE-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var enrolled = await AdminAsync(HttpMethod.Post, $"/api/organizations/{OrganizationDefaults.DemoOrganizationCode}/terminals", new { code, label = code, type = "TERMINAL" }, HttpStatusCode.Created);
        Start(code);
        Assert.False(await SyncAsync()); // pas encore d'identité
        await _terminal!.Services.GetRequiredService<PlatformConnection>().EnrollAsync(enrolled.GetProperty("token").GetString()!, CancellationToken.None);
        Assert.True(await SyncAsync());
        return code;
    }

    private async Task<EdgePassage> LastPassageAsync(string code)
    {
        await using var db = _factory.CreateDbContext();
        return await db.EdgePassages.AsNoTracking().Where(p => p.TerminalId == code).OrderByDescending(p => p.Sequence).FirstAsync();
    }

    [Fact]
    public async Task TheProgram_EntersService_AndItsPassagesReachThePlatform_WithACertificate()
    {
        OpenApi(certificates: true);
        var code = await EnterServiceAsync();

        // Carte inconnue de la plateforme : refusée, et le refus est quand même remonté.
        var status = await TapAsync("04" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant());
        Assert.Equal((false, "CARD_NOT_AUTHENTICATED"), (status.LastPassage!.Accepted, status.LastPassage.Reason));
        Assert.True(await SyncAsync());
        var passage = await LastPassageAsync(code);
        Assert.Equal((1L, "REJECTED"), (passage.Sequence, passage.EdgeDecision));

        // Renouvellement par la vraie route, puis redémarrage : la borne repart avec sa nouvelle identité.
        var platform = _terminal!.Services.GetRequiredService<PlatformConnection>();
        var first = platform.Identity!.Certificate.Thumbprint;
        await platform.RenewAsync(CancellationToken.None);
        Assert.NotEqual(first, platform.Identity.Certificate.Thumbprint);
        Assert.Equal(1, platform.Identity.LastSequence); // avec un disque neuf, la suite reprendrait après ce passage
        Start(code);
        await Task.Delay(1100); // la version des listes est l'heure de la plateforme, à la seconde
        Assert.True(await SyncAsync());

        // Révoquée, elle ne peut plus rien demander ; ce qu'elle a déjà noté reste dans son journal.
        await AdminAsync(HttpMethod.Post, $"/api/terminals/{code}/revocation", new { reason = "Borne volée" }, HttpStatusCode.OK);
        await TapAsync("08123456");
        Assert.False(await SyncAsync());
        Assert.Equal(1, _terminal!.Services.GetRequiredService<IEventJournal>().UnsentCount);
    }

    [Fact]
    public async Task ADigitalPass_IsDecidedByTheTerminal_AndReachesThePlatform()
    {
        OpenApi(certificates: true);
        var code = await EnterServiceAsync();
        using var key = PassKeys.CreateDemoKey();
        var now = _terminal!.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        // Bien signé, mais d'un titre que cette base ne connaît pas : la borne ouvre, la plateforme le marque.
        var paper = PassTicketFormat.Sign(new PassTicket
        {
            OrganizationCode = OrganizationDefaults.DemoOrganizationCode, CredentialCode = PassTicketFormat.NewCredentialCode(), PassId = 987_654_321, Kind = PassKinds.Paper,
            ProfileNature = "CIVIL", Variant = "ALL_DAYS", FirstServiceDay = today.AddDays(-2), LastServiceDay = today.AddDays(2), ExpiresAt = now.AddDays(2), DisplayName = "Sami T.",
            BirthYear = 1996, Perimeter = PassPerimeter.WholeNetwork
        }, key);
        var files = _terminal.Services.GetRequiredService<TerminalFiles>();
        await File.WriteAllTextAsync(files.Code, paper);
        Assert.True(Service<PassService>().Step());
        Service<StatusService>().Step();
        Assert.Equal((true, "VALID", true), (TerminalSnapshot.Read(files.Status)!.LastPassage!.Accepted, TerminalSnapshot.Read(files.Status)!.LastPassage!.Reason, TerminalSnapshot.Read(files.Status)!.LastPassage!.CheckPhoto));
        Assert.True(await SyncAsync());
        await using var db = _factory.CreateDbContext();
        var passage = await db.PassPassages.AsNoTracking().SingleAsync(p => p.TerminalId == code);
        Assert.Equal((true, "VALID", "UNKNOWN_PASS", "L1", "S1"), (passage.Accepted, passage.Reason, passage.Flag, passage.LineCode, passage.SectionCode));
        Assert.Equal(0, _terminal.Services.GetRequiredService<IPassJournal>().UnsentCount);
    }

    [Fact]
    public async Task ACardSoldAtTheDemoCounter_OpensTheSimulatedTerminal_UntilItIsDeclaredLost()
    {
        OpenApi(certificates: false);
        var code = await EnterServiceAsync();
        var issued = await AdminAsync(HttpMethod.Post, "/api/simulator/counter/cards", new { requestId = Guid.NewGuid(), profileCode = "CIVIL" }, HttpStatusCode.OK);
        var uid = issued.GetProperty("cardUid").GetString()!;
        await AdminAsync(HttpMethod.Post, "/api/simulator/counter/sync", null, HttpStatusCode.OK);
        Assert.Equal("NO_SUBSCRIPTION", (await TapAsync(uid)).LastPassage!.Reason);

        var quote = await AdminAsync(HttpMethod.Post, "/api/simulator/counter/quotes", new { cardUid = uid, productCode = "RESEAU-30" }, HttpStatusCode.OK);
        await AdminAsync(HttpMethod.Post, "/api/simulator/counter/sales", new
        {
            requestId = Guid.NewGuid(), cardUid = uid, productCode = "RESEAU-30",
            expectedAmountMillimes = quote.GetProperty("amountMillimes").GetInt32(), expectedLastServiceDay = quote.GetProperty("lastServiceDay").GetString()
        }, HttpStatusCode.OK);
        await AdminAsync(HttpMethod.Post, "/api/simulator/counter/sync", null, HttpStatusCode.OK);

        var accepted = await TapAsync(uid);
        Assert.True(accepted.LastPassage!.Accepted, accepted.LastPassage.Reason);
        Assert.True(await SyncAsync());
        var passage = await LastPassageAsync(code);
        Assert.Equal(("ACCEPTED", uid, 2L), (passage.EdgeDecision, passage.CardUid, passage.Sequence));
        await using (var db = _factory.CreateDbContext())
            Assert.Equal([], await db.EdgeAnomalies.AsNoTracking().Where(a => a.EdgePassageId == passage.Id && a.Type != EdgeAnomalyTypes.SectionDefaulted).Select(a => a.Type).ToListAsync());

        // Une autre borne, qui n'a jamais vu la carte, lit le même passage dessus.
        Directory.Delete(_terminal!.Services.GetRequiredService<TerminalFiles>().Cards, recursive: true);
        Assert.Equal("ALREADY_VALIDATED", (await TapAsync(uid)).LastPassage!.Reason);

        // La copie de la carte n'est donnée qu'à une borne, et seulement en simulation.
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/terminals/me/simulated-card") { Content = JsonContent.Create(new { cardUid = uid }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        using var refused = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task WithoutSimulationKeys_TheCopyOfACard_DoesNotExist()
    {
        _factory.ExtraSettings["CardSecurity:Mode"] = null;
        OpenApi(certificates: false);
        using var absent = await _client.PostAsJsonAsync("/api/terminals/me/simulated-card", new { cardUid = "04A1B2C3D4E5F6" });
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
    }
}
