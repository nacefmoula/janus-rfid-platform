using System.Security.Claims;
using Janus.Domain.Cards;
using Janus.Domain.EdgeSync;
using Janus.Domain.Validations;

namespace Janus.Api.Security;

/// <summary>
/// Filtres par société des routes dont l'adresse ne porte pas la société (carte par UID, listes de la plateforme) : un équipement
/// ou un compte rattaché à une société ne voit que ses propres données. Fermé par défaut (<see cref="JanusClaims.OrganizationFilter"/>).
/// </summary>
public static class OrganizationVisibility
{
    /// <summary>Cartes visibles.</summary>
    public static IQueryable<TransitCard> VisibleTo(this IQueryable<TransitCard> cards, ClaimsPrincipal user) =>
        JanusClaims.OrganizationFilter(user) is { } id ? cards.Where(c => c.OrganizationId == id) : cards;

    /// <summary>Anomalies de bornes visibles.</summary>
    public static IQueryable<EdgeAnomaly> VisibleTo(this IQueryable<EdgeAnomaly> anomalies, ClaimsPrincipal user) =>
        JanusClaims.OrganizationFilter(user) is { } id ? anomalies.Where(a => a.OrganizationId == id) : anomalies;

    /// <summary>Validations visibles.</summary>
    public static IQueryable<ValidationEvent> VisibleTo(this IQueryable<ValidationEvent> validations, ClaimsPrincipal user) =>
        JanusClaims.OrganizationFilter(user) is { } id ? validations.Where(v => v.OrganizationId == id) : validations;
}
