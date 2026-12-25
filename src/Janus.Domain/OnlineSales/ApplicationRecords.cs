namespace Janus.Domain.OnlineSales;

/// <summary>Dossier d'abonnement en ligne (ADR-018).</summary>
public sealed class SubscriptionApplication
{
    /// <summary>Numéro du dossier.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Client.</summary>
    public long HolderId { get; set; }
    /// <summary>Clé d'idempotence générée par le site.</summary>
    public Guid RequestId { get; set; }
    /// <summary>Produit demandé.</summary>
    public int ProductId { get; set; }
    /// <summary>Tarif demandé.</summary>
    public int ProfileId { get; set; }
    /// <summary>Premier jour souhaité.</summary>
    public DateOnly RequestedFirstDay { get; set; }
    /// <summary>Accord du parent ou du tuteur, pour un mineur : son nom.</summary>
    public string? GuardianName { get; set; }
    /// <summary>État (<see cref="ApplicationStatuses"/>).</summary>
    public required string Status { get; set; }
    /// <summary>Prix fixé à l'accord, en millimes.</summary>
    public int? PriceMillimes { get; set; }
    /// <summary>Grille du prix.</summary>
    public int? GridVersion { get; set; }
    /// <summary>Envoi à la société.</summary>
    public DateTimeOffset? SubmittedAt { get; set; }
    /// <summary>Dernière décision.</summary>
    public DateTimeOffset? DecidedAt { get; set; }
    /// <summary>Agent, ou <see cref="ApplicationRules.AutomaticActor"/>.</summary>
    public string? DecidedBy { get; set; }
    /// <summary>Motif d'une correction ou d'un refus (<see cref="ApplicationReasons"/>).</summary>
    public string? DecisionReason { get; set; }
    /// <summary>Justificatif enregistré à l'accord.</summary>
    public long? ProofId { get; set; }
    /// <summary>Création.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Image d'un dossier, chiffrée. Son contenu est effacé dès qu'il ne sert plus ; la ligne reste, sans image.</summary>
public sealed class ApplicationFile
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Dossier.</summary>
    public long ApplicationId { get; set; }
    /// <summary>Photo ou justificatif (<see cref="ApplicationFileKinds"/>).</summary>
    public required string Kind { get; set; }
    /// <summary>Type de document, pour un justificatif (<see cref="ProofDocumentTypes"/>).</summary>
    public string? DocumentType { get; set; }
    /// <summary>JPEG réécrit par le serveur, chiffré ; null une fois effacé.</summary>
    public byte[]? Content { get; set; }
    /// <summary>Avis de l'analyse (<see cref="PhotoVerdicts"/>), pour une photo.</summary>
    public string? Verdict { get; set; }
    /// <summary>Défauts trouvés, séparés par des virgules (<see cref="PhotoIssues"/>).</summary>
    public string? Issues { get; set; }
    /// <summary>Dépôt.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Effacement de l'image.</summary>
    public DateTimeOffset? ErasedAt { get; set; }
}

/// <summary>Journal d'un dossier, en ajout seul et sans donnée personnelle.</summary>
public sealed class ApplicationEvent
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Dossier.</summary>
    public long ApplicationId { get; set; }
    /// <summary>Événement (<see cref="ApplicationEventTypes"/>).</summary>
    public required string Type { get; set; }
    /// <summary>Motif ou précision, en code.</summary>
    public string? Detail { get; set; }
    /// <summary>Acteur.</summary>
    public required string Actor { get; set; }
    /// <summary>Heure.</summary>
    public DateTimeOffset At { get; set; }
}

/// <summary>Paiement en ligne d'un dossier.</summary>
public sealed class OnlinePayment
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Dossier.</summary>
    public long ApplicationId { get; set; }
    /// <summary>Notre référence, envoyée au prestataire.</summary>
    public Guid Reference { get; set; }
    /// <summary>Prestataire (<see cref="PaymentProviders"/>).</summary>
    public required string Provider { get; set; }
    /// <summary>Référence du prestataire.</summary>
    public required string ProviderPaymentId { get; set; }
    /// <summary>Page de paiement.</summary>
    public required string PaymentUrl { get; set; }
    /// <summary>Montant demandé, en millimes.</summary>
    public int AmountMillimes { get; set; }
    /// <summary>État (<see cref="PaymentStatuses"/>).</summary>
    public required string Status { get; set; }
    /// <summary>Moyen annoncé par le prestataire.</summary>
    public string? Method { get; set; }
    /// <summary>Création.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Fin de la page de paiement.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Réponse définitive du prestataire.</summary>
    public DateTimeOffset? SettledAt { get; set; }
    /// <summary>Remboursement.</summary>
    public DateTimeOffset? RefundedAt { get; set; }
    /// <summary>Agent qui a remboursé.</summary>
    public string? RefundedBy { get; set; }
}
