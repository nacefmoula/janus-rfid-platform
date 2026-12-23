namespace Janus.Domain.Accounting;

/// <summary>
/// Étalement d'un titre : l'argent encaissé se gagne jour après jour, du premier au dernier jour du titre. Le cumul est arrondi au
/// millime inférieur ; la dernière journée reçoit le reste, donc la somme des mois est toujours égale au montant vendu.
/// </summary>
public static class RevenueSpread
{
    /// <summary>Part gagnée du premier jour jusqu'à <paramref name="through"/> compris.</summary>
    public static long EarnedThrough(long amount, DateOnly first, DateOnly last, DateOnly through)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        ArgumentOutOfRangeException.ThrowIfLessThan(last, first);
        if (through < first)
            return 0;
        if (through >= last)
            return amount;
        return (long)((Int128)amount * (through.DayNumber - first.DayNumber + 1) / (last.DayNumber - first.DayNumber + 1));
    }

    /// <summary>Part gagnée entre deux jours, bornes incluses.</summary>
    public static long EarnedBetween(long amount, DateOnly first, DateOnly last, DateOnly from, DateOnly to) =>
        EarnedThrough(amount, first, last, to) - EarnedThrough(amount, first, last, from.AddDays(-1));

    /// <summary>Montant hors taxe d'un prix taxe comprise ; la TVA est la différence, donc rien ne se perd à l'arrondi.</summary>
    public static long WithoutVat(long amount, int vatPermille)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(vatPermille);
        return (long)((Int128)amount * 1000 / (1000 + vatPermille));
    }
}
