namespace Janus.Domain.EdgeSync;

/// <summary>Versions du contrat de lot d'une ligne <see cref="EdgePassage"/>.</summary>
public static class EdgePassageFormats
{
    /// <summary>Contrat v1 (lots 6A.1 et 6A.2) : porte-monnaie, zone. Historique en lecture seule.</summary>
    public const short V1 = 1;
    /// <summary>Contrat v2 (lot 7.0b, ADR-010) : abonnements, section, journée de service, aucun montant.</summary>
    public const short V2 = 2;
}

/// <summary>
/// Passage remonté par une borne (lot 6A.1, ADR-009 §4.1 ; contrat v2 au lot 7.0b) : données propres à la carte,
/// à côté de la ligne <c>Validations</c> qui porte l'idempotence (TerminalId, EventId). Append-only. Les colonnes
/// du contrat v1 (tarif, soldes, actions, zone) ne sont remplies que par l'historique v1 ; celles du contrat v2
/// (section, journées de service, vente de l'abonnement) que par les passages v2 (contrainte par version).
/// </summary>
public sealed class EdgePassage
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Version du contrat de lot (<see cref="EdgePassageFormats"/>).</summary>
    public short FormatVersion { get; set; }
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
    /// <summary>Titre (v1) ou emplacement de l'abonnement (v2) utilisé.</summary>
    public int? ContractIndex { get; set; }
    /// <summary>v2 : guichet de la vente de l'abonnement utilisé.</summary>
    public string? ContractSaleEquipmentId { get; set; }
    /// <summary>v2 : numéro de vente de l'abonnement utilisé.</summary>
    public long? ContractSaleNumber { get; set; }
    /// <summary>v1 : tarif calculé.</summary>
    public int? FareMillimes { get; set; }
    /// <summary>v1 : version de la grille.</summary>
    public string? FareGridVersion { get; set; }
    /// <summary>v1 : montant débité de la carte (toujours 0 en v2).</summary>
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
    /// <summary>v1 : solde de la carte avant.</summary>
    public int? WalletBeforeMillimes { get; set; }
    /// <summary>v1 : solde de la carte après.</summary>
    public int? WalletAfterMillimes { get; set; }
    /// <summary>v1 : actions appliquées par ce passage (toujours vide en v2).</summary>
    public long[] AppliedActionNumbers { get; set; } = [];
    /// <summary>v1 : fichier 05 après le passage.</summary>
    public long? AppliedActionNumber { get; set; }
    /// <summary>
    /// Marqueurs de la borne : bits du contrat de la ligne (v1 : marqueurs du porte-monnaie ; v2 :
    /// <see cref="Subscriptions.SubscriptionPassageMarkers"/>).
    /// </summary>
    public int Markers { get; set; }
    /// <summary>Version des listes au moment du passage.</summary>
    public long ListVersion { get; set; }
    /// <summary>Ligne de montée.</summary>
    public required string LineId { get; set; }
    /// <summary>v1 : zone de montée.</summary>
    public string? ZoneId { get; set; }
    /// <summary>v1 : origine de la zone (code du contrat).</summary>
    public string? ZoneSource { get; set; }
    /// <summary>v2 : section de montée.</summary>
    public string? SectionId { get; set; }
    /// <summary>v2 : origine de la section (code du contrat).</summary>
    public string? SectionSource { get; set; }
    /// <summary>v2 : journée de service calculée par la plateforme depuis l'heure déclarée (valeur retenue).</summary>
    public DateOnly? ServiceDay { get; set; }
    /// <summary>v2 : journée de service déclarée par la borne (différente : <see cref="EdgeAnomalyTypes.ServiceDayMismatch"/>).</summary>
    public DateOnly? ReportedServiceDay { get; set; }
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
    /// <summary>Version du logiciel annoncée par l'équipement ; elle n'entre dans aucune décision.</summary>
    public string? SoftwareVersion { get; set; }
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
