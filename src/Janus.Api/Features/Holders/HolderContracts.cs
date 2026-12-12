namespace Janus.Api.Features.Holders;

/// <summary>Création d'un porteur (idempotente par <paramref name="RequestId"/>).</summary>
/// <param name="RequestId">Identifiant de requête du client (UUID), unique dans l'organisation.</param>
/// <param name="LastName">Nom.</param>
/// <param name="FirstName">Prénom.</param>
/// <param name="BirthDate">Date de naissance (yyyy-MM-dd).</param>
public sealed record HolderCreateRequest(Guid? RequestId, string? LastName, string? FirstName, DateOnly? BirthDate);

/// <summary>Rectification de l'identité d'un porteur.</summary>
/// <param name="ExpectedRevision">Révision lue par le client (409 stale_holder sinon).</param>
/// <param name="LastName">Nom.</param>
/// <param name="FirstName">Prénom.</param>
/// <param name="BirthDate">Date de naissance.</param>
/// <param name="ReasonCode">Code motif fermé (HOLDER_REQUEST, DATA_ENTRY_ERROR…).</param>
public sealed record HolderIdentityRequest(int? ExpectedRevision, string? LastName, string? FirstName, DateOnly? BirthDate, string? ReasonCode);

/// <summary>Ajout d'un justificatif (idempotent par <paramref name="RequestId"/>) : une référence, jamais une copie.</summary>
/// <param name="RequestId">Identifiant de requête du client (UUID), unique dans l'organisation.</param>
/// <param name="ProfileCode">Profil justifié (scolaire, universitaire ou gratuité), actif aujourd'hui.</param>
/// <param name="DocumentReference">Référence du document (1 à 32 caractères : A-Z, 0-9, '-' et '/').</param>
/// <param name="Issuer">Émetteur du document, facultatif.</param>
/// <param name="ValidUntil">Fin du document : obligatoire pour une gratuité, interdite sinon.</param>
public sealed record HolderProofRequest(Guid? RequestId, string? ProfileCode, string? DocumentReference, string? Issuer, DateOnly? ValidUntil);

/// <summary>Retrait d'un justificatif ou effacement d'un porteur : un code motif fermé.</summary>
/// <param name="ReasonCode">Code motif.</param>
public sealed record HolderReasonRequest(string? ReasonCode);

/// <summary>Recherche de porteurs (dans le corps, jamais dans l'URL).</summary>
/// <param name="LastName">Préfixe du nom, au moins 2 caractères, sans distinction de casse.</param>
/// <param name="BirthDate">Date de naissance exacte (yyyy-MM-dd), facultative.</param>
public sealed record HolderSearchRequest(string? LastName, string? BirthDate);

/// <summary>Justificatif d'un porteur, avec son état du jour.</summary>
public sealed record HolderProofDto(
    long Id,
    string ProfileCode,
    string ProfileNature,
    string? DocumentReference,
    string? Issuer,
    DateOnly VerifiedOn,
    DateOnly LastValidDay,
    string Status,
    DateOnly? WithdrawnOn,
    string? WithdrawalReasonCode,
    string CreatedBy,
    DateTimeOffset CreatedAt);

/// <summary>
/// Porteur avec ses justificatifs : tout ce que la plateforme détient sur lui (droit d'accès). Un porteur effacé n'a plus
/// d'identité ; ses justificatifs gardent leur profil, sans référence ni émetteur. <c>RetentionEndsOn</c> (lot 7.2c) : la
/// dernière journée de conservation à ce jour (fin du but plus la durée de conservation) ; elle recule à chaque nouvelle
/// vente ou nouveau justificatif, et vaut null pour un porteur effacé.
/// </summary>
public sealed record HolderDto(
    long Id,
    string OrganizationCode,
    bool Erased,
    string? LastName,
    string? FirstName,
    DateOnly? BirthDate,
    int Revision,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ErasedAt,
    DateOnly? RetentionEndsOn,
    IReadOnlyList<HolderProofDto> Proofs);

/// <summary>Porteur trouvé par la recherche.</summary>
public sealed record HolderSummaryDto(long Id, string LastName, string FirstName, DateOnly BirthDate, int Revision);

/// <summary>Ligne du journal d'audit d'un porteur : aucune valeur personnelle.</summary>
public sealed record HolderAuditDto(long Id, string Action, string? ReasonCode, IReadOnlyList<string> ChangedFields, long? ProofId, string CreatedBy, DateTimeOffset CreatedAt);
