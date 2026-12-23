using Janus.Domain.EdgeSync;

namespace Janus.Api.Features.Passages;

/// <summary>Passage accepté : la borne a allumé le feu vert et la carte a bien été écrite. Une seule définition pour toutes les lectures.</summary>
public static class AcceptedPassages
{
    /// <summary>Passages acceptés du contrat en vigueur.</summary>
    public static IQueryable<EdgePassage> Accepted(this IQueryable<EdgePassage> passages) =>
        passages.Where(p => p.FormatVersion == 2 && p.Kind == "VALIDATION" && p.Status != "ABORTED" && p.EdgeDecision == "ACCEPTED");
}
