namespace Janus.Api.Features.Passages;

/// <summary>Passages d'un moment de la journée.</summary>
/// <param name="Accepted">Acceptés, autocollants scannés compris.</param>
/// <param name="Refused">Refusés.</param>
/// <param name="Boardings">Autocollants scannés : les deux mesures se comparent séparément.</param>
public sealed record PassageMoment(int Accepted, int Refused, int Boardings);

/// <summary>D'où vient un trajet compté.</summary>
public static class JourneySources
{
    /// <summary>Carte passée à une borne.</summary>
    public const string Card = "CARD";
    /// <summary>Titre QR lu par une borne (ADR-022).</summary>
    public const string Reader = "READER";
    /// <summary>Autocollant du bus scanné avec un titre numérique.</summary>
    public const string Pass = "PASS";
    /// <summary>Toutes les origines.</summary>
    public static IReadOnlyList<string> All { get; } = [Card, Reader, Pass];
    /// <summary>Réponse d'une montée : l'autocollant compte, il ne refuse jamais.</summary>
    public const string Boarded = "BOARDED";
    /// <summary>Ligne d'un bus à qui aucune ligne n'est donnée. Ce n'est pas un code de ligne valable : aucune confusion possible.</summary>
    public const string UnknownLine = "?";
}

/// <summary>Trajets d'une origine.</summary>
/// <param name="Source">Borne ou autocollant (<see cref="JourneySources"/>).</param>
/// <param name="Accepted">Trajets acceptés.</param>
/// <param name="Refused">Refus ; toujours zéro pour un autocollant.</param>
/// <param name="Holders">Cartes ou titres différents.</param>
public sealed record SourcePassages(string Source, int Accepted, int Refused, int Holders);

/// <summary>
/// Ce que les contrôles disent du comptage par autocollant : un scan est volontaire, donc des montées manquent. Rien n'est corrigé
/// dans les chiffres ; la part est montrée à côté.
/// </summary>
/// <param name="Checked">Voyageurs contrôlés avec un titre numérique valable.</param>
/// <param name="Scanned">Parmi eux, ceux qui avaient scanné leur bus ou montré leur code à la borne.</param>
/// <param name="Paper">Parmi eux, ceux qui avaient un titre papier : ils ne peuvent pas scanner un autocollant.</param>
public sealed record ScanCoverage(int Checked, int Scanned, int Paper);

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
/// <param name="Source">Borne ou autocollant (<see cref="JourneySources"/>).</param>
public sealed record PassageCell(int Hour, string LineCode, string? ProductCode, string? Refusal, int Count, string Source);

/// <summary>Fréquentation d'une période, comptée sur les passages remontés par les bornes et les montées scannées.</summary>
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
/// <param name="Cards">Cartes différentes présentées aux bornes.</param>
/// <param name="Days">Par journée, dans l'ordre ; une journée sans passage est absente.</param>
/// <param name="Hours">Par heure de la journée.</param>
/// <param name="WeekHours">Par jour de la semaine et heure.</param>
/// <param name="Lines">Par ligne, la plus fréquentée d'abord.</param>
/// <param name="Sections">Par section.</param>
/// <param name="Products">Par produit accepté.</param>
/// <param name="Refusals">Par motif de refus.</param>
/// <param name="Cells">Par heure, ligne, produit ou motif de refus, et origine.</param>
/// <param name="Sources">Par origine.</param>
/// <param name="Coverage">Part des montées scannées, d'après les contrôles de la période.</param>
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
    IReadOnlyList<PassageCell> Cells,
    IReadOnlyList<SourcePassages> Sources,
    ScanCoverage Coverage);

/// <summary>Dernier endroit connu d'une borne : la ligne et la section de son dernier passage de la journée.</summary>
/// <param name="TerminalCode">Borne.</param>
/// <param name="LineCode">Ligne du dernier passage.</param>
/// <param name="SectionCode">Section du dernier passage.</param>
/// <param name="At">Heure du dernier passage.</param>
/// <param name="Accepted">Passages acceptés de la journée.</param>
/// <param name="Refused">Passages refusés de la journée.</param>
public sealed record TerminalPosition(string TerminalCode, string LineCode, string SectionCode, DateTimeOffset At, int Accepted, int Refused);

/// <summary>
/// Trajet récent. Une carte n'est montrée que par ses quatre derniers caractères ; un titre numérique, pas du tout : son numéro suivrait
/// une personne. Une montée n'a pas d'arrêt.
/// </summary>
public sealed record RecentPassage(
    long Id, DateTimeOffset At, string TerminalCode, string LineCode, string? SectionCode, bool Accepted, string Reason, string? ProductCode, string? CardEnd, string Source);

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
/// <param name="PassBoardings">Montées scannées de la journée, comprises dans les passages acceptés.</param>
/// <param name="Buses">Bus différents scannés aujourd'hui.</param>
public sealed record LivePassagesDto(
    string OrganizationCode, DateOnly ServiceDay, DateTimeOffset At, int Accepted, int Refused,
    PassageMoment LastHour, PassageMoment SameTimeLastWeek,
    IReadOnlyList<HourPassages> Hours,
    IReadOnlyList<LinePassages> Lines,
    IReadOnlyList<SectionPassages> Sections,
    IReadOnlyList<PassageCell> Cells,
    IReadOnlyList<TerminalPosition> Terminals,
    IReadOnlyList<RecentPassage> Recent,
    int PassBoardings,
    int Buses);
