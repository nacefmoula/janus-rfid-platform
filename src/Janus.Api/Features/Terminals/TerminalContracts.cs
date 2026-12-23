namespace Janus.Api.Features.Terminals;

/// <summary>Enrôlement d'une borne ou d'un guichet dans une organisation.</summary>
/// <param name="Code">Code unique sur toute la plateforme (majuscules, chiffres, tirets ; 3 à 80 caractères).</param>
/// <param name="Label">Libellé lisible (1 à 120 caractères).</param>
/// <param name="Type">TERMINAL (par défaut) ou COUNTER (lot 7.2a).</param>
/// <param name="JournalPublicKey">Guichet seulement : clé publique ECDSA P-256 de son journal des ventes (SubjectPublicKeyInfo DER en base64).</param>
public sealed record TerminalEnrollRequest(string? Code, string? Label, string? Type = null, string? JournalPublicKey = null);

/// <summary>Révocation définitive d'une borne.</summary>
/// <param name="Reason">Motif d'audit obligatoire (1 à 256 caractères).</param>
public sealed record TerminalRevokeRequest(string? Reason);

/// <summary>Vue d'une borne (jamais de jeton ni d'empreinte). <c>CertificateExpiresAt</c> est nul tant qu'elle n'a pas de certificat.</summary>
public sealed record TerminalDto(
    string Code,
    string OrganizationCode,
    string Type,
    string Label,
    string Status,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? CertificateExpiresAt,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    DateTimeOffset? RevokedAt,
    string? RevokedBy,
    string? RevocationReason);

/// <summary>Résultat d'un enrôlement : le jeton n'est renvoyé qu'une seule fois, ici.</summary>
public sealed record TerminalEnrollmentResult(
    string Code,
    string OrganizationCode,
    string Type,
    string Label,
    string Status,
    DateTimeOffset ExpiresAt,
    DateTimeOffset CreatedAt,
    string Token);
