namespace Janus.Domain.Subscriptions;

/// <summary>
/// Journée de service (ADR-010 §2.3) : de l'heure de fin (3 h par défaut, réglable par société) au lendemain
/// à la même heure, dans le fuseau de la société (<c>Africa/Tunis</c> par défaut). Un bus de 0 h 30 compte
/// pour la veille. Toutes les dates d'abonnement, de profil et de carte sont des journées de service.
/// </summary>
/// <remarks>
/// La journée d'un instant est définie par les débuts de journée : la journée d est l'intervalle
/// [<see cref="StartOf"/>(d), <see cref="StartOf"/>(d + 1)[. Elle est donc croissante avec l'instant,
/// même autour d'un changement d'heure : une heure de fin qui n'existe pas (heure sautée) est reportée
/// au premier instant valide qui suit, une heure de fin qui existe deux fois (heure répétée) prend sa
/// première occurrence.
/// </remarks>
public sealed class ServiceDayClock
{
    /// <summary>Fuseau par défaut.</summary>
    public const string DefaultTimeZoneId = "Africa/Tunis";

    /// <summary>Heure de fin par défaut : 3 h.</summary>
    public static readonly TimeSpan DefaultEndTime = TimeSpan.FromHours(3);

    /// <summary>Heure de fin maximale acceptée : 6 h.</summary>
    public static readonly TimeSpan MaxEndTime = TimeSpan.FromHours(6);

    /// <summary>Crée une horloge de journée de service.</summary>
    /// <param name="timeZone">Fuseau de la société.</param>
    /// <param name="endTime">Heure locale de fin de journée, de 0 h à 6 h, à la minute.</param>
    /// <exception cref="ArgumentOutOfRangeException">Heure hors de 0 h à 6 h, ou pas à la minute.</exception>
    public ServiceDayClock(TimeZoneInfo timeZone, TimeSpan endTime)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (endTime < TimeSpan.Zero || endTime > MaxEndTime || endTime.Ticks % TimeSpan.TicksPerMinute != 0)
            throw new ArgumentOutOfRangeException(nameof(endTime), endTime, "The service day end time must be a whole minute between 00:00 and 06:00.");
        TimeZone = timeZone;
        EndTime = endTime;
    }

    /// <summary>Horloge par défaut : <c>Africa/Tunis</c>, fin à 3 h.</summary>
    public static ServiceDayClock Default() => Create(DefaultTimeZoneId, DefaultEndTime);

    /// <summary>Crée une horloge à partir d'un identifiant de fuseau IANA.</summary>
    /// <exception cref="TimeZoneNotFoundException">Fuseau inconnu du système.</exception>
    public static ServiceDayClock Create(string timeZoneId, TimeSpan endTime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);
        return new ServiceDayClock(TimeZoneInfo.FindSystemTimeZoneById(timeZoneId), endTime);
    }

    /// <summary>Fuseau de la société.</summary>
    public TimeZoneInfo TimeZone { get; }

    /// <summary>Heure locale de fin de journée.</summary>
    public TimeSpan EndTime { get; }

    /// <summary>Journée de service d'un instant.</summary>
    public DateOnly ServiceDayOf(DateTimeOffset instant)
    {
        var wallClock = TimeZoneInfo.ConvertTime(instant, TimeZone).DateTime;
        var day = DateOnly.FromDateTime(wallClock);
        if (wallClock.TimeOfDay < EndTime)
            day = day.AddDays(-1);

        // L'heure locale peut tromper d'un jour autour d'une heure répétée ou sautée : on se recale sur les bornes.
        while (instant < StartOf(day))
            day = day.AddDays(-1);
        while (instant >= StartOf(day.AddDays(1)))
            day = day.AddDays(1);
        return day;
    }

    /// <summary>Premier instant d'une journée de service (inclus).</summary>
    public DateTimeOffset StartOf(DateOnly serviceDay)
    {
        var wallClock = serviceDay.ToDateTime(TimeOnly.FromTimeSpan(EndTime), DateTimeKind.Unspecified);
        // Heure sautée : premier instant valide qui suit (les décalages réels sont des minutes entières).
        while (TimeZone.IsInvalidTime(wallClock))
            wallClock = wallClock.AddMinutes(1);
        if (TimeZone.IsAmbiguousTime(wallClock))
        {
            // Heure répétée : la première occurrence est celle du décalage le plus grand.
            var offset = TimeZone.GetAmbiguousTimeOffsets(wallClock).Max();
            return new DateTimeOffset(wallClock, offset);
        }
        return new DateTimeOffset(wallClock, TimeZone.GetUtcOffset(wallClock));
    }

    /// <summary>
    /// Instant de la journée <paramref name="serviceDay"/> où il s'est écoulé la même durée que dans la journée en cours : une
    /// journée inachevée se compare à la même heure, sans qu'un changement d'heure fausse la comparaison.
    /// </summary>
    public DateTimeOffset SameTimeOn(DateOnly serviceDay, DateTimeOffset now) => StartOf(serviceDay) + (now - StartOf(ServiceDayOf(now)));
}
