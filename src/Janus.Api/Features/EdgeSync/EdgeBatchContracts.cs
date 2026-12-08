namespace Janus.Api.Features.EdgeSync;

/// <summary>Lot remonté par une borne : <c>POST /api/terminals/me/validation-batches</c> (ADR-009 §4.1).</summary>
/// <param name="BatchId">Identifiant du lot, généré par la borne : rejouer le même lot renvoie les mêmes résultats.</param>
/// <param name="EdgeSoftwareVersion">Version du logiciel de la borne (informatif).</param>
/// <param name="ListVersion">Version des listes appliquée au moment de l'envoi (informatif avant le lot 6B).</param>
/// <param name="ClockOffsetMs">Décalage de l'horloge de la borne mesuré à la dernière synchronisation (positif : en avance).</param>
/// <param name="Events">Événements, au plus 500.</param>
public sealed record EdgeBatchRequest(
    Guid BatchId,
    string? EdgeSoftwareVersion,
    long? ListVersion,
    long? ClockOffsetMs,
    IReadOnlyList<EdgeBatchEvent>? Events);

/// <summary>Événement d'un lot : un passage journalisé par la borne, terminé.</summary>
public sealed record EdgeBatchEvent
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

/// <summary>Réponse à un lot : un résultat par événement, dans l'ordre de la requête.</summary>
/// <param name="BatchId">Lot.</param>
/// <param name="Replayed">Vrai si ce lot avait déjà été reçu : résultats d'origine.</param>
/// <param name="ServerTime">Heure de la plateforme, pour recaler l'horloge de la borne.</param>
/// <param name="Results">Résultats.</param>
public sealed record EdgeBatchResponse(Guid BatchId, bool Replayed, DateTimeOffset ServerTime, IReadOnlyList<EdgeEventResult> Results);

/// <summary>Résultat d'un événement.</summary>
/// <param name="EventId">Événement.</param>
/// <param name="Sequence">Séquence déclarée.</param>
/// <param name="Result">RECORDED, DUPLICATE, CONFLICT, ANOMALY ou INVALID.</param>
/// <param name="Anomalies">Anomalies enregistrées (ANOMALY, et DUPLICATE d'un événement qui en avait).</param>
/// <param name="Reason">Raison d'un INVALID ou d'un CONFLICT.</param>
public sealed record EdgeEventResult(Guid EventId, long Sequence, string Result, IReadOnlyList<string> Anomalies, string? Reason = null);
