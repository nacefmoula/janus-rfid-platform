namespace Janus.Domain.Passes;

/// <summary>Titre numérique d'un voyageur : le droit, sans son support (ADR-017).</summary>
public sealed class DigitalPass
{
    /// <summary>Numéro du titre.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Client.</summary>
    public long HolderId { get; set; }
    /// <summary>Dossier d'origine : un titre par dossier.</summary>
    public long ApplicationId { get; set; }
    /// <summary>Produit.</summary>
    public required string ProductCode { get; set; }
    /// <summary>Tarif.</summary>
    public required string ProfileCode { get; set; }
    /// <summary>Famille du tarif.</summary>
    public required string ProfileNature { get; set; }
    /// <summary>Jours couverts.</summary>
    public required string Variant { get; set; }
    /// <summary>Périmètre (<see cref="PassPerimeter"/>).</summary>
    public required string Perimeter { get; set; }
    /// <summary>Première journée de service.</summary>
    public DateOnly FirstServiceDay { get; set; }
    /// <summary>Dernière journée de service.</summary>
    public DateOnly LastServiceDay { get; set; }
    /// <summary>Prix payé, en millimes.</summary>
    public int AmountMillimes { get; set; }
    /// <summary>Grille du prix.</summary>
    public int GridVersion { get; set; }
    /// <summary>Journée de service de la vente.</summary>
    public DateOnly SoldOn { get; set; }
    /// <summary>Délivrance.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Blocage par un agent ; null si le titre est utilisable.</summary>
    public DateTimeOffset? BlockedAt { get; set; }
    /// <summary>Agent.</summary>
    public string? BlockedBy { get; set; }
    /// <summary>Motif du blocage.</summary>
    public string? BlockReason { get; set; }
}

/// <summary>Support remis pour un titre : un téléphone, ou une feuille imprimée.</summary>
public sealed class PassCredential
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Titre.</summary>
    public long PassId { get; set; }
    /// <summary>Identifiant écrit dans le code.</summary>
    public required string Code { get; set; }
    /// <summary>Support (<see cref="PassKinds"/>).</summary>
    public required string Kind { get; set; }
    /// <summary>Clé publique du téléphone ; null pour le papier.</summary>
    public string? DeviceKey { get; set; }
    /// <summary>Remise.</summary>
    public DateTimeOffset IssuedAt { get; set; }
    /// <summary>Remis par.</summary>
    public required string IssuedBy { get; set; }
    /// <summary>Fin de validité.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Retrait : autre téléphone, nouvelle feuille, perte ou blocage du titre.</summary>
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>Bus qui porte un autocollant.</summary>
public sealed class Vehicle
{
    /// <summary>Identifiant technique.</summary>
    public int Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Numéro écrit sur l'autocollant, jamais réutilisé.</summary>
    public required string Code { get; set; }
    /// <summary>Ligne habituelle ; null si le bus change de ligne.</summary>
    public string? LineCode { get; set; }
    /// <summary>Ajout.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Agent.</summary>
    public required string CreatedBy { get; set; }
}

/// <summary>Montée notée par le téléphone d'un voyageur. Elle sert à compter, jamais à payer.</summary>
public sealed class Boarding
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Titre.</summary>
    public long PassId { get; set; }
    /// <summary>Clé d'idempotence générée par le téléphone.</summary>
    public Guid RequestId { get; set; }
    /// <summary>Bus.</summary>
    public int VehicleId { get; set; }
    /// <summary>Ligne du bus à la réception.</summary>
    public string? LineCode { get; set; }
    /// <summary>Heure de la montée, d'après le téléphone.</summary>
    public DateTimeOffset BoardedAt { get; set; }
    /// <summary>Journée de service.</summary>
    public DateOnly ServiceDay { get; set; }
    /// <summary>Réception.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>Contrôle d'un titre numérique, en ajout seul.</summary>
public sealed class PassCheck
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Contrôleur.</summary>
    public long AccountId { get; set; }
    /// <summary>Clé d'idempotence générée par l'appareil.</summary>
    public Guid RequestId { get; set; }
    /// <summary>Titre authentique ; null si le code était illisible ou fabriqué.</summary>
    public long? PassId { get; set; }
    /// <summary>Support présenté.</summary>
    public string? CredentialCode { get; set; }
    /// <summary>Ligne.</summary>
    public required string LineCode { get; set; }
    /// <summary>Section.</summary>
    public required string SectionCode { get; set; }
    /// <summary>Heure du contrôle.</summary>
    public DateTimeOffset CheckedAt { get; set; }
    /// <summary>Réception, si le contrôle a été fait sans réseau.</summary>
    public DateTimeOffset? ReceivedAt { get; set; }
    /// <summary>Journée de service.</summary>
    public DateOnly ServiceDay { get; set; }
    /// <summary>Réponse du serveur.</summary>
    public required string Reason { get; set; }
    /// <summary>Un autre contrôle du même titre, ailleurs et presque au même moment.</summary>
    public bool Shared { get; set; }
}
