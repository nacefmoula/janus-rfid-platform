using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Janus.Domain.Accounts;

/// <summary>
/// Second facteur : code à six chiffres fondé sur l'heure (TOTP, RFC 6238, HMAC-SHA1, pas de 30 secondes), lisible par toute
/// application d'authentification. Un pas de part et d'autre est accepté pour l'horloge du téléphone. Chaque pas ne sert
/// qu'une fois : l'appelant garde le dernier pas accepté.
/// </summary>
public static class TimeBasedCode
{
    /// <summary>Longueur du secret, en octets (160 bits, RFC 4226 §4).</summary>
    public const int SecretBytes = 20;
    /// <summary>Durée d'un pas, en secondes.</summary>
    public const int StepSeconds = 30;
    /// <summary>Nombre de pas acceptés avant et après le pas courant.</summary>
    public const int Tolerance = 1;

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>Génère un secret.</summary>
    public static byte[] GenerateSecret() => RandomNumberGenerator.GetBytes(SecretBytes);

    /// <summary>Pas de temps de l'instant <paramref name="at"/>.</summary>
    public static long StepOf(DateTimeOffset at) => at.ToUnixTimeSeconds() / StepSeconds;

    /// <summary>Code du pas <paramref name="step"/>.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "RFC 6238 : HMAC-SHA1 est le seul algorithme lu par toutes les applications ; HMAC-SHA1 n'est pas touché par les collisions de SHA-1.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "S4790:Use a stronger hashing algorithm",
        Justification = "Risque accepté : même raison que CA5350. Avec SHA-256, des applications d'authentification courantes afficheraient de faux codes.")]
    public static string Compute(byte[] secret, long step)
    {
        ArgumentNullException.ThrowIfNull(secret);
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> mac = stackalloc byte[HMACSHA1.HashSizeInBytes];
        HMACSHA1.HashData(secret, counter, mac);
        var offset = mac[^1] & 0x0F;
        var value = BinaryPrimitives.ReadInt32BigEndian(mac.Slice(offset, 4)) & 0x7FFFFFFF;
        return (value % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Pas accepté pour <paramref name="code"/>, ou null. Un pas inférieur ou égal à <paramref name="lastAcceptedStep"/> est
    /// refusé : un code lu par-dessus l'épaule ne peut pas resservir.
    /// </summary>
    public static long? Match(byte[] secret, string? code, DateTimeOffset now, long? lastAcceptedStep)
    {
        var digits = code?.Replace(" ", "", StringComparison.Ordinal);
        if (digits is not { Length: 6 } || !digits.All(char.IsAsciiDigit))
            return null;
        var supplied = Encoding.ASCII.GetBytes(digits);
        var current = StepOf(now);
        long? accepted = null;
        // Toutes les possibilités sont calculées, même après une réussite : le temps de réponse ne dit rien.
        for (var step = current - Tolerance; step <= current + Tolerance; step++)
        {
            var matches = CryptographicOperations.FixedTimeEquals(supplied, Encoding.ASCII.GetBytes(Compute(secret, step)));
            if (matches && step > (lastAcceptedStep ?? long.MinValue))
                accepted = step;
        }
        return accepted;
    }

    /// <summary>Secret en base32 sans remplissage, à taper à la main si le téléphone ne lit pas le code imagé.</summary>
    public static string ToBase32(byte[] secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var builder = new StringBuilder((secret.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var value in secret)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                builder.Append(Base32Alphabet[(buffer >> bits) & 31]);
            }
        }
        if (bits > 0)
            builder.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        return builder.ToString();
    }

    /// <summary>Adresse <c>otpauth://</c> lue par les applications d'authentification.</summary>
    public static string ToUri(byte[] secret, string issuer, string login) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(login)}?secret={ToBase32(secret)}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits=6&period={StepSeconds}";
}
