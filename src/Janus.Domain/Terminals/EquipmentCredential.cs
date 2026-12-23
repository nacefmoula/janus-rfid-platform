namespace Janus.Domain.Terminals;

/// <summary>
/// Identifiants remis à un équipement après son enrôlement (ADR-012) : un nouveau jeton, et le certificat client qui va avec.
/// Table en ajout seul : une ligne n'est jamais modifiée, la suivante met fin à la précédente.
/// </summary>
public sealed class EquipmentCredential
{
    /// <summary>Identifiant technique ; il donne l'ordre des identifiants d'un équipement.</summary>
    public long Id { get; set; }
    /// <summary>Organisation de l'équipement.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Équipement.</summary>
    public int TerminalId { get; set; }
    /// <summary>Origine (<see cref="EquipmentCredentialKinds"/>).</summary>
    public required string Kind { get; set; }
    /// <summary>Empreinte SHA-256 du jeton.</summary>
    public required string TokenHash { get; set; }
    /// <summary>Fin de validité du jeton.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Empreinte SHA-256 du certificat client ; nulle pour une clé redonnée par un responsable, avant son premier certificat.</summary>
    public string? CertificateThumbprint { get; set; }
    /// <summary>Numéro de série du certificat, en hexadécimal.</summary>
    public string? CertificateSerial { get; set; }
    /// <summary>Fin de validité du certificat.</summary>
    public DateTimeOffset? CertificateExpiresAt { get; set; }
    /// <summary>Horodatage serveur de l'émission.</summary>
    public DateTimeOffset IssuedAt { get; set; }
    /// <summary>Code de l'équipement pour un renouvellement, compte du responsable pour une remise à zéro.</summary>
    public required string IssuedBy { get; set; }
}

/// <summary>Origines des identifiants d'un équipement (liste fermée, contrainte CHECK en base).</summary>
public static class EquipmentCredentialKinds
{
    /// <summary>Demandés par l'équipement lui-même : jeton et certificat.</summary>
    public const string Renewed = "RENEWED";
    /// <summary>Remis à zéro par un responsable : jeton seul, tout ce qui précède est refusé aussitôt.</summary>
    public const string Reset = "RESET";
}
