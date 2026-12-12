using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Janus.Domain.Network;
using Janus.Domain.Offline;
using Janus.Domain.Organizations;

namespace Janus.Domain.Sales;

/// <summary>
/// Une vente du journal d'un guichet, telle que le guichet l'a signée (lot 7.2a, décision G3). Tous les champs entrent
/// dans la ligne canonique (<see cref="SaleJournalFormat.Canonical"/>) : la signature et l'empreinte couvrent la vente
/// entière. Les champs facultatifs dépendent du type (<see cref="SaleJournalFormat.Validate"/>).
/// </summary>
public sealed record SaleJournalLine
{
    /// <summary>Code du guichet (pour la plateforme : le guichet authentifié).</summary>
    public required string CounterCode { get; init; }
    /// <summary>Numéro de vente du guichet, continu à partir de 1.</summary>
    public required long SaleNumber { get; init; }
    /// <summary>Empreinte de la ligne précédente (<see cref="SaleJournalFormat.GenesisHash"/> pour la vente 1).</summary>
    public required string PreviousHash { get; init; }
    /// <summary>Heure de la vente selon le guichet, à la milliseconde.</summary>
    public required DateTimeOffset SoldAt { get; init; }
    /// <summary>Type (<see cref="SaleTypes"/>).</summary>
    public required string Type { get; init; }
    /// <summary>UID normalisé de la carte.</summary>
    public required string CardUid { get; init; }
    /// <summary>Porteur choisi par l'agent (identifiant seulement, jamais d'identité).</summary>
    public long? HolderId { get; init; }
    /// <summary>Justificatif contrôlé pour une attribution de profil.</summary>
    public long? ProofId { get; init; }
    /// <summary>Profil inscrit sur la carte (attribué, ou lu sur la carte pour un abonnement).</summary>
    public string? ProfileCode { get; init; }
    /// <summary>Dernière journée du profil inscrite sur la carte ; null pour un civil.</summary>
    public DateOnly? ProfileLastServiceDay { get; init; }
    /// <summary>Émission : dernière journée de validité de la carte.</summary>
    public DateOnly? CardLastServiceDay { get; init; }
    /// <summary>Contrat : code du produit.</summary>
    public string? ProductCode { get; init; }
    /// <summary>Contrat : emplacement (0 à 3).</summary>
    public int? ContractIndex { get; init; }
    /// <summary>Contrat : première journée couverte.</summary>
    public DateOnly? FirstServiceDay { get; init; }
    /// <summary>Contrat : dernière journée couverte (fin réelle affichée avant le paiement).</summary>
    public DateOnly? LastServiceDay { get; init; }
    /// <summary>Reconstitution : guichet de la vente d'origine.</summary>
    public string? OriginalSaleCounterCode { get; init; }
    /// <summary>Reconstitution : numéro de la vente d'origine.</summary>
    public long? OriginalSaleNumber { get; init; }
    /// <summary>Carte remplacée (émission d'une carte de remplacement, frais de nouvelle carte).</summary>
    public string? ReplacedCardUid { get; init; }
    /// <summary>Montant encaissé, en millimes.</summary>
    public required int AmountMillimes { get; init; }
    /// <summary>Version de la grille de prix utilisée par le guichet.</summary>
    public int? GridVersion { get; init; }
    /// <summary>Écriture carte : compteur de transactions de la carte après l'écriture.</summary>
    public long? CardCounter { get; init; }
    /// <summary>Écriture carte : sceau de l'écriture (16 caractères hexadécimaux).</summary>
    public string? CardSeal { get; init; }
    /// <summary>Écriture carte : version de la clé de sceau.</summary>
    public short? KeyVersion { get; init; }
}

/// <summary>
/// Format du journal signé des ventes (décision G3, contrat figé par des vecteurs de test : ne jamais le modifier).
/// <list type="bullet">
/// <item>Ligne canonique : <c>JANUS-SALE/1</c> puis les 23 champs de <see cref="SaleJournalLine"/> dans l'ordre, séparés
/// par <c>|</c> ; un champ absent est vide ; dates <c>yyyy-MM-dd</c>, heure en millisecondes Unix, nombres invariants.
/// Aucun champ ne peut contenir <c>|</c> (formats contrôlés par <see cref="Validate"/>).</item>
/// <item>Empreinte : SHA-256 de la ligne en UTF-8, en hexadécimal majuscule. Chaque ligne porte l'empreinte de la
/// précédente : retirer ou réécrire une vente casse la chaîne.</item>
/// <item>Signature : ECDSA P-256 avec SHA-256 sur la ligne en UTF-8, format IEEE P1363 (r‖s, 64 octets), en hexadécimal
/// majuscule. Seul le guichet détient la clé privée : la plateforme vérifie une vente mais ne peut pas en fabriquer.</item>
/// </list>
/// </summary>
public static class SaleJournalFormat
{
    /// <summary>Préfixe de version de la ligne canonique.</summary>
    public const string Prefix = "JANUS-SALE/1";

    /// <summary>Empreinte précédente de la vente 1.</summary>
    public static readonly string GenesisHash = new('0', JanusSchemaLimits.Sha256HexLength);

    /// <summary>Longueur d'une signature en hexadécimal (64 octets).</summary>
    public const int SignatureHexLength = 128;

    /// <summary>Longueur d'un sceau d'écriture carte en hexadécimal (8 octets).</summary>
    public const int CardSealHexLength = 16;

    /// <summary>Longueur maximale d'une ligne canonique.</summary>
    public const int MaxLineLength = 1024;

    /// <summary>Ligne canonique signée.</summary>
    public static string Canonical(SaleJournalLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string[] fields =
        [
            Prefix,
            line.CounterCode,
            Number(line.SaleNumber),
            line.PreviousHash,
            Number(line.SoldAt.ToUnixTimeMilliseconds()),
            line.Type,
            line.CardUid,
            Number(line.HolderId),
            Number(line.ProofId),
            line.ProfileCode ?? "",
            Day(line.ProfileLastServiceDay),
            Day(line.CardLastServiceDay),
            line.ProductCode ?? "",
            Number(line.ContractIndex),
            Day(line.FirstServiceDay),
            Day(line.LastServiceDay),
            line.OriginalSaleCounterCode ?? "",
            Number(line.OriginalSaleNumber),
            line.ReplacedCardUid ?? "",
            Number(line.AmountMillimes),
            Number(line.GridVersion),
            Number(line.CardCounter),
            line.CardSeal ?? "",
            Number(line.KeyVersion),
        ];
        return string.Join('|', fields);
    }

    /// <summary>Empreinte d'une ligne canonique (SHA-256, hexadécimal majuscule).</summary>
    public static string Hash(string canonicalLine)
    {
        ArgumentNullException.ThrowIfNull(canonicalLine);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalLine)));
    }

    /// <summary>Signe une ligne canonique avec la clé privée du guichet (guichet simulé et tests).</summary>
    public static string Sign(ECDsa key, string canonicalLine)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(canonicalLine);
        return Convert.ToHexString(key.SignData(Encoding.UTF8.GetBytes(canonicalLine), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    /// <summary>Vérifie la signature d'une ligne avec la clé publique enregistrée du guichet. Une signature mal formée est fausse.</summary>
    public static bool VerifySignature(string publicKey, string canonicalLine, string? signatureHex)
    {
        ArgumentNullException.ThrowIfNull(publicKey);
        ArgumentNullException.ThrowIfNull(canonicalLine);
        if (signatureHex is null || signatureHex.Length != SignatureHexLength || !IsUpperHex(signatureHex))
            return false;
        using var key = SaleJournalKeys.Import(publicKey);
        return key is not null && key.VerifyData(Encoding.UTF8.GetBytes(canonicalLine), Convert.FromHexString(signatureHex),
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <summary>
    /// Contrôle de forme d'une ligne : null si elle est bien formée, sinon le nom du champ fautif (renvoyé au guichet).
    /// Chaque type a ses champs obligatoires et ses champs interdits ; un champ interdit présent rend la ligne mal formée.
    /// </summary>
    public static string? Validate(SaleJournalLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (!OrganizationCodes.IsValidTerminalCode(line.CounterCode))
            return "counterCode";
        if (line.SaleNumber < 1)
            return "saleNumber";
        if (line.PreviousHash is not { Length: JanusSchemaLimits.Sha256HexLength } || !IsUpperHex(line.PreviousHash))
            return "previousHash";
        if (line.SoldAt.ToUnixTimeMilliseconds() <= 0)
            return "soldAt";
        if (!SaleTypes.All.Contains(line.Type))
            return "type";
        if (!IsValidCardUid(line.CardUid))
            return "cardUid";
        if (line.HolderId is <= 0)
            return "holderId";
        if (line.ProofId is <= 0 || (line.ProofId is not null && (line.HolderId is null || !SaleTypes.AttributesProfile(line.Type))))
            return "proofId";
        if (line.AmountMillimes is < 0 or > SaleRules.MaxAmountMillimes)
            return "amountMillimes";
        if (line.GridVersion is <= 0)
            return "gridVersion";
        if (line.ReplacedCardUid is not null && (!IsValidCardUid(line.ReplacedCardUid) || line.ReplacedCardUid == line.CardUid))
            return "replacedCardUid";
        return ValidateCardWrite(line) ?? ValidateForType(line);
    }

    /// <summary>UID de carte accepté dans une ligne : 1 à 64 caractères <c>A-Z</c>, <c>0-9</c> et <c>-</c>, commençant par une lettre ou un chiffre.</summary>
    public static bool IsValidCardUid(string? uid) =>
        uid is { Length: > 0 and <= JanusSchemaLimits.CardUidMaxLength } && IsUpperAlphanumeric(uid[0]) && uid.All(c => IsUpperAlphanumeric(c) || c == '-');

    private static string? ValidateCardWrite(SaleJournalLine line)
    {
        var hasWrite = line.CardCounter is not null || line.CardSeal is not null || line.KeyVersion is not null;
        if (!SaleTypes.WritesCard(line.Type))
            return hasWrite ? "cardCounter" : null;
        if (line.CardCounter is not >= 1)
            return "cardCounter";
        if (line.CardSeal is not { Length: CardSealHexLength } || !IsUpperHex(line.CardSeal))
            return "cardSeal";
        return line.KeyVersion is >= 0 and <= byte.MaxValue ? null : "keyVersion";
    }

    private static string? ValidateForType(SaleJournalLine line)
    {
        var hasContract = line.ProductCode is not null || line.ContractIndex is not null || line.FirstServiceDay is not null || line.LastServiceDay is not null;
        var hasOriginal = line.OriginalSaleCounterCode is not null || line.OriginalSaleNumber is not null;
        var hasProfile = line.ProfileCode is not null || line.ProfileLastServiceDay is not null;
        switch (line.Type)
        {
            case SaleTypes.CardIssue:
            case SaleTypes.ProfileRenewal:
                if (!NetworkCodes.IsValid(line.ProfileCode))
                    return "profileCode";
                if (line.Type == SaleTypes.CardIssue ? line.CardLastServiceDay is null : line.CardLastServiceDay is not null)
                    return "cardLastServiceDay";
                if (line.Type == SaleTypes.ProfileRenewal && line.ReplacedCardUid is not null)
                    return "replacedCardUid";
                return hasContract ? "productCode" : hasOriginal ? "originalSaleNumber" : null;
            case SaleTypes.Subscription:
            case SaleTypes.Reconstitution:
                if (!NetworkCodes.IsValid(line.ProfileCode))
                    return "profileCode";
                if (!NetworkCodes.IsValid(line.ProductCode))
                    return "productCode";
                if (line.ContractIndex is not (>= 0 and < CardLayout.MaxContracts))
                    return "contractIndex";
                if (line.FirstServiceDay is not { } first || line.LastServiceDay is not { } last || last < first)
                    return "lastServiceDay";
                if (line.CardLastServiceDay is not null)
                    return "cardLastServiceDay";
                if (line.ReplacedCardUid is not null)
                    return "replacedCardUid";
                if (line.Type == SaleTypes.Subscription)
                    return hasOriginal ? "originalSaleNumber" : line.GridVersion is null ? "gridVersion" : null;
                return OrganizationCodes.IsValidTerminalCode(line.OriginalSaleCounterCode) && line.OriginalSaleNumber is >= 1 ? null : "originalSaleNumber";
            case SaleTypes.NewCardFee:
                if (line.ReplacedCardUid is null)
                    return "replacedCardUid";
                if (line.GridVersion is null)
                    return "gridVersion";
                return hasProfile ? "profileCode" : line.CardLastServiceDay is not null ? "cardLastServiceDay"
                    : hasContract ? "productCode" : hasOriginal ? "originalSaleNumber" : null;
            default:
                return "type";
        }
    }

    private static string Number(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static string Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    private static bool IsUpperHex(string text) => text.All(c => c is (>= '0' and <= '9') or (>= 'A' and <= 'F'));

    private static bool IsUpperAlphanumeric(char c) => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9');
}

/// <summary>Clés publiques des journaux de guichet : ECDSA P-256, SubjectPublicKeyInfo DER en base64 (décision G3).</summary>
public static class SaleJournalKeys
{
    /// <summary>Longueur maximale d'une clé publique en base64 (une clé P-256 en fait 124).</summary>
    public const int MaxLength = 200;

    private const string P256Oid = "1.2.840.10045.3.1.7";

    /// <summary>Forme canonique d'une clé publique P-256 saisie ; null si elle est absente, mal formée ou d'une autre courbe.</summary>
    public static string? Normalize(string? publicKey)
    {
        using var key = Import(publicKey);
        return key is null ? null : Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Libellé public d'où dérive la clé du guichet de démonstration (lot 7.2b-2, H16).</summary>
    public const string DemoCounterKeyLabel = "JANUS-SIMULATION-ONLY/DEMO-COUNTER-JOURNAL/v1";

    /// <summary>
    /// Clé privée du journal du guichet de démonstration <c>COUNTER-DEMO-01</c> (lot 7.2b-2, H16), dérivée publiquement du
    /// libellé <see cref="DemoCounterKeyLabel"/> comme les clés de <c>SimulationKeySet.Test</c> : <b>aucune valeur secrète</b>.
    /// N'importe qui peut signer une vente avec elle : la plateforme refuse sa clé publique hors Development.
    /// </summary>
    public static ECDsa CreateDemoCounterKey()
    {
        // Scalaire privé = SHA-256 du libellé (inférieur à l'ordre de P-256 pour ce libellé, vérifié par test).
        var d = SHA256.HashData(Encoding.UTF8.GetBytes(DemoCounterKeyLabel));
        return ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = d });
    }

    /// <summary>Clé publique du guichet de démonstration, au format enregistré.</summary>
    public static string DemoCounterPublicKey { get; } = ExportDemoPublicKey();

    /// <summary>Vrai si la clé publique (forme canonique) est celle, publique, du guichet de démonstration.</summary>
    public static bool IsDemoCounterKey(string? publicKey) => string.Equals(Normalize(publicKey), DemoCounterPublicKey, StringComparison.Ordinal);

    private static string ExportDemoPublicKey()
    {
        using var key = CreateDemoCounterKey();
        return Export(key);
    }

    /// <summary>Clé publique P-256 au format enregistré.</summary>
    public static string Export(ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    internal static ECDsa? Import(string? publicKey)
    {
        if (string.IsNullOrWhiteSpace(publicKey) || publicKey.Length > MaxLength)
            return null;
        var key = ECDsa.Create();
        try
        {
            var der = Convert.FromBase64String(publicKey.Trim());
            key.ImportSubjectPublicKeyInfo(der, out var read);
            if (read != der.Length || key.KeySize != 256 || key.ExportParameters(includePrivateParameters: false).Curve.Oid.Value != P256Oid)
            {
                key.Dispose();
                return null;
            }
            return key;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            key.Dispose();
            return null;
        }
    }
}
