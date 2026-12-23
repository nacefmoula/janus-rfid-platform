using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Janus.Edge.Identity;
using Janus.Edge.Upload;
using static Janus.Edge.Tests.StubHandler;

namespace Janus.Edge.Tests;

/// <summary>
/// Identifiants vus par l'équipement (ADR-012) : la clé privée ne part jamais, un certificat d'une autre clé est refusé, et la
/// connexion n'accepte que le serveur attendu.
/// </summary>
public sealed class EquipmentIdentityTests : IDisposable
{
    private const string Code = "BUS-DEMO-01";
    private readonly ECDsa _authorityKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly X509Certificate2 _authority;

    public EquipmentIdentityTests()
    {
        var request = new CertificateRequest("CN=Test equipment authority", _authorityKey, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        _authority = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    public void Dispose()
    {
        _authority.Dispose();
        _authorityKey.Dispose();
    }

    [Fact]
    public async Task TheEquipment_DrawsItsKey_SendsOnlyARequest_AndReceivesAUsableIdentity()
    {
        var expiry = DateTimeOffset.UtcNow.AddDays(90);
        var handler = new StubHandler((_, body) => Json(HttpStatusCode.OK, Answer(Sign(RequestIn(body!)), expiry)));

        using var identity = await Client(handler).RequestAsync(Code, "enrollment", CancellationToken.None);

        Assert.Equal((HttpMethod.Post, "/api/equipment/me/credentials"), (handler.Request!.Method, handler.Request.RequestUri!.AbsolutePath));
        Assert.Equal("enrollment", handler.Request.Headers.Authorization!.Parameter);
        Assert.DoesNotContain("PRIVATE KEY", handler.Body!, StringComparison.Ordinal);
        Assert.Equal(("next-token", "lists-key"), (identity.Token, identity.ListsPublicKey));
        Assert.True(identity.Certificate.HasPrivateKey);
        Assert.Equal(expiry, identity.TokenExpiresAt, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task ACertificateOfAnotherKey_OrAnUnreadableOne_IsRefused()
    {
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var other = Sign(new CertificateRequest("CN=other", otherKey, HashAlgorithmName.SHA256));
        foreach (var certificate in new[] { other, "not a certificate" })
        {
            var ex = await Assert.ThrowsAsync<EdgePlatformException>(() =>
                Client(new StubHandler(_ => Json(HttpStatusCode.OK, Answer(certificate, DateTimeOffset.UtcNow.AddDays(90))))).RequestAsync(Code, "t", CancellationToken.None));
            Assert.Contains("does not match", ex.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("""{"token":"t"}""")]
    [InlineData("""{"token":"t","certificate":"c"}""")]
    [InlineData("""{"certificate":"c","listsPublicKey":"k"}""")]
    public async Task AnIncompleteAnswer_IsRefused(string answer)
    {
        var ex = await Assert.ThrowsAsync<EdgePlatformException>(() =>
            Client(new StubHandler(_ => Json(HttpStatusCode.OK, answer))).RequestAsync(Code, "t", CancellationToken.None));
        Assert.Contains("incomplete", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusal_KeepsItsReason_AndAnOutageIsToBeTriedAgain()
    {
        var refused = await Assert.ThrowsAsync<EdgePlatformException>(() =>
            Client(new StubHandler(_ => Json(HttpStatusCode.Unauthorized, """{"error":"superseded_token"}"""))).RequestAsync(Code, "t", CancellationToken.None));
        Assert.Equal((401, "superseded_token"), (refused.StatusCode, refused.Error));

        await Assert.ThrowsAsync<EdgePlatformUnavailableException>(() =>
            Client(new StubHandler(_ => throw new HttpRequestException("refused"))).RequestAsync(Code, "t", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => Client(new StubHandler(_ => Json(HttpStatusCode.OK, "{}"))).RequestAsync(" ", "t", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => Client(new StubHandler(_ => Json(HttpStatusCode.OK, "{}"))).RequestAsync(Code, " ", CancellationToken.None));
    }

    [Fact]
    public void TheRenewal_StartsAtTwoThirdsOfTheShortestLife()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var request = new CertificateRequest("CN=x", key, HashAlgorithmName.SHA256);
        using var byCertificate = new EquipmentIdentity("t", start.AddDays(300), request.CreateSelfSigned(start, start.AddDays(90)), "k");
        using var byToken = new EquipmentIdentity("t", start.AddDays(30), request.CreateSelfSigned(start, start.AddDays(90)), "k");
        Assert.Equal(start.AddDays(60), byCertificate.RenewFrom);
        Assert.Equal(start.AddDays(20), byToken.RenewFrom);
    }

    [Fact]
    public async Task TheConnection_PresentsTheCertificate_AndAcceptsOnlyTheExpectedServer()
    {
        using var equipmentKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var issued = X509Certificate2.CreateFromPem(Sign(new CertificateRequest($"CN={Code}", equipmentKey, HashAlgorithmName.SHA256)));
        using var bound = issued.CopyWithPrivateKey(equipmentKey);
        using var identity = new EquipmentIdentity("t", DateTimeOffset.UtcNow.AddDays(1),
            X509CertificateLoader.LoadPkcs12(bound.Export(X509ContentType.Pkcs12), password: null), "k");

        Assert.Equal(identity.Certificate.Thumbprint, await PresentedAsync(identity, _authority));
        Assert.Null(await PresentedAsync(null, _authority));

        // Un serveur d'une autre autorité : la connexion s'arrête avant d'envoyer quoi que ce soit.
        using var strangerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var stranger = new CertificateRequest("CN=stranger", strangerKey, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => PresentedAsync(identity, stranger));
        Assert.IsType<AuthenticationException>(ex.InnerException);
    }

    // Un serveur TLS d'une seule requête ; rend l'empreinte du certificat présenté par le client.
    private async Task<string?> PresentedAsync(EquipmentIdentity? identity, X509Certificate2 trusted)
    {
        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=localhost", serverKey, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var serverPublic = X509Certificate2.CreateFromPem(Sign(request));
        using var serverBound = serverPublic.CopyWithPrivateKey(serverKey);
        using var serverCertificate = X509CertificateLoader.LoadPkcs12(serverBound.Export(X509ContentType.Pkcs12), password: null);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string? presented = null;
        var server = Task.Run(async () =>
        {
            using var connection = await listener.AcceptTcpClientAsync();
            await using var tls = new SslStream(connection.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCertificate,
                ClientCertificateRequired = true,
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                {
                    presented = certificate is null ? null : new X509Certificate2(certificate).Thumbprint;
                    return true;
                }
            });
            var buffer = new byte[4096];
            _ = await tls.ReadAsync(buffer);
            await tls.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
        });
        using var http = new HttpClient(EquipmentIdentity.CreateHandler(identity, trusted));
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            using var response = await http.GetAsync(new UriBuilder(Uri.UriSchemeHttps, "localhost", port).Uri);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await server;
        }
        finally
        {
            // Quand le client refuse le serveur, le serveur échoue aussi : son erreur n'est pas le sujet.
            await Task.WhenAny(server);
        }
        return presented;
    }

    private static EquipmentCredentialClient Client(StubHandler handler) =>
        new(new HttpClient(handler, disposeHandler: true) { BaseAddress = new Uri("http://platform.test") });

    private static CertificateRequest RequestIn(string body)
    {
        using var json = JsonDocument.Parse(body);
        return CertificateRequest.LoadSigningRequestPem(json.RootElement.GetProperty("certificateRequest").GetString()!, HashAlgorithmName.SHA256);
    }

    private string Sign(CertificateRequest request)
    {
        using var certificate = request.Create(_authority.SubjectName, X509SignatureGenerator.CreateForECDsa(_authorityKey),
            DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(90), Encoding.ASCII.GetBytes(Guid.NewGuid().ToString("N")[..8]));
        return certificate.ExportCertificatePem();
    }

    private static string Answer(string certificate, DateTimeOffset expiry) =>
        JsonSerializer.Serialize(new { token = "next-token", tokenExpiresAt = expiry, certificate, listsPublicKey = "lists-key" });
}
