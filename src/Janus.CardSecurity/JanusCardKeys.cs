using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Janus.CardSecurity;

/// <summary>
/// Clés et sceau propres à l'application JANUS sur la carte. Le format du sceau est un format de
/// simulation JANUS : le Transaction MAC réel de la DESFire EV3 (documentation NXP sous accord de
/// confidentialité) le remplacera au lot 6E sans changer les ports. Partagé par la borne (qui scelle)
/// et la plateforme (qui vérifie, lot 6A.1).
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
    public static byte[] ComputeTransactionMac(ReadOnlySpan<byte> cardMacKey, string cardUid, SealedTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentException.ThrowIfNullOrWhiteSpace(transaction.EquipmentId);
        var uid = UidBytes(cardUid);
        var equipment = Encoding.UTF8.GetBytes(transaction.EquipmentId);
        // Format v1 : version | UID (longueur + octets) | compteur | solde avant | solde après | fichier 05 | heure (ms Unix) | équipement (longueur + UTF-8).
        var buffer = new byte[1 + 1 + uid.Length + 8 + 4 + 4 + 8 + 8 + 2 + equipment.Length];
        var span = buffer.AsSpan();
        span[0] = 0x01;
        span[1] = (byte)uid.Length;
        uid.CopyTo(span[2..]);
        var offset = 2 + uid.Length;
        BinaryPrimitives.WriteInt64BigEndian(span[offset..], transaction.TransactionCounter); offset += 8;
        BinaryPrimitives.WriteInt32BigEndian(span[offset..], transaction.WalletBeforeMillimes); offset += 4;
        BinaryPrimitives.WriteInt32BigEndian(span[offset..], transaction.WalletAfterMillimes); offset += 4;
        BinaryPrimitives.WriteInt64BigEndian(span[offset..], transaction.LastAppliedActionNumber); offset += 8;
        BinaryPrimitives.WriteInt64BigEndian(span[offset..], transaction.OccurredAt.ToUnixTimeMilliseconds()); offset += 8;
        BinaryPrimitives.WriteUInt16BigEndian(span[offset..], checked((ushort)equipment.Length)); offset += 2;
        equipment.CopyTo(span[offset..]);
        return AesCmac.Compute(cardMacKey, buffer)[..TransactionMacLength];
    }

    /// <summary>
    /// Vérifie un sceau de transaction remonté (SAM logiciel de la borne, SAM central de la plateforme).
    /// Comparaison en temps constant ; un sceau mal formé est simplement invalide.
    /// </summary>
    /// <param name="macMasterKey">Clé maître de sceau.</param>
    /// <param name="cardUid">UID de la carte.</param>
    /// <param name="transaction">Données scellées, reconstituées par le vérificateur.</param>
    /// <param name="transactionMacHex">Sceau remonté, 16 caractères hexadécimaux.</param>
    public static bool VerifyTransactionMac(ReadOnlySpan<byte> macMasterKey, string cardUid, SealedTransaction transaction, string? transactionMacHex)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (transactionMacHex is null || transactionMacHex.Length != 2 * TransactionMacLength)
            return false;
        byte[] received;
        try
        {
            received = Convert.FromHexString(transactionMacHex);
        }
        catch (FormatException)
        {
            return false;
        }
        var expected = ComputeTransactionMac(DeriveCardKey(macMasterKey, cardUid), cardUid, transaction);
        return CryptographicOperations.FixedTimeEquals(expected, received);
    }
}

/// <summary>Données couvertes par le sceau de transaction (format v1).</summary>
/// <param name="OccurredAt">Heure du passage selon le véhicule (milliseconde).</param>
/// <param name="EquipmentId">Équipement qui a écrit la carte : pour la plateforme, la borne authentifiée.</param>
/// <param name="TransactionCounter">Compteur de la carte après la transaction.</param>
/// <param name="WalletBeforeMillimes">Solde avant.</param>
/// <param name="WalletAfterMillimes">Solde après.</param>
/// <param name="LastAppliedActionNumber">Fichier 05 après la transaction.</param>
public sealed record SealedTransaction(
    DateTimeOffset OccurredAt,
    string EquipmentId,
    long TransactionCounter,
    int WalletBeforeMillimes,
    int WalletAfterMillimes,
    long LastAppliedActionNumber);
