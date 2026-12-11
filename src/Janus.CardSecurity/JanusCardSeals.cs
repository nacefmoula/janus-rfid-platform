using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Janus.CardSecurity;

/// <summary>
/// Sceaux du modèle sans porte-monnaie (ADR-010 §5 et §7.1, lot 7.0) : sceau d'environnement (fichier 01),
/// sceau de contrat (fichier 02) et sceau de transaction v2. Chacun est un AES-CMAC tronqué à 8 octets,
/// calculé avec une clé propre à la carte (diversifiée par UID) : une donnée modifiée sans la clé, ou copiée
/// depuis une autre carte, ne se vérifie plus.
/// </summary>
/// <remarks>
/// Les sceaux d'environnement et de contrat utilisent la clé maître des sceaux de données, détenue par le
/// guichet qui écrit ; la borne ne fait que vérifier. Le sceau de transaction v2 utilise la clé de sceau de
/// transaction, comme le format v1 (<see cref="JanusCardKeys.ComputeTransactionMac"/>), sans les soldes ni
/// le numéro d'action. Chaque format commence par une étiquette distincte : un sceau ne peut pas servir pour
/// un autre format. Formats de simulation JANUS, figés par des vecteurs de test.
/// </remarks>
public static class JanusCardSeals
{
    /// <summary>Étiquette du sceau de transaction v2 (le format v1 commence par 0x01).</summary>
    public const byte TransactionV2Tag = 0x02;
    /// <summary>Étiquette du sceau d'une écriture au guichet (lot 7.2a).</summary>
    public const byte CardWriteTag = 0x03;
    /// <summary>Étiquette du sceau d'environnement.</summary>
    public const byte EnvironmentTag = 0x10;
    /// <summary>Étiquette du sceau de contrat.</summary>
    public const byte ContractTag = 0x11;

    /// <summary>Longueur d'un sceau, en octets.</summary>
    public const int SealLength = JanusCardKeys.TransactionMacLength;

    /// <summary>Sceau d'environnement (fichier 01), calculé avec la clé de données de la carte.</summary>
    public static byte[] ComputeEnvironmentSeal(ReadOnlySpan<byte> cardDataKey, string cardUid, SealedEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var writer = new SealWriter(EnvironmentTag, cardUid);
        writer.Day(environment.CardLastServiceDay);
        writer.Text(environment.ProfileCode);
        writer.OptionalDay(environment.ProfileLastServiceDay);
        return writer.Seal(cardDataKey);
    }

    /// <summary>Sceau de contrat (fichier 02), calculé avec la clé de données de la carte.</summary>
    public static byte[] ComputeContractSeal(ReadOnlySpan<byte> cardDataKey, string cardUid, SealedContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var writer = new SealWriter(ContractTag, cardUid);
        writer.Byte(contract.Index);
        writer.Text(contract.ProductCode);
        writer.Day(contract.FirstServiceDay);
        writer.Day(contract.LastServiceDay);
        WritePerimeter(writer, contract.WholeNetwork, contract.Lines);
        writer.Byte(contract.VariantCode);
        writer.Text(contract.SaleEquipmentId);
        writer.Int64(contract.SaleNumber);
        return writer.Seal(cardDataKey);
    }

    /// <summary>Sceau de transaction v2 d'un passage, calculé par la carte avec sa clé de sceau de transaction.</summary>
    public static byte[] ComputeTransactionSealV2(ReadOnlySpan<byte> cardMacKey, string cardUid, SealedPassage passage)
    {
        ArgumentNullException.ThrowIfNull(passage);
        ArgumentOutOfRangeException.ThrowIfNegative(passage.TransactionCounter);
        var writer = new SealWriter(TransactionV2Tag, cardUid);
        writer.Int64(passage.TransactionCounter);
        writer.Int64(passage.OccurredAt.ToUnixTimeMilliseconds());
        writer.Text(passage.EquipmentId);
        writer.Byte(passage.ContractIndex);
        writer.Text(passage.SaleEquipmentId);
        writer.Int64(passage.SaleNumber);
        writer.Text(passage.LineId);
        writer.Text(passage.SectionId);
        return writer.Seal(cardMacKey);
    }

    /// <summary>
    /// Sceau d'une écriture au guichet (lot 7.2a, décision G13), calculé par la carte avec sa clé de sceau de transaction
    /// au moment où l'écriture avance son compteur : il lie la vente (guichet et numéro) à ce compteur.
    /// </summary>
    public static byte[] ComputeCardWriteSeal(ReadOnlySpan<byte> cardMacKey, string cardUid, SealedCardWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentOutOfRangeException.ThrowIfNegative(write.TransactionCounter);
        var writer = new SealWriter(CardWriteTag, cardUid);
        writer.Int64(write.TransactionCounter);
        writer.Int64(write.OccurredAt.ToUnixTimeMilliseconds());
        writer.Text(write.EquipmentId);
        writer.Int64(write.SaleNumber);
        writer.OptionalByte(write.ContractIndex);
        return writer.Seal(cardMacKey);
    }

    /// <summary>Vérifie le sceau d'une écriture au guichet (clé maître de sceau de transaction).</summary>
    public static bool VerifyCardWriteSeal(ReadOnlySpan<byte> macMasterKey, string cardUid, SealedCardWrite write, string? sealHex) =>
        Matches(ComputeCardWriteSeal(JanusCardKeys.DeriveCardKey(macMasterKey, cardUid), cardUid, write), sealHex);

    /// <summary>Vérifie un sceau d'environnement (clé maître des sceaux de données).</summary>
    public static bool VerifyEnvironmentSeal(ReadOnlySpan<byte> dataSealMasterKey, string cardUid, SealedEnvironment environment, string? sealHex) =>
        Matches(ComputeEnvironmentSeal(JanusCardKeys.DeriveCardKey(dataSealMasterKey, cardUid), cardUid, environment), sealHex);

    /// <summary>Vérifie un sceau de contrat (clé maître des sceaux de données).</summary>
    public static bool VerifyContractSeal(ReadOnlySpan<byte> dataSealMasterKey, string cardUid, SealedContract contract, string? sealHex) =>
        Matches(ComputeContractSeal(JanusCardKeys.DeriveCardKey(dataSealMasterKey, cardUid), cardUid, contract), sealHex);

    /// <summary>Vérifie un sceau de transaction v2 (clé maître de sceau de transaction).</summary>
    public static bool VerifyTransactionSealV2(ReadOnlySpan<byte> macMasterKey, string cardUid, SealedPassage passage, string? sealHex) =>
        Matches(ComputeTransactionSealV2(JanusCardKeys.DeriveCardKey(macMasterKey, cardUid), cardUid, passage), sealHex);

    /// <summary>Comparaison en temps constant ; un sceau mal formé est simplement invalide.</summary>
    private static bool Matches(byte[] expected, string? sealHex)
    {
        if (sealHex is null || sealHex.Length != 2 * SealLength)
            return false;
        byte[] received;
        try
        {
            received = Convert.FromHexString(sealHex);
        }
        catch (FormatException)
        {
            return false;
        }
        return CryptographicOperations.FixedTimeEquals(expected, received);
    }

    /// <summary>Périmètre canonique : lignes et sections triées, sans doublon, pour qu'un même périmètre ait un seul sceau.</summary>
    private static void WritePerimeter(SealWriter writer, bool wholeNetwork, IReadOnlyList<SealedLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (wholeNetwork != (lines.Count == 0))
            throw new ArgumentException("A perimeter is either the whole network or at least one line.", nameof(lines));
        var ordered = lines.OrderBy(l => l.LineId, StringComparer.Ordinal).ToArray();
        if (ordered.Select(l => l.LineId).Distinct(StringComparer.Ordinal).Count() != ordered.Length)
            throw new ArgumentException("A line appears twice in the perimeter.", nameof(lines));
        writer.Byte(wholeNetwork ? 1 : 0);
        writer.Count(ordered.Length);
        foreach (var line in ordered)
        {
            var sections = line.SectionIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (sections.Length == 0)
                throw new ArgumentException("A covered line must list at least one section.", nameof(lines));
            writer.Text(line.LineId);
            writer.Count(sections.Length);
            foreach (var section in sections)
                writer.Text(section);
        }
    }

    /// <summary>Encodage gros-boutiste des données scellées : étiquette, UID (longueur + octets), puis les champs.</summary>
    private sealed class SealWriter
    {
        private readonly List<byte> _buffer = [];

        public SealWriter(byte tag, string cardUid)
        {
            var uid = JanusCardKeys.UidBytes(cardUid);
            _buffer.Add(tag);
            _buffer.Add((byte)uid.Length);
            _buffer.AddRange(uid);
        }

        public void Byte(int value)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, byte.MaxValue);
            _buffer.Add((byte)value);
        }

        public void Count(int value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, checked((ushort)value));
            _buffer.AddRange(bytes);
        }

        public void Int64(long value)
        {
            Span<byte> bytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(bytes, value);
            _buffer.AddRange(bytes);
        }

        public void Day(DateOnly day)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, day.DayNumber);
            _buffer.AddRange(bytes);
        }

        public void OptionalByte(int? value)
        {
            _buffer.Add(value is null ? (byte)0 : (byte)1);
            if (value is { } present)
                Byte(present);
        }

        public void OptionalDay(DateOnly? day)
        {
            _buffer.Add(day is null ? (byte)0 : (byte)1);
            if (day is { } value)
                Day(value);
        }

        public void Text(string value)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            var bytes = Encoding.UTF8.GetBytes(value);
            Count(bytes.Length);
            _buffer.AddRange(bytes);
        }

        public byte[] Seal(ReadOnlySpan<byte> key) => AesCmac.Compute(key, [.. _buffer])[..SealLength];
    }
}

/// <summary>Données couvertes par le sceau d'environnement (fichier 01).</summary>
/// <param name="CardLastServiceDay">Dernière journée de service de la carte.</param>
/// <param name="ProfileCode">Code du profil.</param>
/// <param name="ProfileLastServiceDay">Dernière journée du profil, ou null (civil).</param>
public sealed record SealedEnvironment(DateOnly CardLastServiceDay, string ProfileCode, DateOnly? ProfileLastServiceDay);

/// <summary>Une ligne couverte et ses sections.</summary>
/// <param name="LineId">Code de la ligne.</param>
/// <param name="SectionIds">Sections couvertes.</param>
public sealed record SealedLine(string LineId, IReadOnlyList<string> SectionIds);

/// <summary>Données couvertes par le sceau de contrat (fichier 02).</summary>
/// <param name="Index">Emplacement du contrat.</param>
/// <param name="ProductCode">Code du produit.</param>
/// <param name="FirstServiceDay">Première journée couverte.</param>
/// <param name="LastServiceDay">Dernière journée couverte.</param>
/// <param name="WholeNetwork">Tout le réseau.</param>
/// <param name="Lines">Lignes et sections couvertes (vide pour tout le réseau).</param>
/// <param name="VariantCode">Variante : 0 tous les jours, 1 dimanches et jours fériés.</param>
/// <param name="SaleEquipmentId">Guichet vendeur.</param>
/// <param name="SaleNumber">Numéro de vente du guichet.</param>
public sealed record SealedContract(
    int Index,
    string ProductCode,
    DateOnly FirstServiceDay,
    DateOnly LastServiceDay,
    bool WholeNetwork,
    IReadOnlyList<SealedLine> Lines,
    byte VariantCode,
    string SaleEquipmentId,
    long SaleNumber);

/// <summary>Données couvertes par le sceau de transaction v2 d'un passage.</summary>
/// <param name="OccurredAt">Heure du passage selon le véhicule (milliseconde).</param>
/// <param name="EquipmentId">Borne qui a écrit la carte : pour la plateforme, la borne authentifiée.</param>
/// <param name="TransactionCounter">Compteur de la carte après la transaction.</param>
/// <param name="ContractIndex">Emplacement de l'abonnement utilisé.</param>
/// <param name="SaleEquipmentId">Guichet de la vente de cet abonnement.</param>
/// <param name="SaleNumber">Numéro de vente de cet abonnement.</param>
/// <param name="LineId">Ligne de montée.</param>
/// <param name="SectionId">Section de montée.</param>
public sealed record SealedPassage(
    DateTimeOffset OccurredAt,
    string EquipmentId,
    long TransactionCounter,
    int ContractIndex,
    string SaleEquipmentId,
    long SaleNumber,
    string LineId,
    string SectionId);

/// <summary>Données couvertes par le sceau d'une écriture au guichet (lot 7.2a).</summary>
/// <param name="OccurredAt">Heure de la vente selon le guichet (milliseconde).</param>
/// <param name="EquipmentId">Guichet qui a écrit la carte : pour la plateforme, le guichet authentifié.</param>
/// <param name="TransactionCounter">Compteur de la carte après l'écriture.</param>
/// <param name="SaleNumber">Numéro de la vente du guichet.</param>
/// <param name="ContractIndex">Emplacement du contrat écrit, ou null (environnement : renouvellement de profil).</param>
public sealed record SealedCardWrite(
    DateTimeOffset OccurredAt,
    string EquipmentId,
    long TransactionCounter,
    long SaleNumber,
    int? ContractIndex);
