using System.Globalization;
using Janus.Domain.Holders;

namespace Janus.Api.Configuration;

/// <summary>Réglages de la conservation des porteurs (lot 7.2c).</summary>
/// <param name="RetentionDays">Journées de conservation après la fin du but.</param>
/// <param name="PurgeIntervalHours">Intervalle de la tâche de purge, en heures ; 0 la désactive.</param>
public sealed record HolderRetentionSettings(int RetentionDays, int PurgeIntervalHours);

/// <summary>
/// Conservation des porteurs (lot 7.2c, G10) : <c>Holders:RetentionDays</c> (365 par défaut, de 30 à 3650) et
/// <c>Holders:PurgeIntervalHours</c> (24 par défaut, de 0 à 168 ; 0 désactive la tâche). Une valeur hors bornes ou illisible
/// arrête le démarrage : une durée de conservation n'est jamais corrigée en silence.
/// </summary>
public static class HolderRetentionConfiguration
{
    /// <summary>Clé de la durée de conservation.</summary>
    public const string RetentionDaysKey = "Holders:RetentionDays";
    /// <summary>Clé de l'intervalle de la tâche.</summary>
    public const string PurgeIntervalHoursKey = "Holders:PurgeIntervalHours";
    /// <summary>Intervalle par défaut de la tâche (une fois par jour).</summary>
    public const int DefaultPurgeIntervalHours = 24;
    /// <summary>Intervalle maximal (une semaine).</summary>
    public const int MaxPurgeIntervalHours = 168;

    /// <summary>Lit et valide les réglages.</summary>
    /// <exception cref="InvalidOperationException">Valeur illisible ou hors bornes.</exception>
    public static HolderRetentionSettings Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var days = ReadInt(configuration, RetentionDaysKey, HolderRetention.DefaultRetentionDays);
        if (days is not { } retention || !HolderRetention.IsValidRetentionDays(retention))
            throw new InvalidOperationException(
                $"Configuration error: '{RetentionDaysKey}' must be an integer between {HolderRetention.MinRetentionDays} and {HolderRetention.MaxRetentionDays}.");
        var hours = ReadInt(configuration, PurgeIntervalHoursKey, DefaultPurgeIntervalHours);
        if (hours is not { } interval || interval is < 0 or > MaxPurgeIntervalHours)
            throw new InvalidOperationException(
                $"Configuration error: '{PurgeIntervalHoursKey}' must be an integer between 0 (disabled) and {MaxPurgeIntervalHours}.");
        return new HolderRetentionSettings(retention, interval);
    }

    private static int? ReadInt(IConfiguration configuration, string key, int defaultValue)
    {
        var raw = configuration[key];
        if (string.IsNullOrWhiteSpace(raw))
            return defaultValue;
        return int.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
}
