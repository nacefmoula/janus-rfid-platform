using Janus.Domain.Subscriptions;
using static System.FormattableString;

namespace Janus.Domain.Network;

/// <summary>Actions du journal des jours fériés (valeurs stockées, contrainte CK_PublicHolidayEvents_Action).</summary>
public static class HolidayActions
{
    /// <summary>La journée devient fériée.</summary>
    public const string Added = "ADDED";
    /// <summary>La journée n'est plus fériée.</summary>
    public const string Removed = "REMOVED";
}

/// <summary>
/// Événement du journal des jours fériés d'une organisation (lot 7.1a). Le calendrier est le résultat du journal : pour
/// chaque journée, le dernier événement l'emporte. Rien n'est jamais modifié ni supprimé ; un déplacement est un retrait
/// suivi d'un ajout qui cite la journée d'origine.
/// </summary>
public sealed class PublicHolidayEvent
{
    /// <summary>Identifiant technique, croissant dans l'ordre d'écriture.</summary>
    public long Id { get; set; }
    /// <summary>Organisation propriétaire.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Journée de service concernée.</summary>
    public DateOnly Day { get; set; }
    /// <summary>Action (voir <see cref="HolidayActions"/>).</summary>
    public required string Action { get; set; }
    /// <summary>Nom du jour férié (repris de l'ajout pour un retrait).</summary>
    public required string Name { get; set; }
    /// <summary>Journée d'origine quand l'ajout résulte d'un déplacement.</summary>
    public DateOnly? MovedFrom { get; set; }
    /// <summary>Motif obligatoire.</summary>
    public required string Reason { get; set; }
    /// <summary>Acteur authentifié.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Règles du calendrier des jours fériés (ADR-010 §2.4, lot 7.1a). Les fêtes religieuses tunisiennes suivent le calendrier
/// lunaire et leur date n'est confirmée que quelques jours avant : un jour férié futur peut être ajouté, déplacé ou retiré
/// jusqu'à la veille. La journée en cours et les journées passées ne changent plus (<see cref="ReferentialChangeWindow"/>).
/// </summary>
public static class HolidaySchedule
{
    /// <summary>Jours fériés en vigueur selon le journal, avec leur nom.</summary>
    public static IReadOnlyDictionary<DateOnly, string> Current(IEnumerable<PublicHolidayEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        return events
            .GroupBy(e => e.Day)
            .Select(g => g.MaxBy(e => e.Id)!)
            .Where(e => e.Action == HolidayActions.Added)
            .ToDictionary(e => e.Day, e => e.Name);
    }

    /// <summary>Calendrier utilisé par la règle de validation des abonnements.</summary>
    public static HolidayCalendar ToCalendar(IEnumerable<PublicHolidayEvent> events) => new(Current(events).Keys);

    /// <summary>Contrôle un ajout.</summary>
    public static NetworkRefusal? CheckAdd(DateOnly day, DateOnly today, IReadOnlyDictionary<DateOnly, string> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (!ReferentialChangeWindow.IsOpen(day, today))
            return TooLate(day);
        return current.ContainsKey(day) ? Exists(day) : null;
    }

    /// <summary>Contrôle un retrait.</summary>
    public static NetworkRefusal? CheckRemove(DateOnly day, DateOnly today, IReadOnlyDictionary<DateOnly, string> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (!ReferentialChangeWindow.IsOpen(day, today))
            return TooLate(day);
        return current.ContainsKey(day) ? null : NotFound(day);
    }

    /// <summary>Contrôle un déplacement : les deux journées sont futures, la première est fériée, la seconde ne l'est pas.</summary>
    public static NetworkRefusal? CheckMove(DateOnly from, DateOnly to, DateOnly today, IReadOnlyDictionary<DateOnly, string> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (from == to)
            return new NetworkRefusal("invalid_move", "A holiday cannot be moved to the same day.");
        if (!ReferentialChangeWindow.IsOpen(from, today))
            return TooLate(from);
        if (!ReferentialChangeWindow.IsOpen(to, today))
            return TooLate(to);
        if (!current.ContainsKey(from))
            return NotFound(from);
        return current.ContainsKey(to) ? Exists(to) : null;
    }

    private static NetworkRefusal TooLate(DateOnly day) =>
        new("holiday_change_too_late", Invariant($"The service day {day:yyyy-MM-dd} has already started or is past: holidays can change until the eve."));

    private static NetworkRefusal Exists(DateOnly day) => new("holiday_exists", Invariant($"{day:yyyy-MM-dd} is already a holiday."));

    private static NetworkRefusal NotFound(DateOnly day) => new("holiday_not_found", Invariant($"{day:yyyy-MM-dd} is not a holiday."));
}
