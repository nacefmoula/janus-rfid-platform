namespace Janus.Domain;

/// <summary>
/// Bornes métier partagées entre le modèle de persistance et la validation d'entrée de l'API.
/// Modifier une valeur ici impose une nouvelle migration.
/// </summary>
public static class JanusSchemaLimits
{
    /// <summary>Longueur maximale d'un UID de carte normalisé.</summary>
    public const int CardUidMaxLength = 64;
    /// <summary>Longueur maximale du libellé d'une carte.</summary>
    public const int CardLabelMaxLength = 120;
    /// <summary>Longueur maximale d'un motif d'audit ou d'écriture comptable.</summary>
    public const int AuditReasonMaxLength = 256;
    /// <summary>Longueur maximale d'un type d'écriture comptable.</summary>
    public const int LedgerEntryTypeMaxLength = 32;
    /// <summary>Longueur maximale d'une clé d'idempotence d'écriture comptable.</summary>
    public const int LedgerIdempotencyKeyMaxLength = 160;
    /// <summary>Longueur maximale de l'identité de l'acteur d'une écriture comptable.</summary>
    public const int LedgerActorMaxLength = 80;
    /// <summary>Longueur maximale du code d'une organisation.</summary>
    public const int OrganizationCodeMaxLength = 32;
    /// <summary>Longueur maximale de la version de logiciel annoncée par un équipement.</summary>
    public const int SoftwareVersionMaxLength = 40;
    /// <summary>Longueur maximale du nom d'une organisation.</summary>
    public const int OrganizationNameMaxLength = 120;
    /// <summary>Longueur maximale du code d'une borne (identique à Validations.TerminalId).</summary>
    public const int TerminalCodeMaxLength = 80;
    /// <summary>Longueur maximale du libellé d'une borne.</summary>
    public const int TerminalLabelMaxLength = 120;
    /// <summary>Longueur d'une empreinte SHA-256 en hexadécimal.</summary>
    public const int Sha256HexLength = 64;
    /// <summary>Longueur maximale du numéro de série d'un certificat, en hexadécimal (20 octets au plus, RFC 5280).</summary>
    public const int CertificateSerialMaxLength = 40;
    /// <summary>Longueur maximale d'une action d'audit.</summary>
    public const int AuditActionMaxLength = 32;
    /// <summary>Longueur maximale d'un code remonté par une borne (raison, ligne, zone, version de grille, type d'anomalie).</summary>
    public const int EdgeCodeMaxLength = 80;
    /// <summary>Longueur maximale du détail d'une anomalie de borne.</summary>
    public const int EdgeAnomalyDetailMaxLength = 256;
    /// <summary>Longueur maximale du code d'une ligne ou d'une section du réseau (lot 7.1a).</summary>
    public const int NetworkCodeMaxLength = 16;
    /// <summary>Longueur maximale du nom d'une ligne, d'une section ou d'un jour férié (lot 7.1a).</summary>
    public const int NetworkNameMaxLength = 120;
    /// <summary>Longueur du statut d'une version de ligne.</summary>
    public const int NetworkStatusMaxLength = 16;
    /// <summary>Longueur maximale du mode de transport d'une ligne.</summary>
    public const int NetworkModeMaxLength = 16;
    /// <summary>Longueur de la couleur d'une ligne (#RRGGBB).</summary>
    public const int NetworkColorLength = 7;
    /// <summary>Longueur maximale du nom ou du prénom d'un porteur (lot 7.1c).</summary>
    public const int HolderNameMaxLength = 64;
    /// <summary>Longueur maximale de la référence d'un justificatif (lot 7.1c).</summary>
    public const int HolderDocumentReferenceMaxLength = 32;
    /// <summary>Longueur maximale de l'émetteur d'un justificatif (lot 7.1c).</summary>
    public const int HolderIssuerMaxLength = 80;
    /// <summary>Longueur maximale de la liste des champs modifiés d'un audit de porteur (lot 7.1c).</summary>
    public const int HolderChangedFieldsMaxLength = 64;
    /// <summary>Longueur maximale d'un code de vente (type, résultat, anomalie, statut de sceau), lot 7.2a.</summary>
    public const int SaleCodeMaxLength = 32;
    /// <summary>Longueur maximale d'un type d'équipement (lot 7.2a).</summary>
    public const int EquipmentTypeMaxLength = 16;
}
