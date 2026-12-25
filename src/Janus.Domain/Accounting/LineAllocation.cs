namespace Janus.Domain.Accounting;

/// <summary>
/// Partage de la recette du mois entre les lignes (ADR-021). Chaque recette suit ses propres trajets : celle des cartes, les passages aux
/// bornes ; celle des titres numériques, les montées scannées. Une borne compte presque tout, un scan est volontaire : dans un seul partage,
/// les lignes à cartes prendraient l'argent des autres.
/// </summary>
public static class LineAllocation
{
    /// <summary>Part de chaque ligne. Une recette sans aucun trajet suit ceux de l'autre ; sans aucun trajet du tout, rien n'est partagé.</summary>
    /// <param name="cards">Recette des cartes.</param>
    /// <param name="passes">Recette des titres numériques.</param>
    /// <param name="passages">Passages aux bornes, ligne par ligne.</param>
    /// <param name="boardings">Montées scannées, dans le même ordre.</param>
    public static IReadOnlyList<long> Split(long cards, long passes, IReadOnlyList<long> passages, IReadOnlyList<long> boardings)
    {
        ArgumentNullException.ThrowIfNull(passages);
        ArgumentNullException.ThrowIfNull(boardings);
        if (passages.Count != boardings.Count)
            throw new ArgumentException("Both lists must describe the same lines.", nameof(boardings));
        var ofCards = LargestRemainder.Split(cards, passages.Any(p => p > 0) ? passages : boardings);
        var ofPasses = LargestRemainder.Split(passes, boardings.Any(b => b > 0) ? boardings : passages);
        return [.. ofCards.Zip(ofPasses, (a, b) => a + b)];
    }
}
