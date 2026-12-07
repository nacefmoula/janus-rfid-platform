using System.Buffers.Binary;
using System.Text;
using Janus.Edge.Hardware;

namespace Janus.Edge.Crypto;

/// <summary>
/// Clés et sceau propres à l'application JANUS sur la carte. Le format du sceau est un format de
/// simulation JANUS : le Transaction MAC réel de la DESFire EV3 (documentation NXP sous accord de
/// confidentialité) le remplacera au lot 6E sans changer les ports.
/// </summary>
public static class JanusCardKeys
{
    /// <summary>Identifiant d'application (AID) JANUS sur la carte, 3 octets.</summary>
    public static ReadOnlySpan<byte> ApplicationId => [0x4A, 0x4E, 0x01];

    /// <summary>Longueur du sceau de transaction, en octets (comme le Transaction MAC DESFire).</summary>
    public const int TransactionMacLength = 8;

    private static ReadOnlySpan<byte> SystemIdentifier => "JANUS"u8;

    /// <summary>Clé de la carte dérivée de la clé maître et de son UID (AN10922).</summary>
    /// <param name="masterKey">Clé maître du SAM.</param>
    /// <param name="cardUid">UID hexadécimal (4 à 10 octets).</param>
    public static byte[] DeriveCardKey(ReadOnlySpan<byte> masterKey, string cardUid) =>
        KeyDiversification.DiversifyAes128(masterKey,
            KeyDiversification.BuildInput(UidBytes(cardUid), ApplicationId, SystemIdentifier));

    /// <summary>Octets de l'UID hexadécimal.</summary>
    /// <exception cref="ArgumentException">UID non hexadécimal ou hors de 4 à 10 octets.</exception>
    public static byte[] UidBytes(string cardUid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardUid);
        byte[] bytes;
        try
        {
            bytes = Convert.FromHexString(cardUid.Trim());
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("A card UID must be hexadecimal.", nameof(cardUid), ex);
        }
        if (bytes.Length is < 4 or > 10)
            throw new ArgumentException("A card UID must be 4 to 10 bytes.", nameof(cardUid));
        return bytes;
    }

    /// <summary>Réponse de la carte au défi d'authentification : CMAC(clé carte, défi || UID).</summary>
    public static byte[] ChallengeResponse(ReadOnlySpan<byte> cardAuthKey, ReadOnlySpan<byte> challenge, string cardUid)
    {
        var uid = UidBytes(cardUid);
        var message = new byte[challenge.Length + uid.Length];
        challenge.CopyTo(message);
        uid.CopyTo(message.AsSpan(challenge.Length));
        return AesCmac.Compute(cardAuthKey, message);
    }

    /// <summary>Sceau de transaction : CMAC tronqué à 8 octets des données scellées.</summary>
    public static byte[] ComputeTransactionMac(
        ReadOnlySpan<byte> cardMacKey,
        string cardUid,
        TransactionContext context,
        long transactionCounter,
        int walletBeforeMillimes,
        int walletAfterMillimes,
        long lastAppliedActionNumber)
    {
        ArgumentNullException.ThrowIfNull(context);
        var uid = UidBytes(cardUid);
        var equipment = Encoding.UTF8.GetBytes(context.EquipmentId);
        // Format v1 : version | UID (longueur + octets) | compteur | solde avant | solde après | fichier 05 | heure (ms Unix) | équipement (longueur + UTF-8).
        var buffer = new byte[1 + 1 + uid.Length + 8 + 4 + 4 + 8 + 8 + 2 + equipment.Length];
        var span = buffer.AsSpan();
        span[0] = 0x01;
        span[1] = (byte)uid.Length;
        uid.CopyTo(span[2..]);
        var offset = 2 + uid.Length;
        BinaryPrimitives.WriteInt64BigEndian(span[offset..], transactionCounter); offset += 8;
        BinaryPrimitives.WriteInt32BigEndian(span[offset..], walletBeforeMillimes); offset += 4;
        BinaryPrimitives.WriteInt32BigEndian(span[offset..], walletAfterMillimes); offset += 4;
        BinaryPrimitives.WriteInt64BigEndian(span[offset..], lastAppliedActionNumber); offset += 8;
        BinaryPrimitives.WriteInt64BigEndian(span[offset..], context.OccurredAt.ToUnixTimeMilliseconds()); offset += 8;
        BinaryPrimitives.WriteUInt16BigEndian(span[offset..], checked((ushort)equipment.Length)); offset += 2;
        equipment.CopyTo(span[offset..]);
        return AesCmac.Compute(cardMacKey, buffer)[..TransactionMacLength];
    }
}
