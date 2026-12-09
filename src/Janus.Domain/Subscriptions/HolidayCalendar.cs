using System.Collections.Frozen;

namespace Janus.Domain.Subscriptions;

/// <summary>
/// Calendrier des jours fériés d'une société, en journées de service (ADR-010 §2.4). Tenu par la société
/// et descendu vers les bornes dans le paquet signé : un férié ajouté après la vente s'applique.
/// </summary>
public sealed class HolidayCalendar
{
    private readonly FrozenSet<DateOnly> _holidays;

    /// <summary>Crée un calendrier.</summary>
    public HolidayCalendar(IEnumerable<DateOnly> holidays)
    {
        ArgumentNullException.ThrowIfNull(holidays);
        _holidays = holidays.ToFrozenSet();
    }

    /// <summary>Calendrier sans jour férié.</summary>
    public static HolidayCalendar Empty { get; } = new([]);

    /// <summary>Jours fériés, par date croissante.</summary>
    public IReadOnlyList<DateOnly> Holidays => [.. _holidays.Order()];

    /// <summary>La journée de service est-elle un jour férié ?</summary>
    public bool IsHoliday(DateOnly serviceDay) => _holidays.Contains(serviceDay);

    /// <summary>La journée de service est-elle un dimanche ou un jour férié ?</summary>
    public bool IsSundayOrHoliday(DateOnly serviceDay) =>
        serviceDay.DayOfWeek == DayOfWeek.Sunday || IsHoliday(serviceDay);
}
