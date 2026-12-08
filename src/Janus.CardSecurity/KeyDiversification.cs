namespace Janus.CardSecurity;

/// <summary>
/// Diversification de clé AES-128 selon la note d'application publique NXP AN10922 :
/// <c>Kdiv = CMAC(Kmaître, 0x01 || M || bourrage)</c>, avec M = UID || AID || identifiant système,
/// le tout complété à 32 octets (0x80 puis des zéros, sous-clé K2) ou exactement 32 octets (K1).
/// Chaque carte reçoit ainsi ses propres clés ; seule la clé maître, gardée dans le SAM, permet de les retrouver.
/// </summary>
public static class KeyDiversification
{
    private const int InputLength = 32;
    private const byte AesDivConstant = 0x01;

    /// <summary>Calcule la clé diversifiée.</summary>
    /// <param name="masterKey">Clé maître AES-128 (16 octets).</param>
    /// <param name="diversificationInput">M, de 1 à 31 octets.</param>
    public static byte[] DiversifyAes128(ReadOnlySpan<byte> masterKey, ReadOnlySpan<byte> diversificationInput)
    {
        if (diversificationInput.Length is < 1 or > InputLength - 1)
            throw new ArgumentOutOfRangeException(nameof(diversificationInput), "Diversification input must be 1 to 31 bytes.");

        var d = new byte[InputLength];
        d[0] = AesDivConstant;
        diversificationInput.CopyTo(d.AsSpan(1));
        var padded = 1 + diversificationInput.Length < InputLength;
        if (padded)
            d[1 + diversificationInput.Length] = 0x80;
        return AesCmac.ComputeBlocks(masterKey, d, useK2: padded);
    }

    /// <summary>Construit M = UID || AID || identifiant système.</summary>
    public static byte[] BuildInput(ReadOnlySpan<byte> uid, ReadOnlySpan<byte> applicationId, ReadOnlySpan<byte> systemIdentifier)
    {
        var input = new byte[uid.Length + applicationId.Length + systemIdentifier.Length];
        uid.CopyTo(input);
        applicationId.CopyTo(input.AsSpan(uid.Length));
        systemIdentifier.CopyTo(input.AsSpan(uid.Length + applicationId.Length));
        return input;
    }
}
