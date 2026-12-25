using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Janus.Domain.Accounts;

/// <summary>Preuve acceptée.</summary>
/// <param name="KeyThumbprint">Empreinte de la clé publique (RFC 7638), en base64url.</param>
/// <param name="ProofId">Identifiant unique de la preuve : la rejouer est refusé.</param>
public sealed record DeviceProofResult(string KeyThumbprint, string ProofId);

/// <summary>
/// Preuve qu'une demande vient du téléphone qui a ouvert la session : un JWT signé par une clé qui ne quitte pas l'appareil
/// (DPoP, RFC 9449). Un jeton volé ne sert à rien sans elle. Fonction pure : le rejeu se vérifie à part, avec
/// <see cref="DeviceProofResult.ProofId"/>.
/// </summary>
public static class DeviceProof
{
    /// <summary>Nom de l'en-tête.</summary>
    public const string Header = "DPoP";
    /// <summary>Longueur maximale d'une preuve.</summary>
    public const int MaxLength = 2048;
    /// <summary>Longueur d'une empreinte SHA-256 en base64url.</summary>
    public const int ThumbprintLength = 43;
    /// <summary>Écart d'horloge accepté entre le téléphone et le serveur.</summary>
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(2);

    /// <summary>Preuve illisible, mal signée, ou faite pour une autre demande.</summary>
    public const string Invalid = "invalid_proof";
    /// <summary>Preuve bien signée, mais trop ancienne ou future : l'horloge du téléphone est à corriger.</summary>
    public const string WrongTime = "proof_wrong_time";

    /// <summary>Vérifie une preuve. Rend un résultat, ou la raison bornée du refus.</summary>
    /// <param name="proof">Valeur de l'en-tête.</param>
    /// <param name="method">Méthode de la demande.</param>
    /// <param name="scheme">Protocole de la demande : une preuve faite pour HTTP n'est acceptée qu'en HTTP, sur un poste de développement.</param>
    /// <param name="host">Hôte de la demande, sans port.</param>
    /// <param name="path">Chemin de la demande, sans paramètres.</param>
    /// <param name="token">Jeton de session présenté avec elle ; null à la connexion.</param>
    /// <param name="now">Heure du serveur.</param>
    public static (DeviceProofResult? Result, string? Refusal) Verify(string? proof, string method, string scheme, string host, string path, string? token, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(path);
        if (proof is not { Length: > 0 and <= MaxLength } || proof.Split('.') is not [var header, var payload, var signature])
            return (null, Invalid);
        try
        {
            using var head = JsonDocument.Parse(Base64Url.DecodeFromChars(header));
            using var body = JsonDocument.Parse(Base64Url.DecodeFromChars(payload));
            if (Text(head, "typ") != "dpop+jwt" || Text(head, "alg") != "ES256" || !head.RootElement.TryGetProperty("jwk", out var jwk))
                return (null, Invalid);
            if (ReadKey(jwk) is not var (x, y))
                return (null, Invalid);
            using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = x, Y = y } });
            if (!key.VerifyData(Encoding.ASCII.GetBytes($"{header}.{payload}"), Base64Url.DecodeFromChars(signature), HashAlgorithmName.SHA256))
                return (null, Invalid);
            if (Text(body, "htm") != method || !SameTarget(Text(body, "htu"), scheme, host, path) || Text(body, "jti") is not { Length: >= 16 and <= 64 } id)
                return (null, Invalid);
            if (Text(body, "ath") != (token is null ? null : TokenHash(token)))
                return (null, Invalid);
            if (!body.RootElement.TryGetProperty("iat", out var issued) || !issued.TryGetInt64(out var seconds))
                return (null, Invalid);
            // Des bornes, pas une soustraction : une heure extrême ne doit pas déborder.
            if (seconds < (now - ClockTolerance).ToUnixTimeSeconds() || seconds > (now + ClockTolerance).ToUnixTimeSeconds())
                return (null, WrongTime);
            return (new DeviceProofResult(Thumbprint(x, y), id), null);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or CryptographicException or InvalidOperationException)
        {
            return (null, Invalid);
        }
    }

    /// <summary>
    /// Clé publique d'une preuve <b>déjà vérifiée</b> : X puis Y en base64url, comme dans un titre numérique (ADR-017). Null si elle est
    /// illisible.
    /// </summary>
    public static string? PublicPointOf(string? proof)
    {
        if (proof is not { Length: > 0 and <= MaxLength })
            return null;
        try
        {
            using var head = JsonDocument.Parse(Base64Url.DecodeFromChars(proof.Split('.')[0]));
            return head.RootElement.ValueKind == JsonValueKind.Object && head.RootElement.TryGetProperty("jwk", out var jwk) && ReadKey(jwk) is var (x, y)
                ? Base64Url.EncodeToString([.. x, .. y])
                : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Empreinte (RFC 7638) d'une clé publique écrite en un point base64url, comme dans un titre numérique ; null si elle est mal formée.</summary>
    public static string? ThumbprintOf(string point)
    {
        ArgumentNullException.ThrowIfNull(point);
        try
        {
            return Base64Url.DecodeFromChars(point) is { Length: 64 } bytes ? Thumbprint(bytes[..32], bytes[32..]) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Empreinte du jeton portée par la preuve.</summary>
    public static string TokenHash(string token) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    // RFC 7638 : membres obligatoires seulement, dans l'ordre alphabétique, sans espace.
    private static string Thumbprint(byte[] x, byte[] y) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(
        $$"""{"crv":"P-256","kty":"EC","x":"{{Base64Url.EncodeToString(x)}}","y":"{{Base64Url.EncodeToString(y)}}"}""")));

    // Une clé privée envoyée par erreur est refusée (RFC 9449 §4.3, point 7).
    private static (byte[] X, byte[] Y)? ReadKey(JsonElement jwk)
    {
        if (jwk.ValueKind != JsonValueKind.Object || Text(jwk, "kty") != "EC" || Text(jwk, "crv") != "P-256" || jwk.TryGetProperty("d", out _)
            || Text(jwk, "x") is not { } textX || Text(jwk, "y") is not { } textY)
            return null;
        var x = Base64Url.DecodeFromChars(textX);
        var y = Base64Url.DecodeFromChars(textY);
        return x.Length == 32 && y.Length == 32 ? (x, y) : null;
    }

    private static bool SameTarget(string? address, string scheme, string host, string path) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && scheme == Uri.UriSchemeHttp))
        && string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Uri.UnescapeDataString(uri.AbsolutePath), path, StringComparison.Ordinal);

    private static string? Text(JsonDocument document, string name) => document.RootElement.ValueKind == JsonValueKind.Object ? Text(document.RootElement, name) : null;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
