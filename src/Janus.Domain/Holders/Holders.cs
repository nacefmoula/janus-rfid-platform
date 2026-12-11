using System.Globalization;
using System.Text;
using Janus.Domain.Catalog;

namespace Janus.Domain.Holders;

/// <summary>
/// Porteur d'une organisation (lot 7.1c, ADR-010 §2.5). Données personnelles minimales : nom, prénom et date de naissance
/// (D2 : pas de CIN, d'adresse, de téléphone ni de photo). Seules la rectification et l'effacement les modifient (D1) ; un
/// porteur effacé garde son identifiant, sans identité (D5).
/// </summary>
public sealed class Holder
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation propriétaire, jamais modifiée.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Identifiant de requête du client (création idempotente, D6).</summary>
    public Guid RequestId { get; set; }
    /// <summary>Nom ; null une fois le porteur effacé.</summary>
    public string? LastName { get; set; }
    /// <summary>Prénom ; null une fois le porteur effacé.</summary>
    public string? FirstName { get; set; }
    /// <summary>Date de naissance ; null une fois le porteur effacé.</summary>
    public DateOnly? BirthDate { get; set; }
    /// <summary>Révision de l'identité : 1 à la création, +1 à chaque rectification ou à l'effacement.</summary>
    public int IdentityRevision { get; set; }
    /// <summary>Acteur authentifié de la création.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur de la création.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Horodatage de l'effacement ; null tant que le porteur n'est pas effacé.</summary>
    public DateTimeOffset? ErasedAt { get; set; }
    /// <summary>Acteur de l'effacement.</summary>
    public string? ErasedBy { get; set; }

    /// <summary>Le porteur est-il effacé ?</summary>
    public bool IsErased => ErasedAt is not null;
}

/// <summary>
/// Justificatif d'un porteur : une <b>référence</b> à un document contrôlé au guichet, jamais une copie (D3). Seules la
/// référence et l'émetteur sont effacés avec le porteur ; le profil justifié reste, sans identité associée.
/// </summary>
public sealed class HolderProof
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation propriétaire (celle du porteur).</summary>
    public int OrganizationId { get; set; }
    /// <summary>Porteur.</summary>
    public long HolderId { get; set; }
    /// <summary>Identifiant de requête du client (ajout idempotent, D6).</summary>
    public Guid RequestId { get; set; }
    /// <summary>Profil justifié (scolaire, universitaire ou gratuité).</summary>
    public int ProfileId { get; set; }
    /// <summary>Référence du document ; null une fois le porteur effacé.</summary>
    public string? DocumentReference { get; set; }
    /// <summary>Émetteur du document (facultatif) ; null une fois le porteur effacé.</summary>
    public string? Issuer { get; set; }
    /// <summary>Journée de service du contrôle au guichet (calculée par le serveur).</summary>
    public DateOnly VerifiedOn { get; set; }
    /// <summary>
    /// Dernière journée justifiée, calculée une fois pour toutes à l'ajout : la fin du document pour une gratuité, la
    /// première fin d'année strictement après le contrôle pour le scolaire et l'universitaire (D7).
    /// </summary>
    public DateOnly LastValidDay { get; set; }
    /// <summary>Acteur authentifié.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Retrait d'un justificatif (en ajout seul) : à partir de sa journée, le justificatif ne justifie plus rien.</summary>
public sealed class HolderProofWithdrawal
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation propriétaire (celle du justificatif).</summary>
    public int OrganizationId { get; set; }
    /// <summary>Justificatif retiré (au plus un retrait par justificatif).</summary>
    public long ProofId { get; set; }
    /// <summary>Journée de service du retrait.</summary>
    public DateOnly WithdrawnOn { get; set; }
    /// <summary>Code motif (voir <see cref="HolderReasonCodes"/>).</summary>
    public required string ReasonCode { get; set; }
    /// <summary>Acteur authentifié.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Journal d'audit d'un porteur (en ajout seul). Il ne contient <b>aucune valeur personnelle</b> : l'action, le code motif et
/// le nom des champs modifiés (D4). Il survit donc à l'effacement sans rien révéler.
/// </summary>
public sealed class HolderAuditLog
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation propriétaire (celle du porteur).</summary>
    public int OrganizationId { get; set; }
    /// <summary>Porteur.</summary>
    public long HolderId { get; set; }
    /// <summary>Action (voir <see cref="HolderAuditActions"/>).</summary>
    public required string Action { get; set; }
    /// <summary>Code motif, obligatoire pour une rectification, un retrait ou un effacement.</summary>
    public string? ReasonCode { get; set; }
    /// <summary>Noms des champs modifiés, séparés par des virgules (jamais leurs valeurs).</summary>
    public string? ChangedFields { get; set; }
    /// <summary>Justificatif concerné (ajout ou retrait).</summary>
    public long? ProofId { get; set; }
    /// <summary>Acteur authentifié.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Actions du journal d'audit des porteurs (contrainte CK_HolderAuditLogs_Action).</summary>
public static class HolderAuditActions
{
    /// <summary>Création du porteur.</summary>
    public const string Created = "CREATED";
    /// <summary>Rectification de l'identité.</summary>
    public const string Rectified = "RECTIFIED";
    /// <summary>Ajout d'un justificatif.</summary>
    public const string ProofAdded = "PROOF_ADDED";
    /// <summary>Retrait d'un justificatif.</summary>
    public const string ProofWithdrawn = "PROOF_WITHDRAWN";
    /// <summary>Effacement du porteur.</summary>
    public const string Erased = "ERASED";

    /// <summary>Toutes les actions, dans l'ordre de la contrainte.</summary>
    public static readonly IReadOnlyList<string> All = [Created, Rectified, ProofAdded, ProofWithdrawn, Erased];

    /// <summary>L'action exige-t-elle un code motif ?</summary>
    public static bool RequiresReason(string action) => action is Rectified or ProofWithdrawn or Erased;
}

/// <summary>
/// Codes motifs fermés (D4) : un motif libre pourrait contenir des données personnelles, qui resteraient dans un journal
/// en ajout seul que l'effacement ne peut pas atteindre.
/// </summary>
public static class HolderReasonCodes
{
    /// <summary>Demande du porteur (rectification, effacement).</summary>
    public const string HolderRequest = "HOLDER_REQUEST";
    /// <summary>Erreur de saisie.</summary>
    public const string DataEntryError = "DATA_ENTRY_ERROR";
    /// <summary>Document non valable.</summary>
    public const string DocumentInvalid = "DOCUMENT_INVALID";
    /// <summary>Fraude présumée.</summary>
    public const string FraudSuspected = "FRAUD_SUSPECTED";
    /// <summary>But du traitement atteint (fin de conservation).</summary>
    public const string PurposeEnded = "PURPOSE_ENDED";

    /// <summary>Tous les codes, dans l'ordre de la contrainte.</summary>
    public static readonly IReadOnlyList<string> All = [HolderRequest, DataEntryError, DocumentInvalid, FraudSuspected, PurposeEnded];

    /// <summary>Normalise un code saisi ; null s'il est inconnu.</summary>
    public static string? Normalize(string? code)
    {
        var upper = code?.Trim().ToUpperInvariant();
        return upper is not null && All.Contains(upper) ? upper : null;
    }
}

/// <summary>États d'un justificatif à une journée donnée.</summary>
public static class HolderProofStatuses
{
    /// <summary>Le justificatif justifie la journée.</summary>
    public const string Valid = "VALID";
    /// <summary>La journée est après sa dernière journée justifiée.</summary>
    public const string Expired = "EXPIRED";
    /// <summary>Le justificatif a été retiré.</summary>
    public const string Withdrawn = "WITHDRAWN";
}

/// <summary>Refus d'une règle des porteurs : code d'erreur stable et message.</summary>
/// <param name="Code">Code d'erreur (champ <c>error</c> de la réponse).</param>
/// <param name="Message">Message lisible, sans aucune valeur saisie.</param>
public sealed record HolderRefusal(string Code, string Message);

/// <summary>Identité normalisée d'un porteur.</summary>
/// <param name="LastName">Nom.</param>
/// <param name="FirstName">Prénom.</param>
/// <param name="BirthDate">Date de naissance.</param>
public sealed record HolderIdentity(string LastName, string FirstName, DateOnly BirthDate);

/// <summary>Règles de l'identité d'un porteur (lot 7.1c).</summary>
public static class HolderIdentityRules
{
    /// <summary>Plus ancienne date de naissance acceptée.</summary>
    public static readonly DateOnly MinBirthDate = new(1900, 1, 1);

    /// <summary>Longueur minimale d'un préfixe de recherche.</summary>
    public const int MinSearchPrefixLength = 2;

    /// <summary>
    /// Normalise un nom ou un prénom : forme NFC, espaces retirés aux bords et fusionnés. Lettres de toute écriture (latine,
    /// arabe…) avec leurs signes diacritiques, espace, trait d'union et apostrophe ; commence et finit par une lettre ;
    /// 1 à <see cref="JanusSchemaLimits.HolderNameMaxLength"/> caractères. Null si invalide.
    /// </summary>
    public static string? NormalizeName(string? text)
    {
        if (text is null)
            return null;
        string normalized;
        try
        {
            normalized = text.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return null; // séquence Unicode invalide
        }

        var builder = new StringBuilder(normalized.Length);
        var pendingSpace = false;
        foreach (var c in normalized)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }
            if (!IsNameCharacter(c))
                return null;
            if (pendingSpace)
                builder.Append(' ');
            pendingSpace = false;
            builder.Append(c);
        }

        var result = builder.ToString();
        if (result.Length is 0 or > JanusSchemaLimits.HolderNameMaxLength)
            return null;
        return IsLetterOrMark(result[0]) && IsLetterOrMark(result[^1]) ? result : null;
    }

    /// <summary>Valide une identité complète à la journée <paramref name="today"/>.</summary>
    public static (HolderIdentity? Identity, HolderRefusal? Refusal) Validate(string? lastName, string? firstName, DateOnly? birthDate, DateOnly today)
    {
        var last = NormalizeName(lastName);
        if (last is null)
            return (null, InvalidName("lastName"));
        var first = NormalizeName(firstName);
        if (first is null)
            return (null, InvalidName("firstName"));
        if (birthDate is not { } birth || birth < MinBirthDate || birth > today)
            return (null, new HolderRefusal("invalid_birth_date", "birthDate (yyyy-MM-dd) is required, from 1900-01-01 to today."));
        return (new HolderIdentity(last, first, birth), null);
    }

    /// <summary>
    /// Préfixe de recherche par nom, mis en minuscules : mêmes caractères qu'un nom, au moins
    /// <see cref="MinSearchPrefixLength"/> caractères. Null si invalide.
    /// </summary>
    public static string? NormalizeSearchPrefix(string? text)
    {
        var name = NormalizeName(text);
        // Minuscules et non majuscules : le préfixe est comparé à lower("LastName") de PostgreSQL (index de recherche).
#pragma warning disable CA1308
        return name is null || name.Length < MinSearchPrefixLength ? null : name.ToLowerInvariant();
#pragma warning restore CA1308
    }

    /// <summary>Noms des champs qui diffèrent entre l'identité courante et la nouvelle (ordre fixe).</summary>
    public static IReadOnlyList<string> ChangedFields(Holder current, HolderIdentity next)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(next);
        var changed = new List<string>(3);
        if (!string.Equals(current.LastName, next.LastName, StringComparison.Ordinal))
            changed.Add("lastName");
        if (!string.Equals(current.FirstName, next.FirstName, StringComparison.Ordinal))
            changed.Add("firstName");
        if (current.BirthDate != next.BirthDate)
            changed.Add("birthDate");
        return changed;
    }

    private static bool IsNameCharacter(char c) => IsLetterOrMark(c) || c is '-' or '\'';

    private static bool IsLetterOrMark(char c) => char.GetUnicodeCategory(c) is
        UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
        or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
        or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    private static HolderRefusal InvalidName(string field) => new("invalid_name",
        $"{field} must be 1 to {JanusSchemaLimits.HolderNameMaxLength} characters: letters, space, '-' and apostrophe, starting and ending with a letter.");
}

/// <summary>Justificatif validé, prêt à être enregistré.</summary>
/// <param name="DocumentReference">Référence normalisée.</param>
/// <param name="Issuer">Émetteur normalisé, ou null.</param>
/// <param name="VerifiedOn">Journée du contrôle.</param>
/// <param name="LastValidDay">Dernière journée justifiée.</param>
public sealed record ValidHolderProof(string DocumentReference, string? Issuer, DateOnly VerifiedOn, DateOnly LastValidDay);

/// <summary>Règles des justificatifs (lot 7.1c, ADR-010 §2.5 ; D3 et D7).</summary>
public static class HolderProofRules
{
    /// <summary>
    /// Normalise une référence de document : majuscules, 1 à <see cref="JanusSchemaLimits.HolderDocumentReferenceMaxLength"/>
    /// caractères <c>A-Z</c>, <c>0-9</c>, <c>-</c> et <c>/</c>, en commençant par une lettre ou un chiffre. Null si invalide.
    /// </summary>
    public static string? NormalizeReference(string? text)
    {
        var upper = text?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(upper) || upper.Length > JanusSchemaLimits.HolderDocumentReferenceMaxLength || !IsAsciiAlphanumeric(upper[0]))
            return null;
        foreach (var c in upper)
        {
            if (!IsAsciiAlphanumeric(c) && c is not '-' and not '/')
                return null;
        }
        return upper;
    }

    /// <summary>Expression régulière PostgreSQL équivalente (contrainte CK_HolderProofs_DocumentReference).</summary>
    public const string ReferenceSqlPattern = "^[A-Z0-9][A-Z0-9/-]{0,31}$";

    /// <summary>
    /// Normalise un émetteur facultatif : espaces fusionnés, sans caractère de contrôle, 1 à
    /// <see cref="JanusSchemaLimits.HolderIssuerMaxLength"/> caractères. Retourne (null, true) pour un émetteur absent et
    /// (null, false) pour un émetteur invalide.
    /// </summary>
    public static (string? Issuer, bool Valid) NormalizeIssuer(string? text)
    {
        if (text is null)
            return (null, true);
        var collapsed = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (collapsed.Length is 0 or > JanusSchemaLimits.HolderIssuerMaxLength || collapsed.Any(char.IsControl))
            return (null, false);
        return (collapsed, true);
    }

    /// <summary>
    /// Valide un justificatif contrôlé la journée <paramref name="today"/> pour un profil de nature
    /// <paramref name="profileNature"/>, actif ce jour-là (<paramref name="endOfYear"/> : sa fin d'année en vigueur).
    /// Un civil n'a pas de justificatif. Une gratuité exige la fin du document (au plus tôt aujourd'hui) ; le scolaire et
    /// l'universitaire n'en ont pas : ils valent jusqu'à la première fin d'année strictement après le contrôle.
    /// </summary>
    public static (ValidHolderProof? Proof, HolderRefusal? Refusal) Validate(
        string profileNature, EndOfYear? endOfYear, string? documentReference, string? issuer, DateOnly? validUntil, DateOnly today)
    {
        if (profileNature == ProfileNatures.Civil)
            return Refuse("proof_not_required", "A civil profile needs no proof.");
        var reference = NormalizeReference(documentReference);
        if (reference is null)
            return Refuse("invalid_document_reference",
                $"documentReference must be 1 to {JanusSchemaLimits.HolderDocumentReferenceMaxLength} characters: A-Z, 0-9, '-' and '/', starting with a letter or digit.");
        var (normalizedIssuer, issuerValid) = NormalizeIssuer(issuer);
        if (!issuerValid)
            return Refuse("invalid_issuer", $"issuer, when given, must be 1 to {JanusSchemaLimits.HolderIssuerMaxLength} characters without control characters.");

        DateOnly lastValidDay;
        if (profileNature == ProfileNatures.Free)
        {
            if (validUntil is not { } until)
                return Refuse("invalid_valid_until", "A free profile proof needs validUntil, the last day of the document.");
            if (until < today)
                return Refuse("proof_expired", "The document has already expired.");
            lastValidDay = until;
        }
        else if (ProfileNatures.HasEndOfYear(profileNature))
        {
            if (validUntil is not null)
                return Refuse("invalid_valid_until", "A school or university proof has no validUntil: it lasts until the profile end of year.");
            if (endOfYear is not { } end)
                throw new ArgumentException("A school or university profile needs an end of year.", nameof(endOfYear));
            lastValidDay = ProfileEndRule.EndOfYearAfter(today, end);
        }
        else
            throw new ArgumentOutOfRangeException(nameof(profileNature), profileNature, "Unknown profile nature.");

        return (new ValidHolderProof(reference, normalizedIssuer, today, lastValidDay), null);
    }

    /// <summary>
    /// Le justificatif justifie-t-il l'attribution du profil <paramref name="profileId"/> la journée
    /// <paramref name="attributionDay"/> (utilisé à la vente au lot 7.2) ? Jamais pour un porteur effacé ; jamais à partir
    /// de la journée de son retrait ; seulement de sa journée de contrôle à sa dernière journée justifiée, incluses.
    /// </summary>
    public static bool Justifies(HolderProof proof, int profileId, HolderProofWithdrawal? withdrawal, bool holderErased, DateOnly attributionDay)
    {
        ArgumentNullException.ThrowIfNull(proof);
        if (holderErased || proof.ProfileId != profileId)
            return false;
        if (withdrawal is not null && attributionDay >= withdrawal.WithdrawnOn)
            return false;
        return attributionDay >= proof.VerifiedOn && attributionDay <= proof.LastValidDay;
    }

    /// <summary>État du justificatif la journée <paramref name="today"/>.</summary>
    public static string StatusOn(HolderProof proof, HolderProofWithdrawal? withdrawal, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(proof);
        if (withdrawal is not null)
            return HolderProofStatuses.Withdrawn;
        return today > proof.LastValidDay ? HolderProofStatuses.Expired : HolderProofStatuses.Valid;
    }

    private static bool IsAsciiAlphanumeric(char c) => c is >= 'A' and <= 'Z' or >= '0' and <= '9';

    private static (ValidHolderProof?, HolderRefusal?) Refuse(string code, string message) => (null, new HolderRefusal(code, message));
}
