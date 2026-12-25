using System.Buffers.Text;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Janus.Domain.Accounts;

namespace Janus.Api.Tests;

/// <summary>
/// Téléphone d'une personne (ADR-014) : sa clé, son jeton, et une preuve neuve signée pour chaque demande, comme le fait l'application.
/// </summary>
internal sealed class TestPhone : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly JanusApiFactory _factory;

    public TestPhone(JanusApiFactory factory)
    {
        _factory = factory;
        Http = factory.CreateDefaultClient(new Uri("https://localhost"), new Signer(this));
    }

    /// <summary>Client dont chaque demande est signée.</summary>
    public HttpClient Http { get; }
    /// <summary>Jeton de la session ouverte.</summary>
    public string? Token { get; set; }

    /// <summary>Crée un compte et l'ouvre dans son application.</summary>
    public static async Task<TestPhone> OfAsync(JanusApiFactory factory, string role, int organizationId = 1)
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, role, organizationId);
        var phone = new TestPhone(factory);
        (await phone.SignInAsync(account.Login, role == AccountRoles.Traveller ? SessionClients.Traveller : SessionClients.Inspector)).EnsureSuccessStatusCode();
        return phone;
    }

    /// <summary>Connexion par la vraie route ; retient le jeton si elle aboutit.</summary>
    public async Task<HttpResponseMessage> SignInAsync(string login, string client, string password = AccountSessionClient.Password, string? deviceName = "Pixel de test", string? code = null)
    {
        Token = null;
        var response = await Http.PostAsJsonAsync("/api/mobile/session", new { login, password, code, client, deviceName });
        await RememberAsync(response);
        return response;
    }

    /// <summary>Retient le jeton rendu par une connexion ou un changement de mot de passe.</summary>
    public async Task RememberAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            Token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
    }

    /// <summary>Preuve pour une demande ; chaque appel en fait une neuve, sauf si <paramref name="id"/> est imposé.</summary>
    public string Proof(string method, string path, string? token, string? id = null, TimeSpan? clockError = null)
    {
        var q = _key.ExportParameters(false).Q;
        var header = JsonSerializer.Serialize(new { typ = "dpop+jwt", alg = "ES256", jwk = new { kty = "EC", crv = "P-256", x = Base64Url.EncodeToString(q.X), y = Base64Url.EncodeToString(q.Y) } });
        var claims = new Dictionary<string, object>
        {
            ["jti"] = id ?? Guid.NewGuid().ToString("N"), ["htm"] = method, ["htu"] = "https://localhost" + path,
            ["iat"] = (_factory.SimulatedTime.GetUtcNow() + (clockError ?? TimeSpan.Zero)).ToUnixTimeSeconds()
        };
        if (token is not null)
            claims["ath"] = DeviceProof.TokenHash(token);
        var text = $"{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(header))}.{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(claims))}";
        return $"{text}.{Base64Url.EncodeToString(_key.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256))}";
    }

    /// <summary>Code que l'application affiche pour un titre numérique (ADR-017).</summary>
    public string PresentPass(string ticket, DateTimeOffset at) => Janus.Domain.Passes.PassInspection.Present(ticket, at, _key);

    public void Dispose()
    {
        Http.Dispose();
        _key.Dispose();
    }

    private sealed class Signer(TestPhone phone) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Un test qui pose lui-même ses en-têtes joue l'attaquant : on n'y touche pas.
            if (!request.Headers.Contains(DeviceProof.Header) && request.Headers.Authorization is null)
            {
                if (phone.Token is { } token)
                    request.Headers.Authorization = new AuthenticationHeaderValue("DPoP", token);
                request.Headers.Add(DeviceProof.Header, phone.Proof(request.Method.Method, request.RequestUri!.AbsolutePath, phone.Token));
            }
            return base.SendAsync(request, cancellationToken);
        }
    }
}
