namespace Janus.Domain.Organizations;

/// <summary>Suspension ou reprise d'une organisation, décidée par l'administrateur de la plateforme. Append-only.</summary>
public sealed class OrganizationStatusChange
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation concernée.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Statut d'avant.</summary>
    public OrganizationStatus PreviousStatus { get; set; }
    /// <summary>Nouveau statut.</summary>
    public OrganizationStatus NewStatus { get; set; }
    /// <summary>Motif.</summary>
    public required string Reason { get; set; }
    /// <summary>Qui l'a décidé.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Quand.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
