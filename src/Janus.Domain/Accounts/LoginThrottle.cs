namespace Janus.Domain.Accounts;

/// <summary>
/// Attente imposée après des échecs de connexion : rien avant le cinquième échec d'affilée, puis une minute, doublée à chaque nouvel
/// échec, quinze minutes au plus.
/// <para>
/// Les échecs se comptent par origine, jamais pour tout le compte : un appareil qui s'est déjà connecté a son propre compteur, et
/// l'erreur d'un inconnu ailleurs ne le touche pas. Sinon, se tromper à la place d'un agent suffirait à lui fermer son poste.
/// </para>
/// </summary>
public static class LoginThrottle
{
    /// <summary>Nombre d'échecs d'affilée avant la première attente.</summary>
    public const int FailuresBeforeWait = 5;
    /// <summary>
    /// Échecs d'affilée, toutes origines inconnues confondues, avant de freiner les appareils inconnus de ce compte (NIST SP 800-63B-4 §3.2.2 :
    /// cent au plus). Un appareil connu n'est pas concerné.
    /// </summary>
    public const int StrangerFailureLimit = 100;
    /// <summary>Attente la plus longue.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(15);
    /// <summary>Une origine sans nouvel échec depuis cette durée repart de zéro.</summary>
    public static readonly TimeSpan Memory = TimeSpan.FromHours(1);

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
