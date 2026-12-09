namespace Janus.Api.Features.EdgeSync;

/// <summary>
/// Événement du contrat de lot v1 (lots 6A.1 et 6A.2, porte-monnaie), figé. Il ne sert plus qu'à recalculer
/// l'empreinte de contenu d'un lot v1 déjà enregistré, pour que son rejeu rende les résultats d'origine
/// (ADR-010 §10.1, lot 7.0b) : un nouvel événement v1 est refusé (INVALID, <c>legacy_format</c>).
/// ATTENTION : noms, types et ordre des propriétés sont ceux du contrat v1 ; les modifier changerait
/// l'empreinte et ferait passer le rejeu d'un lot v1 pour un conflit.
/// </summary>
public sealed record LegacyEdgeBatchEventV1
{
    /// <summary>Identifiant d'idempotence (entre dans l'empreinte du payload).</summary>
    public Guid EventId { get; init; }
    /// <summary>UID de la carte (entre dans l'empreinte du payload).</summary>
    public string? CardUid { get; init; }
    /// <summary>Heure du passage selon le véhicule (entre dans l'empreinte du payload).</summary>
    public DateTimeOffset? OccurredAt { get; init; }
    /// <summary>Toujours TRANSPORT_VALIDATION (entre dans l'empreinte du payload).</summary>
    public string? EventType { get; init; }
    /// <summary>Toujours CARD.</summary>
    public string? DecisionSource { get; init; }
    /// <summary>Séquence monotone du calculateur.</summary>
    public long Sequence { get; init; }
    /// <summary>VALIDATION, ACTION_APPLIED ou CARD_WRITE_ABORTED.</summary>
    public string? Kind { get; init; }
    /// <summary>FINAL, CONFIRMED ou ABORTED (IN_PROGRESS : refusé, la borne le garde).</summary>
    public string? Status { get; init; }
    /// <summary>ACCEPTED ou REJECTED.</summary>
    public string? Decision { get; init; }
    /// <summary>Raison de la borne.</summary>
    public string? Reason { get; init; }
    /// <summary>NONE, CONTRACT, TRANSFER ou WALLET.</summary>
    public string? Usage { get; init; }
    /// <summary>Titre utilisé.</summary>
    public int? ContractIndex { get; init; }
    /// <summary>Tarif calculé.</summary>
    public int? FareMillimes { get; init; }
    /// <summary>Grille appliquée.</summary>
    public string? FareGridVersion { get; init; }
    /// <summary>Montant débité de la carte.</summary>
    public int DebitMillimes { get; init; }
    /// <summary>Compteur lu sur la carte avant écriture.</summary>
    public long? CardCounterRead { get; init; }
    /// <summary>Dernier compteur connu de la borne pour cette carte.</summary>
    public long? LastKnownCardCounter { get; init; }
    /// <summary>Compteur de la carte après écriture (preuve, fichier 06).</summary>
    public long? CardTransactionCounter { get; init; }
    /// <summary>Sceau de la carte (preuve, fichier 06), 16 caractères hexadécimaux.</summary>
    public string? CardTransactionMac { get; init; }
    /// <summary>Version de la clé de sceau.</summary>
    public byte? KeyVersion { get; init; }
    /// <summary>Solde de la carte avant.</summary>
    public int? WalletBeforeMillimes { get; init; }
    /// <summary>Solde de la carte après, crédits d'actions compris.</summary>
    public int? WalletAfterMillimes { get; init; }
    /// <summary>Actions appliquées par ce passage.</summary>
    public IReadOnlyList<long>? AppliedActionNumbers { get; init; }
    /// <summary>Fichier 05 après le passage.</summary>
    public long? AppliedActionNumber { get; init; }
    /// <summary>Marqueurs de la borne.</summary>
    public IReadOnlyList<string>? Markers { get; init; }
    /// <summary>Version des listes au moment du passage.</summary>
    public long ListVersion { get; init; }
    /// <summary>Ligne de montée.</summary>
    public string? LineId { get; init; }
    /// <summary>Zone de montée.</summary>
    public string? ZoneId { get; init; }
    /// <summary>GPS, DRIVER ou LINE_DEFAULT.</summary>
    public string? ZoneSource { get; init; }
    /// <summary>Raison de l'abandon de l'écriture carte.</summary>
    public string? AbortReason { get; init; }
}
