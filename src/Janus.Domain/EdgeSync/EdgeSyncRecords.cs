namespace Janus.Domain.EdgeSync;

/// <summary>
/// Passage remonté par une borne (lot 6A.1, ADR-009 §4.1) : données propres à la carte, à côté de la
/// ligne <c>Validations</c> qui porte l'idempotence (TerminalId, EventId). Append-only.
/// </summary>
public sealed class EdgePassage
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation de la borne.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Ligne <c>Validations</c> correspondante (une seule).</summary>
    public long ValidationId { get; set; }
    /// <summary>Code de la borne authentifiée.</summary>
    public required string TerminalId { get; set; }
    /// <summary>Identifiant d'idempotence.</summary>
    public Guid EventId { get; set; }
    /// <summary>Lot de remontée.</summary>
    public Guid BatchId { get; set; }
    /// <summary>Séquence du calculateur.</summary>
    public long Sequence { get; set; }
    /// <summary>Nature (code du contrat).</summary>
    public required string Kind { get; set; }
    /// <summary>État de l'écriture carte (code du contrat).</summary>
    public required string Status { get; set; }
    /// <summary>Carte de l'organisation, ou null si inconnue.</summary>
    public int? CardId { get; set; }
    /// <summary>UID normalisé.</summary>
    public required string CardUid { get; set; }
    /// <summary>Empreinte de la décision de la borne (<see cref="EdgeDecisionFingerprint"/>).</summary>
    public required string DecisionHash { get; set; }
    /// <summary>Décision de la borne (code du contrat).</summary>
    public required string EdgeDecision { get; set; }
    /// <summary>Raison de la borne.</summary>
    public required string EdgeReason { get; set; }
    /// <summary>Usage (code du contrat).</summary>
    public required string Usage { get; set; }
    /// <summary>Titre utilisé.</summary>
    public int? ContractIndex { get; set; }
    /// <summary>Tarif calculé.</summary>
    public int? FareMillimes { get; set; }
    /// <summary>Version de la grille.</summary>
    public string? FareGridVersion { get; set; }
    /// <summary>Montant débité de la carte.</summary>
    public int DebitMillimes { get; set; }
    /// <summary>Compteur lu avant écriture.</summary>
    public long? CardCounterRead { get; set; }
    /// <summary>Dernier compteur connu de la borne.</summary>
    public long? LastKnownCardCounter { get; set; }
    /// <summary>Compteur de la carte après écriture (preuve).</summary>
    public long? CardTransactionCounter { get; set; }
    /// <summary>Sceau de la carte.</summary>
    public string? TransactionMac { get; set; }
    /// <summary>Version de la clé de sceau.</summary>
    public short? KeyVersion { get; set; }
    /// <summary>Solde de la carte avant.</summary>
    public int? WalletBeforeMillimes { get; set; }
    /// <summary>Solde de la carte après.</summary>
    public int? WalletAfterMillimes { get; set; }
    /// <summary>Actions appliquées par ce passage.</summary>
    public long[] AppliedActionNumbers { get; set; } = [];
    /// <summary>Fichier 05 après le passage.</summary>
    public long? AppliedActionNumber { get; set; }
    /// <summary>Marqueurs de la borne (valeur de <see cref="Offline.OfflinePassageMarkers"/>).</summary>
    public int Markers { get; set; }
    /// <summary>Version des listes au moment du passage.</summary>
    public long ListVersion { get; set; }
    /// <summary>Ligne de montée.</summary>
    public required string LineId { get; set; }
    /// <summary>Zone de montée.</summary>
    public required string ZoneId { get; set; }
    /// <summary>Origine de la zone (code du contrat).</summary>
    public required string ZoneSource { get; set; }
    /// <summary>Raison de l'abandon de l'écriture carte.</summary>
    public string? AbortReason { get; set; }
    /// <summary>Résultat du contrôle du sceau (ABSENT, VALID, INVALID).</summary>
    public required string MacStatus { get; set; }
    /// <summary>Heure déclarée par le véhicule.</summary>
    public DateTimeOffset OccurredAt { get; set; }
    /// <summary>Heure corrigée en cas de décalage d'horloge.</summary>
    public DateTimeOffset? CorrectedOccurredAt { get; set; }
    /// <summary>Décalage d'horloge déclaré par le lot.</summary>
    public long? ClockOffsetMs { get; set; }
    /// <summary>Réception par la plateforme.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
    /// <summary>Résultat rendu à la borne (RECORDED ou ANOMALY).</summary>
    public required string Result { get; set; }
}

/// <summary>Anomalie détectée sur un passage remonté (ADR-009 §5). Append-only.</summary>
public sealed class EdgeAnomaly
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation de la borne.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Type (<see cref="EdgeAnomalyTypes"/>).</summary>
    public required string Type { get; set; }
    /// <summary>Borne à l'origine du passage.</summary>
    public required string TerminalId { get; set; }
    /// <summary>Passage concerné.</summary>
    public long? EdgePassageId { get; set; }
    /// <summary>Événement concerné.</summary>
    public Guid? EventId { get; set; }
    /// <summary>Carte concernée.</summary>
    public string? CardUid { get; set; }
    /// <summary>Détail lisible (sans secret).</summary>
    public string? Detail { get; set; }
    /// <summary>Détection.</summary>
    public DateTimeOffset DetectedAt { get; set; }
}

/// <summary>
/// Lot remonté par une borne : rejouer le même <c>batchId</c> renvoie les résultats enregistrés ;
/// le réutiliser avec un autre contenu est un conflit. Append-only.
/// </summary>
public sealed class EdgeBatch
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation de la borne.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Code de la borne authentifiée.</summary>
    public required string TerminalId { get; set; }
    /// <summary>Identifiant du lot, généré par la borne.</summary>
    public Guid BatchId { get; set; }
    /// <summary>Empreinte du contenu (empreintes de chaque événement, dans l'ordre).</summary>
    public required string ContentHash { get; set; }
    /// <summary>Nombre d'événements.</summary>
    public int EventCount { get; set; }
    /// <summary>Résultats rendus, en JSON.</summary>
    public required string ResultsJson { get; set; }
    /// <summary>Réception.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>Résultat du contrôle du sceau, tel que stocké.</summary>
public static class EdgeMacStatusCodes
{
    /// <summary>Code stocké pour un statut.</summary>
    public static string Format(EdgeMacStatus status) => status switch
    {
        EdgeMacStatus.Valid => "VALID",
        EdgeMacStatus.Invalid => "INVALID",
        _ => "ABSENT",
    };
}
