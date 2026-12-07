using System.Collections.Frozen;

namespace Janus.Domain.Offline;

/// <summary>Ligne de la grille tarifaire : tarif d'une zone de montée, pour un type de ligne et un profil (F-TAR-02).</summary>
public sealed record FareGridEntry
{
    /// <summary>Crée une entrée.</summary>
    /// <param name="zoneId">Zone de montée.</param>
    /// <param name="lineTypeCode">Type de ligne.</param>
    /// <param name="profileCode">Profil tarifaire.</param>
    /// <param name="fareMillimes">Tarif strictement positif.</param>
    public FareGridEntry(string zoneId, string lineTypeCode, string profileCode, int fareMillimes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fareMillimes);
        ZoneId = OfflineCodes.Require(zoneId, nameof(zoneId));
        LineTypeCode = OfflineCodes.Require(lineTypeCode, nameof(lineTypeCode));
        ProfileCode = OfflineCodes.Require(profileCode, nameof(profileCode));
        FareMillimes = fareMillimes;
    }

    /// <summary>Zone de montée.</summary>
    public string ZoneId { get; }
    /// <summary>Type de ligne.</summary>
    public string LineTypeCode { get; }
    /// <summary>Profil tarifaire.</summary>
    public string ProfileCode { get; }
    /// <summary>Tarif en millimes.</summary>
    public int FareMillimes { get; }
}

/// <summary>
/// Grille tarifaire versionnée. Elle est complète à sa construction : chaque combinaison
/// des zones, types de ligne et profils qu'elle cite a exactement un tarif.
/// </summary>
public sealed class FareGrid
{
    private readonly FrozenDictionary<(string Zone, string LineType, string Profile), int> _fares;

    /// <summary>Crée une grille.</summary>
    /// <param name="version">Version de la grille, reportée sur chaque passage payant.</param>
    /// <param name="entries">Entrées ; aucune combinaison manquante ni en double.</param>
    /// <exception cref="ArgumentException">Grille vide, incomplète ou avec doublon.</exception>
    public FareGrid(string version, IEnumerable<FareGridEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Version = OfflineCodes.Require(version, nameof(version));

        var fares = new Dictionary<(string, string, string), int>();
        foreach (var e in entries)
        {
            if (!fares.TryAdd((e.ZoneId, e.LineTypeCode, e.ProfileCode), e.FareMillimes))
                throw new ArgumentException($"Duplicate fare for zone '{e.ZoneId}', line type '{e.LineTypeCode}', profile '{e.ProfileCode}'.", nameof(entries));
        }
        if (fares.Count == 0)
            throw new ArgumentException("A fare grid must contain at least one fare.", nameof(entries));

        var zones = fares.Keys.Select(k => k.Item1).Distinct(StringComparer.Ordinal).Count();
        var lineTypes = fares.Keys.Select(k => k.Item2).Distinct(StringComparer.Ordinal).Count();
        var profiles = fares.Keys.Select(k => k.Item3).Distinct(StringComparer.Ordinal).Count();
        if ((long)zones * lineTypes * profiles != fares.Count)
            throw new ArgumentException("Incomplete fare grid: every zone, line type and profile combination needs a fare.", nameof(entries));

        _fares = fares.ToFrozenDictionary();
    }

    /// <summary>Version de la grille.</summary>
    public string Version { get; }

    /// <summary>Tarif d'un passage, ou false si un des codes est absent de la grille.</summary>
    public bool TryGetFare(string zoneId, string lineTypeCode, string profileCode, out int fareMillimes) =>
        _fares.TryGetValue((zoneId, lineTypeCode, profileCode), out fareMillimes);
}
