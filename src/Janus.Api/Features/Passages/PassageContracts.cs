namespace Janus.Api.Features.Passages;

/// <summary>Nombre de passages acceptés et refusés d'un regroupement.</summary>
/// <param name="Accepted">Passages acceptés (feu vert).</param>
/// <param name="Refused">Passages refusés, y compris une carte retirée trop tôt.</param>
public sealed record PassageCount(int Accepted, int Refused);

/// <summary>Passages d'une journée de service.</summary>
public sealed record DayPassages(DateOnly Day, int Accepted, int Refused);

/// <summary>Passages d'une heure de la journée de service (0 à 23, heure du réseau).</summary>
public sealed record HourPassages(int Hour, int Accepted, int Refused);

/// <summary>Passages d'une heure d'un jour de la semaine (1 = lundi, 7 = dimanche).</summary>
public sealed record WeekHourPassages(int Weekday, int Hour, int Accepted, int Refused);

/// <summary>Passages d'une ligne.</summary>
public sealed record LinePassages(string LineCode, int Accepted, int Refused);

/// <summary>Passages d'une section d'une ligne.</summary>
public sealed record SectionPassages(string LineCode, string SectionCode, int Accepted, int Refused);

/// <summary>Passages acceptés avec un produit ; <c>null</c> quand la vente de l'abonnement n'est pas encore arrivée au serveur.</summary>
public sealed record ProductPassages(string? ProductCode, int Accepted);

/// <summary>Refus d'un motif.</summary>
public sealed record RefusalPassages(string Reason, int Refused);

/// <summary>
/// Passages d'une heure, d'une ligne et d'un produit, ou d'un motif de refus. Ces cellules se somment dans tous les sens :
/// l'écran croise les filtres sans redemander la période au serveur.
/// </summary>
/// <param name="Hour">Heure de la journée.</param>
/// <param name="LineCode">Ligne.</param>
/// <param name="ProductCode">Produit d'un passage accepté ; null s'il est inconnu ou si le passage est refusé.</param>
/// <param name="Refusal">Motif d'un refus ; null pour un passage accepté.</param>
/// <param name="Count">Nombre de passages.</param>
public sealed record PassageCell(int Hour, string LineCode, string? ProductCode, string? Refusal, int Count);

/// <summary>Fréquentation d'une période, comptée sur les passages remontés par les bornes.</summary>
/// <param name="OrganizationCode">Société.</param>
/// <param name="From">Première journée de service.</param>
/// <param name="To">Dernière journée de service.</param>
/// <param name="LineCode">Ligne demandée, ou null pour tout le réseau.</param>
/// <param name="SectionCode">Section demandée, ou null.</param>
/// <param name="ProductCode">Produit demandé, ou null.</param>
/// <param name="FromHour">Première heure demandée, ou null pour toute la journée.</param>
/// <param name="ToHour">Dernière heure demandée (comprise), ou null.</param>
/// <param name="Accepted">Passages acceptés.</param>
/// <param name="Refused">Passages refusés.</param>
/// <param name="Cards">Cartes différentes présentées.</param>
/// <param name="Days">Par journée, dans l'ordre ; une journée sans passage est absente.</param>
/// <param name="Hours">Par heure de la journée.</param>
/// <param name="WeekHours">Par jour de la semaine et heure.</param>
/// <param name="Lines">Par ligne, la plus fréquentée d'abord.</param>
/// <param name="Sections">Par section.</param>
/// <param name="Products">Par produit accepté.</param>
/// <param name="Refusals">Par motif de refus.</param>
/// <param name="Cells">Par heure, ligne et produit ou motif de refus.</param>
public sealed record PassageStatisticsDto(
    string OrganizationCode, DateOnly From, DateOnly To, string? LineCode, string? SectionCode, string? ProductCode,
    int? FromHour, int? ToHour,
    int Accepted, int Refused, int Cards,
    IReadOnlyList<DayPassages> Days,
    IReadOnlyList<HourPassages> Hours,
    IReadOnlyList<WeekHourPassages> WeekHours,
    IReadOnlyList<LinePassages> Lines,
    IReadOnlyList<SectionPassages> Sections,
    IReadOnlyList<ProductPassages> Products,
    IReadOnlyList<RefusalPassages> Refusals,
    IReadOnlyList<PassageCell> Cells);

/// <summary>Dernier endroit connu d'une borne : la ligne et la section de son dernier passage de la journée.</summary>
/// <param name="TerminalCode">Borne.</param>
/// <param name="LineCode">Ligne du dernier passage.</param>
/// <param name="SectionCode">Section du dernier passage.</param>
/// <param name="At">Heure du dernier passage.</param>
/// <param name="Accepted">Passages acceptés de la journée.</param>
/// <param name="Refused">Passages refusés de la journée.</param>
public sealed record TerminalPosition(string TerminalCode, string LineCode, string SectionCode, DateTimeOffset At, int Accepted, int Refused);

/// <summary>Passage récent. La carte n'est montrée que par ses quatre derniers caractères.</summary>
public sealed record RecentPassage(
    long Id, DateTimeOffset At, string TerminalCode, string LineCode, string SectionCode, bool Accepted, string Reason, string? ProductCode, string CardEnd);

/// <summary>Réseau en direct : la journée de service en cours.</summary>
/// <param name="OrganizationCode">Société.</param>
/// <param name="ServiceDay">Journée de service en cours.</param>
/// <param name="At">Heure du serveur.</param>
/// <param name="Accepted">Passages acceptés de la journée.</param>
/// <param name="Refused">Passages refusés de la journée.</param>
/// <param name="LastHour">Passages de la dernière heure écoulée.</param>
/// <param name="SameTimeLastWeek">Passages de la même journée de la semaine précédente, arrêtés à la même heure.</param>
/// <param name="Hours">Par heure.</param>
/// <param name="Lines">Par ligne.</param>
/// <param name="Sections">Par section.</param>
/// <param name="Cells">Par heure, ligne et produit ou motif de refus.</param>
/// <param name="Terminals">Dernier endroit connu de chaque borne active aujourd'hui.</param>
/// <param name="Recent">Derniers passages, le plus récent d'abord.</param>
public sealed record LivePassagesDto(
    string OrganizationCode, DateOnly ServiceDay, DateTimeOffset At, int Accepted, int Refused,
    PassageCount LastHour, PassageCount SameTimeLastWeek,
    IReadOnlyList<HourPassages> Hours,
    IReadOnlyList<LinePassages> Lines,
    IReadOnlyList<SectionPassages> Sections,
    IReadOnlyList<PassageCell> Cells,
    IReadOnlyList<TerminalPosition> Terminals,
    IReadOnlyList<RecentPassage> Recent);
