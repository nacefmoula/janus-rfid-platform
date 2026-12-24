using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Janus.Domain.Accounts;
using Janus.Domain.Field;

namespace Janus.Domain.Tests;

/// <summary>Preuve signée par la clé d'un téléphone (ADR-014, RFC 9449), durées des sessions et heure d'un contrôle fait sans réseau.</summary>
public sealed class DeviceProofTests : IDisposable
{
    private const string Host = "janus.example";
    private const string Path = "/api/inspection/checks";
    private const string Token = "jm_un-jeton-de-session";
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 20, 0, 0, TimeSpan.Zero);

    // Exemples publiés par la RFC 9449 (§4.2 et §7.1), avec l'empreinte de leur clé (§6.1) : le code n'est pas jugé par lui-même.
    private const string RfcKey = "eyJ0eXAiOiJkcG9wK2p3dCIsImFsZyI6IkVTMjU2IiwiandrIjp7Imt0eSI6IkVDIiwieCI6Imw4dEZyaHgtMzR0VjNoUklDUkRZOXpDa0RscEJoRjQyVVFVZldWQVdCRnMiLCJ5IjoiOVZFNGpmX09rX282NHpiVFRsY3VOSmFqSG10NnY5VERWclUwQ2R2R1JEQSIsImNydiI6IlAtMjU2In19";
    private const string RfcThumbprint = "0ZcOCORZNYy-DWpqq30jZyJGHTN0d2HglBV3uiguA4I";

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose() => _key.Dispose();

    private static string Encode(string text) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));

    private JsonObject Jwk()
    {
        var q = _key.ExportParameters(false).Q;
        return new JsonObject { ["kty"] = "EC", ["crv"] = "P-256", ["x"] = Base64Url.EncodeToString(q.X), ["y"] = Base64Url.EncodeToString(q.Y) };
    }

    private string Proof(Action<JsonObject>? head = null, Action<JsonObject>? body = null)
    {
        var header = new JsonObject { ["typ"] = "dpop+jwt", ["alg"] = "ES256", ["jwk"] = Jwk() };
        var payload = new JsonObject
        {
            ["jti"] = "0123456789abcdef", ["htm"] = "POST", ["htu"] = $"https://{Host}{Path}", ["iat"] = Now.ToUnixTimeSeconds(), ["ath"] = DeviceProof.TokenHash(Token)
        };
        head?.Invoke(header);
        body?.Invoke(payload);
        var text = $"{Encode(header.ToJsonString())}.{Encode(payload.ToJsonString())}";
        return $"{text}.{Base64Url.EncodeToString(_key.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256))}";
    }

    private static (DeviceProofResult? Result, string? Refusal) Verify(string? proof, string? token = Token, DateTimeOffset? now = null) =>
        DeviceProof.Verify(proof, "POST", "https", Host, Path, token, now ?? Now);

    [Fact]
    public void DPR01_TheExamplesOfTheStandard_AreAccepted()
    {
        var login = RfcKey + ".eyJqdGkiOiItQndDM0VTYzZhY2MybFRjIiwiaHRtIjoiUE9TVCIsImh0dSI6Imh0dHBzOi8vc2VydmVyLmV4YW1wbGUuY29tL3Rva2VuIiwiaWF0IjoxNTYyMjYyNjE2fQ.2-GxA6T8lP4vfrg8v-FdWP0A0zdrj8igiMLvqRMUvwnQg4PtFLbdLXiOSsX0x7NVY-FNyJK70nfbV37xRZT3Lg";
        var (result, refusal) = DeviceProof.Verify(login, "POST", "https", "server.example.com", "/token", null, DateTimeOffset.FromUnixTimeSeconds(1562262616));
        Assert.Null(refusal);
        Assert.Equal(new DeviceProofResult(RfcThumbprint, "-BwC3ESc6acc2lTc"), result);
        Assert.Equal("fUHyO2r2Z3DZ53EsNrWBb0xWXoaNy59IiKCAqksmQEo", DeviceProof.TokenHash("Kz~8mXK1EalYznwH-LC-1fBAo.4Ljp~zsPE_NeO.gxU"));
    }

    [Fact]
    public void DPR02_AProof_IsGoodForOneRequestOnly()
    {
        var proof = Proof();
        Assert.Equal(DeviceProof.ThumbprintLength, Verify(proof).Result!.KeyThumbprint.Length);
        Assert.Equal(DeviceProof.Invalid, DeviceProof.Verify(proof, "GET", "https", Host, Path, Token, Now).Refusal);
        Assert.Equal(DeviceProof.Invalid, DeviceProof.Verify(proof, "POST", "https", "autre.example", Path, Token, Now).Refusal);
        Assert.Equal(DeviceProof.Invalid, DeviceProof.Verify(proof, "POST", "https", Host, "/api/inspection/reports", Token, Now).Refusal);
        // Une adresse en clair n'est acceptée que d'une demande en clair, sur un poste de développement.
        var clear = Proof(body: b => b["htu"] = $"http://{Host}{Path}");
        Assert.Equal(DeviceProof.Invalid, Verify(clear).Refusal);
        Assert.NotNull(DeviceProof.Verify(clear, "POST", "http", Host, Path, Token, Now).Result);
        Assert.Equal(DeviceProof.Invalid, DeviceProof.Verify(Proof(body: b => b["htu"] = $"ftp://{Host}{Path}"), "POST", "http", Host, Path, Token, Now).Refusal);
        Assert.Equal(DeviceProof.Invalid, Verify(proof, token: "jm_un-autre-jeton").Refusal);
        // Une preuve faite avec un jeton ne sert pas à se connecter, et l'inverse non plus.
        Assert.Equal(DeviceProof.Invalid, Verify(proof, token: null).Refusal);
        Assert.Equal(DeviceProof.Invalid, Verify(Proof(body: b => b.Remove("ath"))).Refusal);
        // Le port et la casse de l'hôte ne comptent pas : un proxy ne les transmet pas toujours.
        Assert.NotNull(Verify(Proof(body: b => b["htu"] = $"https://JANUS.example:8443{Path}?x=1")).Result);
    }

    [Theory]
    [InlineData(-120, null)]
    [InlineData(120, null)]
    [InlineData(-121, DeviceProof.WrongTime)]
    [InlineData(121, DeviceProof.WrongTime)]
    public void DPR03_TheClock_IsToleratedForTwoMinutes(int seconds, string? refusal) =>
        Assert.Equal(refusal, Verify(Proof(), now: Now.AddSeconds(seconds)).Refusal);

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    [InlineData(0)]
    public void DPR03b_AnExtremeTime_IsRefused_NotAnError(long issuedAt) =>
        Assert.Equal(DeviceProof.WrongTime, Verify(Proof(body: b => b["iat"] = issuedAt)).Refusal);

    [Fact]
    public void DPR04_AChangedOrUnsignedProof_IsRefused()
    {
        var parts = Proof().Split('.');
        var other = Proof(body: b => b["jti"] = "fedcba9876543210").Split('.');
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var forged = Base64Url.EncodeToString(stranger.SignData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), HashAlgorithmName.SHA256));
        foreach (var bad in new[]
                 {
                     null, "", "a.b", "a.b.c", "a.b.c.d", $"{parts[0]}.{parts[1]}.", $"{parts[0]}.{other[1]}.{parts[2]}", $"{parts[0]}.{parts[1]}.{forged}",
                     $"{parts[0]}.{parts[1]}.{parts[2]}.x", new string('a', DeviceProof.MaxLength + 1), $"{Encode("[]")}.{Encode("[]")}.{parts[2]}", $"{Encode("1")}.{Encode("null")}.{parts[2]}",
                     $"{Encode("{")}.{parts[1]}.{parts[2]}", "é.é.é", $"{parts[0]}.{parts[1]}.{new string('A', 86)}"
                 })
            Assert.Equal((null, DeviceProof.Invalid), Verify(bad));
    }

    [Fact]
    public void DPR05_OnlyThisKindOfKeyAndSignature_IsAccepted()
    {
        Action<JsonObject>[] heads =
        [
            h => h["alg"] = "none", h => h["alg"] = "HS256", h => h["alg"] = "es256", h => h["typ"] = "JWT", h => h.Remove("typ"), h => h.Remove("jwk"), h => h["jwk"] = "x",
            h => h["jwk"]!["kty"] = "RSA", h => h["jwk"]!["crv"] = "P-384", h => h["jwk"]!["x"] = "AA", h => h["jwk"]!["y"] = 3,
            h => h["jwk"]!["y"] = Base64Url.EncodeToString(new byte[32]),
            // Une clé privée ne quitte jamais le téléphone : l'envoyer est une faute de l'application.
            h => h["jwk"]!["d"] = Base64Url.EncodeToString(new byte[32])
        ];
        foreach (var change in heads)
            Assert.Equal(DeviceProof.Invalid, Verify(Proof(head: change)).Refusal);
        Action<JsonObject>[] bodies =
        [
            b => b.Remove("jti"), b => b["jti"] = "court", b => b["jti"] = new string('a', 65), b => b["jti"] = 12, b => b.Remove("iat"), b => b["iat"] = "demain", b => b["iat"] = 1.5,
            b => b.Remove("htm"), b => b.Remove("htu"), b => b["htu"] = Path, b => b["htu"] = "https://", b => b["htm"] = "post"
        ];
        foreach (var change in bodies)
            Assert.Equal(DeviceProof.Invalid, Verify(Proof(body: change)).Refusal);
    }

    [Fact]
    public void DPR06_EachApplication_HasItsRoleAndItsDuration()
    {
        Assert.Equal((AccountRoles.Inspector, AccountRoles.Traveller), (SessionClients.RoleOf(SessionClients.Inspector), SessionClients.RoleOf(SessionClients.Traveller)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SessionClients.RoleOf(SessionClients.Web));
        Assert.Equal((SessionClients.Inspector, null, null), (SessionClients.NormalizeMobile(" controle "), SessionClients.NormalizeMobile("web"), SessionClients.NormalizeMobile(null)));
        foreach (var (client, life, idle) in new[]
                 {
                     (SessionClients.Web, TimeSpan.FromHours(10), TimeSpan.FromMinutes(30)), (SessionClients.Inspector, TimeSpan.FromHours(10), TimeSpan.FromHours(10)),
                     (SessionClients.Traveller, TimeSpan.FromDays(30), TimeSpan.FromDays(30))
                 })
        {
            Assert.Equal((life, idle), (SessionClients.AbsoluteTimeout(client), SessionClients.IdleTimeout(client)));
            var session = new AccountSession { TokenHash = "", Client = client, CreatedAt = Now, LastSeenAt = Now, ExpiresAt = Now + life };
            Assert.True(session.IsOpen(Now + idle - TimeSpan.FromSeconds(1)));
            Assert.False(session.IsOpen(Now + idle));
        }
    }

    [Fact]
    public void DPR07_TheTokensOfTheSiteAndOfThePhones_AreNotInterchangeable()
    {
        var web = SessionToken.Generate();
        var mobile = SessionToken.Generate(SessionToken.MobilePrefix);
        Assert.StartsWith("js_", web, StringComparison.Ordinal);
        Assert.StartsWith("jm_", mobile, StringComparison.Ordinal);
        Assert.True(SessionToken.HasValidShape(web) && SessionToken.HasValidShape(mobile, SessionToken.MobilePrefix));
        Assert.False(SessionToken.HasValidShape(mobile) || SessionToken.HasValidShape(web, SessionToken.MobilePrefix));
    }

    [Fact]
    public void DPR08_ADeferredCheck_KeepsItsTimeForThreeDays()
    {
        Assert.Equal(Now, FieldTime.Resolve(null, Now));
        Assert.Equal(Now.AddHours(-72), FieldTime.Resolve(Now.AddHours(-72), Now));
        Assert.Null(FieldTime.Resolve(Now.AddHours(-72).AddSeconds(-1), Now));
        // Une horloge un peu en avance est ramenée à l'heure du serveur ; au-delà, l'heure n'est pas croyable.
        Assert.Equal(Now, FieldTime.Resolve(Now.AddMinutes(2), Now));
        Assert.Null(FieldTime.Resolve(Now.AddMinutes(2).AddSeconds(1), Now));
        Assert.Equal(TimeSpan.Zero, FieldTime.Resolve(new DateTimeOffset(2026, 12, 23, 20, 30, 0, TimeSpan.FromHours(1)), Now)!.Value.Offset);
    }
}
