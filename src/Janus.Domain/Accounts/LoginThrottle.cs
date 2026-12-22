namespace Janus.Domain.Accounts;

/// <summary>
/// Attente imposée après des échecs de connexion : rien avant le cinquième échec d'affilée, puis une minute, doublée à chaque
/// nouvel échec, quinze minutes au plus. Un compte n'est jamais bloqué pour toujours : sinon n'importe qui pourrait priver un
/// agent de son poste en se trompant à sa place.
/// </summary>
public static class LoginThrottle
{
    /// <summary>Nombre d'échecs d'affilée avant la première attente.</summary>
    public const int FailuresBeforeWait = 5;
    /// <summary>Attente la plus longue.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(15);

    /// <summary>Fin de l'attente après <paramref name="failures"/> échecs d'affilée ; null sans attente.</summary>
    public static DateTimeOffset? LockedUntil(int failures, DateTimeOffset now)
    {
        if (failures < FailuresBeforeWait)
            return null;
        var minutes = Math.Pow(2, Math.Min(failures - FailuresBeforeWait, 10));
        var wait = TimeSpan.FromMinutes(minutes);
        return now + (wait < MaxWait ? wait : MaxWait);
    }
}
