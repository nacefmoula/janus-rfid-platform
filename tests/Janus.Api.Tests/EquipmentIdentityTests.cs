using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Janus.Api.Configuration;
using Janus.Api.Features.Terminals;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.EdgeSync;
using Janus.Domain.Sales;
using Janus.Edge.Identity;
using Janus.Edge.Upload;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// ADR-012 — identité des équipements : premier certificat, renouvellement, remise à zéro, certificat volé, expiré, d'un autre
/// équipement ou annoncé par quelqu'un d'autre que le proxy, listes signées. Le certificat est exigé, comme en production.
/// </summary>
public sealed class EquipmentIdentityTests : IDisposable
{
    private const string Proxy = "172.28.0.10";
    private const string Credentials = "/api/equipment/me/credentials";
    private const string Lists = "/api/terminals/me/lists";
    private const string Presence = "/api/simulator/cards/04AA00BB11CC22/presence";

    private readonly JanusApiFactory _factory = NewFactory();
    private readonly WebApplicationFactory<Program> _app;
    private readonly HttpClient _client;

    public EquipmentIdentityTests()
    {
        _app = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddTransient<IStartupFilter, ConnectionFilter>()));
        _client = _app.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _app.Dispose();
        _factory.Dispose();
    }

    private static JanusApiFactory NewFactory() => new()
    {
        ExtraSettings =
        {
            [EquipmentTlsConfiguration.RequiredName] = "true",
            ["ReverseProxy:TrustedProxies"] = Proxy,
            ["RateLimiting:AdminPermitLimit"] = "100000", ["RateLimiting:CardsReadPermitLimit"] = "100000", ["RateLimiting:AnonymousPermitLimit"] = "100000"
        }
    };

    // Adresse de la connexion : celle du proxy, ou d'ailleurs.
    private sealed class ConnectionFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers["X-Test-Peer"].FirstOrDefault() ?? Proxy);
                return following(context);
            });
            next(app);
        };
    }

    // ------------------------------------------------------------------ aides

    private sealed record Equipment(string Code, string Token);

    private sealed record Identity(string Token, string CertificatePem, JsonElement Body);

    private async Task<Equipment> EnrollAsync(string type = EquipmentTypes.Terminal, string organization = OrganizationDefaults.DemoOrganizationCode)
    {
        var code = (type == EquipmentTypes.Counter ? "GUICHET-" : "BORNE-") + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        using var journalKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var journalPublicKey = type == EquipmentTypes.Counter ? SaleJournalKeys.Export(journalKey) : null;
        using var response = await SendAsync(HttpMethod.Post, $"/api/organizations/{organization}/terminals", JanusApiFactory.AdminToken, body: new { code, label = code, type, journalPublicKey });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return new Equipment(code, (await JsonAsync(response)).GetProperty("token").GetString()!);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string url, string? token, string? certificate = null, object? body = null, string? peer = null, string? rawHeader = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (certificate is not null || rawHeader is not null)
            request.Headers.TryAddWithoutValidation(ClientCertificate.HeaderName, rawHeader ?? Uri.EscapeDataString(certificate!));
        if (peer is not null)
            request.Headers.TryAddWithoutValidation("X-Test-Peer", peer);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static string RequestFor(ECDsa key, string subject = "CN=ignored") =>
        new CertificateRequest(subject, key, HashAlgorithmName.SHA256).CreateSigningRequestPem();

    private async Task<Identity> RenewAsync(string token, string? certificate = null)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var response = await SendAsync(HttpMethod.Post, Credentials, token, certificate, new { certificateRequest = RequestFor(key) });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl!.NoStore);
        var body = await JsonAsync(response);
        return new Identity(body.GetProperty("token").GetString()!, body.GetProperty("certificate").GetString()!, body);
    }

    private async Task AssertRefusedAsync(string error, string token, string? certificate, HttpStatusCode status = HttpStatusCode.Unauthorized, string? peer = null, string? rawHeader = null)
    {
        foreach (var url in new[] { Lists, Presence })
        {
            using var response = await SendAsync(HttpMethod.Get, url, token, certificate, peer: peer, rawHeader: rawHeader);
            Assert.Equal((status, error), (response.StatusCode, (await JsonAsync(response)).GetProperty("error").GetString()));
        }
    }

    private async Task AssertWorksAsync(string token, string certificate)
    {
        using var response = await SendAsync(HttpMethod.Get, Lists, token, certificate);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    // ------------------------------------------------------------------ mise en service et vol

    [Fact]
    public async Task EQT01_AnEquipmentWithoutCertificate_CanOnlyAskForItsOwn()
    {
        var terminal = await EnrollAsync();
        await AssertRefusedAsync("forbidden", terminal.Token, certificate: null, HttpStatusCode.Forbidden);
        using (var batch = await SendAsync(HttpMethod.Post, "/api/terminals/me/validation-batches", terminal.Token, body: new { }))
            Assert.Equal(HttpStatusCode.Forbidden, batch.StatusCode);

        var identity = await RenewAsync(terminal.Token);
        await AssertWorksAsync(identity.Token, identity.CertificatePem);

        var counter = await EnrollAsync(EquipmentTypes.Counter);
        using (var refused = await SendAsync(HttpMethod.Get, "/api/counters/me/catalog", counter.Token))
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        var counterIdentity = await RenewAsync(counter.Token);
        using (var catalog = await SendAsync(HttpMethod.Get, "/api/counters/me/catalog", counterIdentity.Token, counterIdentity.CertificatePem))
            Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
        // Un guichet complet n'a toujours pas les droits d'une borne.
        await AssertRefusedAsync("forbidden", counterIdentity.Token, counterIdentity.CertificatePem, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task EQT02_AStolenToken_OrAStolenCertificate_IsWorthNothingAlone()
    {
        var first = await RenewAsync((await EnrollAsync()).Token);
        var second = await RenewAsync((await EnrollAsync()).Token);
        await AssertRefusedAsync("client_certificate_missing", first.Token, certificate: null);
        await AssertRefusedAsync("client_certificate_unknown", first.Token, second.CertificatePem);
        await AssertRefusedAsync("client_certificate_unknown", second.Token, first.CertificatePem);
        // Un certificat neuf ne donne pas plus de droits à un jeton d'enrôlement.
        var enrolled = await EnrollAsync();
        await AssertRefusedAsync("client_certificate_unknown", enrolled.Token, first.CertificatePem);
        // Le certificat seul n'ouvre rien.
        await AssertRefusedAsync("unauthorized", "", first.CertificatePem);
        // Et le renouvellement demande la même paire que le reste.
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var stolen = await SendAsync(HttpMethod.Post, Credentials, first.Token, body: new { certificateRequest = RequestFor(key) });
        Assert.Equal(HttpStatusCode.Unauthorized, stolen.StatusCode);
    }

    [Fact]
    public async Task EQT02b_AnEquipmentThatAsksForeverForCredentials_IsStopped_AndCostsNoMoreThanANewOne()
    {
        var terminal = await EnrollAsync();
        var identity = await RenewAsync(terminal.Token);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        for (var i = 1; i < EquipmentCredentialEndpoints.RenewalsPerHour; i++)
            identity = await RenewAsync(identity.Token, identity.CertificatePem);
        await AssertWorksAsync(identity.Token, identity.CertificatePem);

        using var refused = await SendAsync(HttpMethod.Post, Credentials, identity.Token, identity.CertificatePem, new { certificateRequest = RequestFor(key) });

        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_renewals"), (refused.StatusCode, (await JsonAsync(refused)).GetProperty("error").GetString()));
        Assert.Equal(TimeSpan.FromHours(1), refused.Headers.RetryAfter!.Delta);
        await AssertWorksAsync(identity.Token, identity.CertificatePem);

        // Une nouvelle clé sert tout de suite : ce qu'un voleur a demandé avant elle ne retient pas la vraie borne.
        var manager = await AccountSessionClient.SignInAsAsync(_factory, AccountRoles.Manager);
        using var reset = await manager.PostAsJsonAsync($"/api/terminals/{terminal.Code}/credentials", new { reason = "Clé vue par quelqu'un" });
        var renewed = await RenewAsync((await JsonAsync(reset)).GetProperty("token").GetString()!);
        await AssertWorksAsync(renewed.Token, renewed.CertificatePem);
    }

    [Theory]
    [InlineData("198.51.100.7")]
    [InlineData("::1")]
    [InlineData("172.28.0.11")]
    public async Task EQT03_ACertificateAnnouncedByAnyoneButTheProxy_IsIgnored(string peer)
    {
        var identity = await RenewAsync((await EnrollAsync()).Token);
        await AssertRefusedAsync("client_certificate_missing", identity.Token, identity.CertificatePem, peer: peer);
        using var throughProxy = await SendAsync(HttpMethod.Get, Lists, identity.Token, identity.CertificatePem, peer: "::ffff:" + Proxy);
        Assert.Equal(HttpStatusCode.OK, throughProxy.StatusCode);
    }

    [Theory]
    [InlineData("not a certificate")]
    [InlineData("-----BEGIN%20CERTIFICATE-----%0AAAAA%0A-----END%20CERTIFICATE-----")]
    [InlineData("%")]
    public async Task EQT04_AnUnreadableCertificate_BelongsToNoEquipment(string header)
    {
        var identity = await RenewAsync((await EnrollAsync()).Token);
        await AssertRefusedAsync("client_certificate_unknown", identity.Token, certificate: null, rawHeader: header);
    }

    // ------------------------------------------------------------------ vie des identifiants

    [Fact]
    public async Task EQT05_Renewal_LeavesADayToThePrevious_ThenRefusesIt()
    {
        var terminal = await EnrollAsync();
        var first = await RenewAsync(terminal.Token);
        await AssertRefusedAsync("forbidden", terminal.Token, certificate: null, HttpStatusCode.Forbidden);
        _factory.SimulatedTime.Advance(TimeSpan.FromMinutes(10));
        await AssertRefusedAsync("superseded_token", terminal.Token, certificate: null);

        var second = await RenewAsync(first.Token, first.CertificatePem);
        await AssertWorksAsync(first.Token, first.CertificatePem);
        await AssertWorksAsync(second.Token, second.CertificatePem);
        await AssertRefusedAsync("client_certificate_unknown", second.Token, first.CertificatePem);
        _factory.SimulatedTime.Advance(TimeSpan.FromHours(24));
        await AssertRefusedAsync("superseded_token", first.Token, first.CertificatePem);
        await AssertWorksAsync(second.Token, second.CertificatePem);

        // Ni jeton ni certificat ne vit au-delà de sa date.
        _factory.SimulatedTime.Advance(TimeSpan.FromDays(90));
        await AssertRefusedAsync("client_certificate_expired", second.Token, second.CertificatePem);
        _factory.SimulatedTime.Advance(TimeSpan.FromDays(400));
        await AssertRefusedAsync("expired_token", second.Token, second.CertificatePem);
    }

    [Fact]
    public async Task EQT06_Reset_CutsEverythingBefore_AndGivesANewKey()
    {
        var terminal = await EnrollAsync();
        var identity = await RenewAsync(terminal.Token);
        var manager = await AccountSessionClient.SignInAsAsync(_factory, AccountRoles.Manager);
        async Task<HttpResponseMessage> ResetAsync(string code, object body) => await manager.PostAsJsonAsync($"/api/terminals/{code}/credentials", body);

        using (var withoutReason = await ResetAsync(terminal.Code, new { reason = " " }))
            Assert.Equal(HttpStatusCode.BadRequest, withoutReason.StatusCode);
        using (var badCode = await ResetAsync("a", new { reason = "Vol" }))
            Assert.Equal(HttpStatusCode.BadRequest, badCode.StatusCode);
        using (var unknown = await ResetAsync("BORNE-INCONNUE", new { reason = "Vol" }))
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        await AssertWorksAsync(identity.Token, identity.CertificatePem);

        using var response = await ResetAsync(terminal.Code, new { reason = "Carte électronique remplacée" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var token = (await JsonAsync(response)).GetProperty("token").GetString()!;
        await AssertRefusedAsync("superseded_token", identity.Token, identity.CertificatePem);
        await AssertRefusedAsync("superseded_token", terminal.Token, certificate: null);
        await AssertRefusedAsync("forbidden", token, certificate: null, HttpStatusCode.Forbidden);
        var renewed = await RenewAsync(token);
        await AssertWorksAsync(renewed.Token, renewed.CertificatePem);

        // La borne garde son code ; l'écran voit la date du certificat, jamais le jeton ni son empreinte.
        var row = (await manager.GetFromJsonAsync<JsonElement>("/api/organizations/DEMO-TRANSIT/terminals")).EnumerateArray().Single(t => t.GetProperty("code").GetString() == terminal.Code);
        Assert.Equal(renewed.Body.GetProperty("certificateExpiresAt").GetDateTimeOffset(), row.GetProperty("certificateExpiresAt").GetDateTimeOffset());
        Assert.Equal(renewed.Body.GetProperty("tokenExpiresAt").GetDateTimeOffset(), row.GetProperty("expiresAt").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
        Assert.DoesNotContain("oken", string.Join(',', row.EnumerateObject().Select(p => p.Name)), StringComparison.Ordinal);

        await using var db = _factory.CreateDbContext();
        var audits = await db.TerminalAuditLogs.AsNoTracking().Where(a => a.TerminalCode == terminal.Code).OrderBy(a => a.Id).ToListAsync();
        Assert.Equal([TerminalAuditActions.Enrolled, TerminalAuditActions.CredentialsRenewed, TerminalAuditActions.CredentialsReset, TerminalAuditActions.CredentialsRenewed], audits.Select(a => a.Action));
        Assert.Equal(terminal.Code, audits[1].Actor);
        Assert.Equal("Carte électronique remplacée", audits[2].Reason);

        using (var revoked = await manager.PostAsJsonAsync($"/api/terminals/{terminal.Code}/revocation", new { reason = "Volée" }))
            Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        await AssertRefusedAsync("revoked_token", renewed.Token, renewed.CertificatePem);
        using (var tooLate = await ResetAsync(terminal.Code, new { reason = "Retrouvée" }))
            Assert.Equal((HttpStatusCode.Conflict, "terminal_already_revoked"), (tooLate.StatusCode, (await JsonAsync(tooLate)).GetProperty("error").GetString()));
    }

    [Fact]
    public async Task EQT07_AManager_NeverTouchesTheEquipmentOfAnotherCompany()
    {
        var other = "ORG-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        using (var created = await SendAsync(HttpMethod.Post, "/api/organizations", JanusApiFactory.AdminToken, body: new { code = other, name = other }))
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var terminal = await EnrollAsync(organization: other);
        var manager = await AccountSessionClient.SignInAsAsync(_factory, AccountRoles.Manager);
        using var response = await manager.PostAsJsonAsync($"/api/terminals/{terminal.Code}/credentials", new { reason = "Curiosité" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await RenewAsync(terminal.Token);
    }

    [Fact]
    public async Task EQT08_TwoRequestsAtOnce_BothAnswer_AndTheHistoryStaysInOrder()
    {
        var terminal = await EnrollAsync();
        var first = await RenewAsync(terminal.Token);
        var both = await Task.WhenAll(RenewAsync(first.Token, first.CertificatePem), RenewAsync(first.Token, first.CertificatePem));
        foreach (var identity in both)
            await AssertWorksAsync(identity.Token, identity.CertificatePem);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(3, await db.EquipmentCredentials.CountAsync(c => c.IssuedBy == terminal.Code));
    }

    // ------------------------------------------------------------------ demande de certificat

    [Fact]
    public async Task EQT09_BadCertificateRequests_AreRefused_AndChangeNothing()
    {
        var terminal = await EnrollAsync();
        using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var rsa = RSA.Create(2048);
        var good = RequestFor(p256);
        var der = PemEncoding.TryFind(good, out var fields) ? Convert.FromBase64String(good[fields.Base64Data]) : [];
        der[^1] ^= 1;
        string?[] requests =
        [
            null, "", "  ", "hello", good[..^40],
            PemEncoding.WriteString("CERTIFICATE REQUEST", der),
            PemEncoding.WriteString("PRIVATE KEY", [1, 2, 3]),
            RequestFor(p384),
            new CertificateRequest("CN=rsa", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSigningRequestPem(),
            good + new string('\n', EquipmentCertificateAuthority.MaxRequestLength)
        ];
        foreach (var certificateRequest in requests)
        {
            using var response = await SendAsync(HttpMethod.Post, Credentials, terminal.Token, body: new { certificateRequest });
            Assert.Equal((HttpStatusCode.BadRequest, "invalid_certificate_request"), (response.StatusCode, (await JsonAsync(response)).GetProperty("error").GetString()));
        }
        await RenewAsync(terminal.Token);
    }

    [Fact]
    public async Task EQT10_TheCertificate_SaysWhatTheAuthorityDecides_NotWhatTheRequestAsks()
    {
        var terminal = await EnrollAsync();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var greedy = new CertificateRequest("CN=BORNE-VOISINE, O=Autre", key, HashAlgorithmName.SHA256);
        greedy.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, 0, critical: true));
        greedy.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, critical: true));
        using var response = await SendAsync(HttpMethod.Post, Credentials, terminal.Token, body: new { certificateRequest = greedy.CreateSigningRequestPem() });
        var body = await JsonAsync(response);
        using var certificate = X509Certificate2.CreateFromPem(body.GetProperty("certificate").GetString()!);
        using var authority = X509Certificate2.CreateFromPem(body.GetProperty("authority").GetString()!);

        Assert.Equal(terminal.Code, certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false));
        Assert.Contains("O=DEMO-TRANSIT", certificate.Subject, StringComparison.Ordinal);
        Assert.False(certificate.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority);
        Assert.Equal(X509KeyUsageFlags.DigitalSignature, certificate.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages);
        Assert.Equal("1.3.6.1.5.5.7.3.2", Assert.Single(certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages.Cast<Oid>()).Value);
        Assert.Equal(_factory.SimulatedTime.GetUtcNow().AddDays(90), new DateTimeOffset(certificate.NotAfter), TimeSpan.FromSeconds(2));

        using var chain = new X509Chain { ChainPolicy = { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck } };
        chain.ChainPolicy.CustomTrustStore.Add(authority);
        Assert.True(chain.Build(certificate), string.Join(' ', chain.ChainStatus.Select(s => s.StatusInformation)));
    }

    [Fact]
    public async Task EQT11_Credentials_AreNeverRewritten_EvenByTheOwnerOfTheDatabase()
    {
        await RenewAsync((await EnrollAsync()).Token);
        foreach (var (connection, state) in new[] { (_factory.RuntimeConnectionString, "42501"), (_factory.MigrationConnectionString, "23000") })
        {
            foreach (var sql in new[] { "UPDATE \"EquipmentCredentials\" SET \"ExpiresAt\" = now() + interval '9 years'", "DELETE FROM \"EquipmentCredentials\"", "TRUNCATE \"EquipmentCredentials\"" })
            {
                await using var db = new NpgsqlConnection(connection);
                await db.OpenAsync();
                await using var command = new NpgsqlCommand(sql, db);
                Assert.Equal(state, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
            }
        }
    }

    // ------------------------------------------------------------------ listes signées

    [Fact]
    public async Task EQT12_Lists_CarryTheBlockedCardsOfTheCompany_AndNothingOfAnother()
    {
        var uid = EdgeBench.NewUid();
        var foreign = EdgeBench.NewUid();
        await using (var db = _factory.CreateDbContext())
        {
            var other = new Organization { Code = "ORG-" + uid[..8], Name = "Autre", Status = OrganizationStatus.Active, CreatedAt = DateTimeOffset.UtcNow };
            db.Organizations.Add(other);
            await db.SaveChangesAsync();
            db.Cards.Add(new TransitCard { OrganizationId = 1, Uid = uid, Status = CardStatus.Revoked, Label = "Perdue" });
            db.Cards.Add(new TransitCard { OrganizationId = other.Id, Uid = foreign, Status = CardStatus.Revoked, Label = "Perdue ailleurs" });
            await db.SaveChangesAsync();
        }
        var terminal = await EnrollAsync();
        var identity = await RenewAsync(terminal.Token);
        using var response = await SendAsync(HttpMethod.Get, Lists, identity.Token, identity.CertificatePem);
        Assert.Equal("application/jose", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var publicKey = identity.Body.GetProperty("listsPublicKey").GetString()!;
        var lists = SignedLists.Open(await response.Content.ReadAsStringAsync(), publicKey, "DEMO-TRANSIT", 0, _factory.SimulatedTime.GetUtcNow());
        Assert.Contains(uid, lists.Cards);
        Assert.DoesNotContain(foreign, lists.Cards);
        Assert.Equal(("Africa/Tunis", 180), (lists.TimeZone, lists.ServiceDayEndMinutes));

        // Une borne révoquée est annoncée aux autres.
        var stolen = await EnrollAsync();
        using (var revoked = await SendAsync(HttpMethod.Post, $"/api/terminals/{stolen.Code}/revocation", JanusApiFactory.AdminToken, body: new { reason = "Volée" }))
            Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        using var again = await SendAsync(HttpMethod.Get, Lists, identity.Token, identity.CertificatePem);
        Assert.Contains(stolen.Code, SignedLists.Open(await again.Content.ReadAsStringAsync(), publicKey, "DEMO-TRANSIT", lists.Version, _factory.SimulatedTime.GetUtcNow()).Equipment);
    }

    // ------------------------------------------------------------------ vraie connexion TLS

    [Fact]
    public async Task EQT13_OverARealTlsConnection_TheEquipmentGetsRenewsAndUsesItsIdentity()
    {
        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var serverAuthority = TestAuthority("CN=Janus server test");
        using var serverCertificate = ServerCertificate(serverAuthority, serverKey);
        using var factory = NewFactory();
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(https =>
        {
            https.ServerCertificate = serverCertificate;
            https.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
            https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
            // Le certificat d'un équipement est reconnu à son empreinte ; la chaîne est vérifiée par le proxy en production.
            https.ClientCertificateValidation = (_, _, _) => true;
        })));
        factory.StartServer();
        var address = new Uri(factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First().Replace("127.0.0.1", "localhost", StringComparison.Ordinal));

        var terminal = await EnrollAsync();
        using var firstHttp = new HttpClient(EquipmentIdentity.CreateHandler(null, serverAuthority)) { BaseAddress = address };
        using var identity = await new EquipmentCredentialClient(firstHttp).RequestAsync(terminal.Code, terminal.Token, CancellationToken.None);
        Assert.InRange(identity.RenewFrom, factory.SimulatedTime.GetUtcNow().AddDays(59), factory.SimulatedTime.GetUtcNow().AddDays(61));

        using var http = new HttpClient(EquipmentIdentity.CreateHandler(identity, serverAuthority)) { BaseAddress = address };
        var platform = new HttpEdgePlatform(http, identity.Token, "test-1");
        var lists = SignedLists.Open(await platform.GetListsAsync(CancellationToken.None), identity.ListsPublicKey, "DEMO-TRANSIT", 0, factory.SimulatedTime.GetUtcNow());
        Assert.True(lists.Version > 0);
        using var renewed = await new EquipmentCredentialClient(http).RequestAsync(terminal.Code, identity.Token, CancellationToken.None);
        Assert.NotEqual(identity.Certificate.Thumbprint, renewed.Certificate.Thumbprint);

        // Sans son certificat, avec celui d'un autre, ou face à un faux serveur : rien ne passe.
        var naked = await Assert.ThrowsAsync<EdgePlatformException>(() => new HttpEdgePlatform(firstHttp, identity.Token, "test-1").GetListsAsync(CancellationToken.None));
        Assert.Equal((401, "client_certificate_missing"), (naked.StatusCode, naked.Error));
        using var renewedHttp = new HttpClient(EquipmentIdentity.CreateHandler(renewed, serverAuthority)) { BaseAddress = address };
        var mixed = await Assert.ThrowsAsync<EdgePlatformException>(() => new HttpEdgePlatform(renewedHttp, identity.Token, "test-1").GetListsAsync(CancellationToken.None));
        Assert.Equal("client_certificate_unknown", mixed.Error);
        using var otherAuthority = TestAuthority("CN=Someone else");
        using var fooled = new HttpClient(EquipmentIdentity.CreateHandler(identity, otherAuthority)) { BaseAddress = address };
        await Assert.ThrowsAsync<EdgePlatformUnavailableException>(() => new EquipmentCredentialClient(fooled).RequestAsync(terminal.Code, identity.Token, CancellationToken.None));
    }

    private static X509Certificate2 TestAuthority(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(name, key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, 0, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static X509Certificate2 ServerCertificate(X509Certificate2 authority, ECDsa key)
    {
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.Create(authority, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1), [0x41]);
        using var bound = certificate.CopyWithPrivateKey(key);
        return X509CertificateLoader.LoadPkcs12(bound.Export(X509ContentType.Pkcs12), null);
    }

    // ------------------------------------------------------------------ configuration

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = "/";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private static EquipmentTlsSettings Read(string environment, params (string Key, string? Value)[] settings) => EquipmentTlsConfiguration.Read(
        new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(s => "EquipmentTls:" + s.Key, s => s.Value)).Build(), new FakeEnvironment(environment));

    [Fact]
    public void EQT14_OutsideDevelopment_CertificatesAreRequired_AndTheirFilesMustExist()
    {
        Assert.False(Read("Development").Required);
        Assert.Equal(EquipmentTlsConfiguration.DefaultLifetimeDays, Read("Development").CertificateLifetimeDays);
        Assert.False(Read("Production", ("Required", "false")).Required);
        Assert.Throws<InvalidOperationException>(() => Read("Production"));
        Assert.Throws<InvalidOperationException>(() => Read("Development", ("Required", "maybe")));
        Assert.Throws<InvalidOperationException>(() => Read("Development", ("AuthorityKeyPath", "/nowhere.key")));
        foreach (var days in new[] { "0", "-1", "398", "ten" })
            Assert.Throws<InvalidOperationException>(() => Read("Development", ("CertificateLifetimeDays", days)));

        var folder = Directory.CreateTempSubdirectory("janus-tls-");
        try
        {
            using var authority = TestAuthority("CN=Equipment");
            using var key = authority.GetECDsaPrivateKey()!;
            using var listKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var otherCurve = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            string Write(string name, string content)
            {
                var path = Path.Combine(folder.FullName, name);
                File.WriteAllText(path, content);
                return path;
            }
            var certificatePath = Write("ca.crt", authority.ExportCertificatePem());
            var keyPath = Write("ca.key", key.ExportPkcs8PrivateKeyPem());
            var listPath = Write("lists.key", listKey.ExportPkcs8PrivateKeyPem());
            Assert.Throws<InvalidOperationException>(() => Read("Production", ("AuthorityCertificatePath", certificatePath)));
            Assert.Throws<InvalidOperationException>(() => Read("Production", ("AuthorityCertificatePath", certificatePath), ("AuthorityKeyPath", keyPath)));

            var settings = Read("Production", ("AuthorityCertificatePath", certificatePath), ("AuthorityKeyPath", keyPath), ("ListSigningKeyPath", listPath), ("CertificateLifetimeDays", "30"));
            Assert.True(settings.Required);
            using var signer = new ListSigner(settings);
            Assert.Equal(SaleJournalKeys.Normalize(SaleJournalKeys.Export(listKey)), signer.PublicKey);
            using (var loaded = new EquipmentCertificateAuthority(settings, TimeProvider.System))
            {
                Assert.True(loaded.TryIssue(RequestFor(listKey), "BORNE-01", "AUTRE-RESEAU", DateTimeOffset.UtcNow, out var issued));
                // L'autorité de test finit dans 30 jours : son certificat ne lui survit pas.
                Assert.True(issued.NotAfter <= new DateTimeOffset(authority.NotAfter));
                Assert.Throws<InvalidOperationException>(() => loaded.TryIssue(RequestFor(listKey), "BORNE-01", "AUTRE-RESEAU", DateTimeOffset.UtcNow.AddDays(40), out _));
            }

            Assert.Throws<InvalidOperationException>(() => new EquipmentCertificateAuthority(settings with { AuthorityKeyPath = listPath }, TimeProvider.System));
            Assert.Throws<InvalidOperationException>(() => new EquipmentCertificateAuthority(settings with { AuthorityCertificatePath = keyPath }, TimeProvider.System));
            Assert.Throws<InvalidOperationException>(() => new ListSigner(settings with { ListSigningKeyPath = certificatePath }));
            Assert.Throws<InvalidOperationException>(() => new ListSigner(settings with { ListSigningKeyPath = Write("p384.key", otherCurve.ExportPkcs8PrivateKeyPem()) }));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
