namespace Janus.Domain.Network;

/// <summary>Version datée du référentiel (ligne, profil, grille de prix).</summary>
public interface IDatedVersion
{
    /// <summary>Numéro de publication, continu, à partir de 1.</summary>
    int Version { get; }
    /// <summary>Première journée de service où la version s'applique.</summary>
    DateOnly EffectiveFrom { get; }
}

/// <summary>
/// Règle commune du référentiel versionné (lots 7.1a et 7.1b) : le jour J, la version en vigueur est la dernière publiée
/// parmi celles déjà entrées en vigueur. Une publication décrit donc l'objet à partir de sa journée d'effet et remplace
/// toute version publiée avant elle, y compris une version future pas encore en vigueur. Comme une publication prend effet
/// au plus tôt le lendemain (<see cref="ReferentialChangeWindow"/>), aucune journée commencée ne change.
/// </summary>
public static class VersionSchedule
{
    /// <summary>Version en vigueur la journée <paramref name="serviceDay"/>, ou null si aucune n'est encore entrée en vigueur.</summary>
    public static T? InEffect<T>(IEnumerable<T> versions, DateOnly serviceDay) where T : class, IDatedVersion
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions
            .Where(v => v.EffectiveFrom <= serviceDay)
            .MaxBy(v => v.Version);
    }
}
