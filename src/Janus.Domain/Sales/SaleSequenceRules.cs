namespace Janus.Domain.Sales;

/// <summary>État du chaînage d'une vente avec ses voisines déjà enregistrées.</summary>
public enum SaleChainStatus
{
    /// <summary>Chaîne vérifiée avec la vente précédente (et la suivante si elle est déjà reçue).</summary>
    Linked = 0,
    /// <summary>La vente précédente n'est pas reçue : numéros manquants, anomalie <see cref="SaleAnomalyTypes.SequenceGap"/>.</summary>
    Gap = 1,
    /// <summary>Empreinte précédente différente : journal réécrit, vente refusée (<see cref="SaleAnomalyTypes.ChainBroken"/>).</summary>
    Broken = 2,
}

/// <summary>Verdict du chaînage d'une vente.</summary>
/// <param name="Status">État.</param>
/// <param name="MissingFrom">Premier numéro manquant d'un trou.</param>
/// <param name="MissingTo">Dernier numéro manquant d'un trou.</param>
/// <param name="Reason">Raison d'une chaîne rompue (<c>genesis</c>, <c>previous_hash</c> ou <c>next_hash</c>).</param>
public sealed record SaleChainVerdict(SaleChainStatus Status, long? MissingFrom = null, long? MissingTo = null, string? Reason = null);

/// <summary>
/// Continuité et chaînage du journal d'un guichet (décision G3). Les numéros de vente sont continus à partir de 1 ; chaque
/// ligne porte l'empreinte de la précédente. Une vente dont la précédente n'est pas encore reçue est enregistrée avec un
/// trou (l'argent est encaissé) ; une vente qui ne se chaîne pas à ses voisines reçues est refusée.
/// </summary>
public static class SaleSequenceRules
{
    /// <summary>Évalue le chaînage d'une vente, sous le verrou du guichet.</summary>
    /// <param name="line">Vente reçue.</param>
    /// <param name="lineHash">Empreinte de sa ligne canonique.</param>
    /// <param name="previousLineHash">Empreinte de la vente <c>n - 1</c> déjà enregistrée, ou null.</param>
    /// <param name="highestNumberBelow">Plus grand numéro enregistré sous <c>n</c> (0 si aucun).</param>
    /// <param name="nextPreviousHash">Empreinte précédente portée par la vente <c>n + 1</c> déjà enregistrée, ou null.</param>
    public static SaleChainVerdict Evaluate(SaleJournalLine line, string lineHash, string? previousLineHash, long highestNumberBelow, string? nextPreviousHash)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(lineHash);
        if (highestNumberBelow < 0 || highestNumberBelow >= line.SaleNumber)
            throw new ArgumentOutOfRangeException(nameof(highestNumberBelow), "The highest stored number below a sale is between 0 and its number.");

        // Une vente arrivée en retard doit aussi être celle que la suivante a chaînée.
        if (nextPreviousHash is not null && !string.Equals(nextPreviousHash, lineHash, StringComparison.Ordinal))
            return new SaleChainVerdict(SaleChainStatus.Broken, Reason: "next_hash");
        if (line.SaleNumber == 1)
            return string.Equals(line.PreviousHash, SaleJournalFormat.GenesisHash, StringComparison.Ordinal)
                ? new SaleChainVerdict(SaleChainStatus.Linked)
                : new SaleChainVerdict(SaleChainStatus.Broken, Reason: "genesis");
        if (previousLineHash is not null)
            return string.Equals(line.PreviousHash, previousLineHash, StringComparison.Ordinal)
                ? new SaleChainVerdict(SaleChainStatus.Linked)
                : new SaleChainVerdict(SaleChainStatus.Broken, Reason: "previous_hash");
        return new SaleChainVerdict(SaleChainStatus.Gap, highestNumberBelow + 1, line.SaleNumber - 1);
    }
}
