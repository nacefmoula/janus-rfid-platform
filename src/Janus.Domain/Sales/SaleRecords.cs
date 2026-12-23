namespace Janus.Domain.Sales;

/// <summary>
/// Vente enregistrée (lot 7.2a, table en ajout seul) : une ligne bien signée et chaînée du journal d'un guichet, avec sa
/// ligne canonique (preuve vérifiable sans la plateforme). Elle compte dans la recette, anomalie ou pas. Aucune donnée
/// personnelle : le porteur et le justificatif ne sont cités que par leur identifiant (G9).
/// </summary>
public sealed class Sale
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation du guichet.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Guichet (ligne <c>Terminals</c> de type COUNTER).</summary>
    public int CounterId { get; set; }
    /// <summary>Code du guichet.</summary>
    public required string CounterCode { get; set; }
    /// <summary>Lot de réception.</summary>
    public Guid BatchId { get; set; }
    /// <summary>Numéro de vente du guichet.</summary>
    public long SaleNumber { get; set; }
    /// <summary>Type (<see cref="SaleTypes"/>).</summary>
    public required string Type { get; set; }
    /// <summary>Heure de la vente selon le guichet.</summary>
    public DateTimeOffset SoldAt { get; set; }
    /// <summary>Journée de service de la vente, calculée par la plateforme.</summary>
    public DateOnly ServiceDay { get; set; }
    /// <summary>UID de la carte.</summary>
    public required string CardUid { get; set; }
    /// <summary>Carte de l'organisation, ou null si elle est inconnue.</summary>
    public int? CardId { get; set; }
    /// <summary>Porteur cité par la vente.</summary>
    public long? HolderId { get; set; }
    /// <summary>Justificatif cité par la vente.</summary>
    public long? ProofId { get; set; }
    /// <summary>Profil inscrit sur la carte.</summary>
    public string? ProfileCode { get; set; }
    /// <summary>Dernière journée du profil inscrite sur la carte.</summary>
    public DateOnly? ProfileLastServiceDay { get; set; }
    /// <summary>Émission : dernière journée de validité de la carte.</summary>
    public DateOnly? CardLastServiceDay { get; set; }
    /// <summary>Contrat : produit.</summary>
    public string? ProductCode { get; set; }
    /// <summary>Contrat : emplacement.</summary>
    public short? ContractIndex { get; set; }
    /// <summary>Contrat : première journée.</summary>
    public DateOnly? FirstServiceDay { get; set; }
    /// <summary>Contrat : dernière journée.</summary>
    public DateOnly? LastServiceDay { get; set; }
    /// <summary>Reconstitution : guichet de la vente d'origine.</summary>
    public string? OriginalSaleCounterCode { get; set; }
    /// <summary>Reconstitution : numéro de la vente d'origine.</summary>
    public long? OriginalSaleNumber { get; set; }
    /// <summary>Reconstitution : vente d'origine reçue, ou null.</summary>
    public long? OriginalSaleId { get; set; }
    /// <summary>Carte remplacée.</summary>
    public string? ReplacedCardUid { get; set; }
    /// <summary>Montant encaissé, en millimes.</summary>
    public int AmountMillimes { get; set; }
    /// <summary>Version de grille utilisée par le guichet.</summary>
    public int? GridVersion { get; set; }
    /// <summary>Écriture carte : compteur après l'écriture.</summary>
    public long? CardCounter { get; set; }
    /// <summary>Écriture carte : sceau.</summary>
    public string? CardSeal { get; set; }
    /// <summary>Écriture carte : version de clé.</summary>
    public short? KeyVersion { get; set; }
    /// <summary>Contrôle du sceau de l'écriture carte (<see cref="SaleCardSealStatuses"/>).</summary>
    public required string CardSealStatus { get; set; }
    /// <summary>Empreinte précédente portée par la ligne.</summary>
    public required string PreviousHash { get; set; }
    /// <summary>Empreinte de la ligne canonique.</summary>
    public required string LineHash { get; set; }
    /// <summary>Ligne canonique signée.</summary>
    public required string Line { get; set; }
    /// <summary>Signature du guichet.</summary>
    public required string Signature { get; set; }
    /// <summary>Réception.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
    /// <summary>Résultat (RECORDED ou ANOMALY).</summary>
    public required string Result { get; set; }
}

/// <summary>Lot de ventes reçu : rejouer le même <c>batchId</c> renvoie les résultats enregistrés. Table en ajout seul.</summary>
public sealed class SaleBatch
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation du guichet.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Guichet.</summary>
    public int CounterId { get; set; }
    /// <summary>Identifiant du lot, généré par le guichet.</summary>
    public Guid BatchId { get; set; }
    /// <summary>Empreinte du contenu.</summary>
    public required string ContentHash { get; set; }
    /// <summary>Nombre de ventes.</summary>
    public int SaleCount { get; set; }
    /// <summary>Résultats rendus, en JSON.</summary>
    public required string ResultsJson { get; set; }
    /// <summary>Version du logiciel annoncée par l'équipement ; elle n'entre dans aucune décision.</summary>
    public string? SoftwareVersion { get; set; }
    /// <summary>Réception.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>Anomalie d'une vente, enregistrée ou refusée (décision G4). Table en ajout seul, sans donnée personnelle.</summary>
public sealed class SaleAnomaly
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation du guichet.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Guichet.</summary>
    public int CounterId { get; set; }
    /// <summary>Type (<see cref="SaleAnomalyTypes"/>).</summary>
    public required string Type { get; set; }
    /// <summary>Vente enregistrée concernée ; null pour une vente refusée ou en conflit.</summary>
    public long? SaleId { get; set; }
    /// <summary>Numéro de vente déclaré, s'il est lisible.</summary>
    public long? SaleNumber { get; set; }
    /// <summary>Carte citée, si elle est lisible.</summary>
    public string? CardUid { get; set; }
    /// <summary>Détail lisible.</summary>
    public string? Detail { get; set; }
    /// <summary>Détection.</summary>
    public DateTimeOffset DetectedAt { get; set; }
}

/// <summary>Lien carte-porteur (décision G8) : un seul porteur par carte, posé une fois par une vente, jamais changé.</summary>
public sealed class CardHolder
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation (celle de la carte et du porteur).</summary>
    public int OrganizationId { get; set; }
    /// <summary>Carte.</summary>
    public int CardId { get; set; }
    /// <summary>Porteur.</summary>
    public long HolderId { get; set; }
    /// <summary>Vente qui a posé le lien.</summary>
    public long SaleId { get; set; }
    /// <summary>Pose du lien.</summary>
    public DateTimeOffset LinkedAt { get; set; }
}
