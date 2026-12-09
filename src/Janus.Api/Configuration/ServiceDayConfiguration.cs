using System.Globalization;
using Janus.Domain.Subscriptions;

namespace Janus.Api.Configuration;

/// <summary>
/// Journée de service de la société (ADR-010 §2.3) : <c>ServiceDay:TimeZone</c> (fuseau IANA, <c>Africa/Tunis</c>
/// par défaut) et <c>ServiceDay:EndTime</c> (heure locale de fin, <c>HH:mm</c> de 00:00 à 06:00, <c>03:00</c> par défaut).
/// </summary>
/// <remarks>
/// Un fuseau introuvable (image sans données de fuseaux, identifiant inconnu) ou une heure invalide arrêtent le
/// démarrage : une API qui calculerait les journées en UTC rattacherait les passages de la nuit au mauvais jour.
/// </remarks>
public static class ServiceDayConfiguration
{
    /// <summary>Clé du fuseau.</summary>
    public const string TimeZoneKey = "ServiceDay:TimeZone";
    /// <summary>Clé de l'heure de fin.</summary>
    public const string EndTimeKey = "ServiceDay:EndTime";

    /// <summary>Lit l'horloge de la journée de service.</summary>
    /// <exception cref="InvalidOperationException">Fuseau introuvable sur le système, ou heure de fin invalide.</exception>
    public static ServiceDayClock Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var zoneId = configuration[TimeZoneKey];
        if (string.IsNullOrWhiteSpace(zoneId))
            zoneId = ServiceDayClock.DefaultTimeZoneId;
        var endText = configuration[EndTimeKey];

        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId.Trim());
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new InvalidOperationException(
                $"Configuration error: '{TimeZoneKey}' time zone '{zoneId.Trim()}' is not available on this system (missing time zone data?).", ex);
        }

        var endTime = ServiceDayClock.DefaultEndTime;
        if (!string.IsNullOrWhiteSpace(endText))
        {
            if (!TimeOnly.TryParseExact(endText.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                || parsed.ToTimeSpan() > ServiceDayClock.MaxEndTime)
                throw new InvalidOperationException($"Configuration error: '{EndTimeKey}' must be a time 'HH:mm' between 00:00 and 06:00.");
            endTime = parsed.ToTimeSpan();
        }
        return new ServiceDayClock(zone, endTime);
    }
}
