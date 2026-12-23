namespace Janus.Domain.Accounting;

/// <summary>Partage d'un montant entier au plus fort reste : la somme des parts est toujours égale au total.</summary>
public static class LargestRemainder
{
    /// <summary>
    /// Parts de <paramref name="total"/> selon <paramref name="weights"/>. Sans aucun poids, toutes les parts sont nulles : l'appelant
    /// décide où va le montant. À reste égal, la première part passe devant : le résultat ne dépend que des données.
    /// </summary>
    public static IReadOnlyList<long> Split(long total, IReadOnlyList<long> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        if (weights.Any(w => w < 0))
            throw new ArgumentOutOfRangeException(nameof(weights), "Weights cannot be negative.");
        var sum = weights.Aggregate(Int128.Zero, (a, w) => a + w);
        var shares = new long[weights.Count];
        if (sum == 0)
            return shares;
        var remainders = new Int128[weights.Count];
        for (var i = 0; i < weights.Count; i++)
        {
            var product = (Int128)total * weights[i];
            shares[i] = (long)(product / sum);
            remainders[i] = product % sum;
        }
        var left = total - shares.Sum();
        foreach (var i in Enumerable.Range(0, weights.Count).OrderByDescending(i => remainders[i]).ThenBy(i => i).Take((int)left))
            shares[i]++;
        return shares;
    }
}
