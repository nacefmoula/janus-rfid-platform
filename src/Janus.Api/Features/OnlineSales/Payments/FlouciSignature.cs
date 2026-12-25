using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Janus.Api.Features.OnlineSales.Payments;

/// <summary>
/// Signature d'une notification Flouci : <c>X-Flouci-Signature: t=&lt;secondes&gt;,v1=&lt;HMAC-SHA256&gt;</c>, calculée avec la clé
/// privée du marchand sur <c>&lt;t&gt;.&lt;corps&gt;</c>, octet pour octet.
/// </summary>
public static class FlouciSignature
{
    /// <summary>Nom de l'en-tête.</summary>
    public const string Header = "X-Flouci-Signature";
    /// <summary>Écart d'horloge accepté.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    /// <summary>Indique que la notification vient bien du prestataire, et qu'elle est récente.</summary>
    public static bool IsValid(string? header, ReadOnlySpan<byte> body, string privateKey, DateTimeOffset now)
    {
        if (header is not { Length: <= 256 } || header.Split(',') is not [var time, var signature]
            || !time.StartsWith("t=", StringComparison.Ordinal) || !signature.StartsWith("v1=", StringComparison.Ordinal)
            || !long.TryParse(time.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || Math.Abs(now.ToUnixTimeSeconds() - seconds) > Tolerance.TotalSeconds)
            return false;
        var expected = Compute(time[2..], body, privateKey);
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature[3..].ToLowerInvariant()));
    }

    /// <summary>Calcule la signature.</summary>
    public static string Compute(string seconds, ReadOnlySpan<byte> body, string privateKey)
    {
        ArgumentNullException.ThrowIfNull(seconds);
        ArgumentNullException.ThrowIfNull(privateKey);
        byte[] signed = [.. Encoding.ASCII.GetBytes(seconds), (byte)'.', .. body];
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(privateKey), signed));
    }
}
