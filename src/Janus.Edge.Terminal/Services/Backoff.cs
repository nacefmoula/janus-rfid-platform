namespace Janus.Edge.Terminal.Services;

/// <summary>
/// Attente entre deux essais ratés : elle double à chaque fois jusqu'à un plafond, avec une part de hasard. Après une panne de la
/// plateforme, les bornes de toute la flotte ne reviennent pas à la même seconde.
/// </summary>
internal sealed class Backoff(TimeSpan first, TimeSpan max, Func<double>? random = null)
{
    private readonly Func<double> _random = random ?? Random.Shared.NextDouble;
    private int _failures;

    /// <summary>Attente avant le prochain essai : entre la moitié et la totalité du palier.</summary>
    public TimeSpan Next()
    {
        var step = Math.Min(max.Ticks, first.Ticks * Math.Pow(2, Math.Min(_failures++, 30)));
        return TimeSpan.FromTicks((long)(step * (0.5 + _random() / 2)));
    }

    /// <summary>Un essai a réussi : le suivant raté repart du premier palier.</summary>
    public void Reset() => _failures = 0;
}
