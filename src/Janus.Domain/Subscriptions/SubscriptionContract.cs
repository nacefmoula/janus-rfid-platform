using Janus.Domain.Offline;

namespace Janus.Domain.Subscriptions;

/// <summary>Jours couverts par un abonnement (ADR-010 §2.2 et §2.4).</summary>
public enum SubscriptionVariant
{
    /// <summary>Toutes les journées de service.</summary>
    AllDays = 0,
    /// <summary>Seulement les dimanches et jours fériés.</summary>
    SundaysAndHolidays = 1
}

/// <summary>Référence de la vente d'un contrat : guichet et numéro de vente continu par guichet (ADR-010 §6.2).</summary>
public sealed record SaleReference
{
    /// <summary>Crée une référence de vente.</summary>
    /// <param name="equipmentId">Code du guichet vendeur.</param>
    /// <param name="saleNumber">Numéro de vente, à partir de 1.</param>
    public SaleReference(string equipmentId, long saleNumber)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(saleNumber);
        EquipmentId = OfflineCodes.Require(equipmentId, nameof(equipmentId));
        SaleNumber = saleNumber;
    }

    /// <summary>Code du guichet vendeur.</summary>
    public string EquipmentId { get; }
    /// <summary>Numéro de vente du guichet.</summary>
    public long SaleNumber { get; }
}

/// <summary>Une ligne et les sections qu'un abonnement y couvre.</summary>
public sealed record LineSections
{
    /// <summary>Crée une ligne couverte.</summary>
    /// <param name="lineId">Code de la ligne.</param>
    /// <param name="sectionIds">Sections couvertes, au moins une.</param>
    public LineSections(string lineId, IEnumerable<string> sectionIds)
    {
        ArgumentNullException.ThrowIfNull(sectionIds);
        LineId = OfflineCodes.Require(lineId, nameof(lineId));
        SectionIds = [.. sectionIds.Select(s => OfflineCodes.Require(s, nameof(sectionIds))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (SectionIds.Count == 0)
            throw new ArgumentException("A covered line must list at least one section.", nameof(sectionIds));
    }

    /// <summary>Code de la ligne.</summary>
    public string LineId { get; }
    /// <summary>Sections couvertes, sans doublon, par ordre ordinal.</summary>
    public IReadOnlyList<string> SectionIds { get; }
}

/// <summary>Périmètre d'un abonnement : tout le réseau, ou des lignes avec leurs sections (ADR-010 §2.2).</summary>
public sealed class SubscriptionPerimeter
{
    private SubscriptionPerimeter(bool wholeNetwork, IReadOnlyList<LineSections> lines)
    {
        WholeNetwork = wholeNetwork;
        Lines = lines;
    }

    /// <summary>Tout le réseau.</summary>
    public static SubscriptionPerimeter Network { get; } = new(wholeNetwork: true, []);

    /// <summary>Des lignes avec leurs sections ; une ligne citée deux fois réunit ses sections.</summary>
    /// <exception cref="ArgumentException">Aucune ligne.</exception>
    public static SubscriptionPerimeter ForLines(IEnumerable<LineSections> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var merged = lines
            .GroupBy(l => l.LineId, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new LineSections(g.Key, g.SelectMany(l => l.SectionIds)))
            .ToArray();
        if (merged.Length == 0)
            throw new ArgumentException("A line perimeter must list at least one line.", nameof(lines));
        return new SubscriptionPerimeter(wholeNetwork: false, merged);
    }

    /// <summary>Le périmètre est-il tout le réseau ?</summary>
    public bool WholeNetwork { get; }

    /// <summary>Lignes couvertes, par code croissant (vide pour tout le réseau).</summary>
    public IReadOnlyList<LineSections> Lines { get; }

    /// <summary>Le périmètre couvre-t-il cette section de cette ligne ?</summary>
    public bool Covers(string lineId, string sectionId) =>
        WholeNetwork || Lines.Any(l => string.Equals(l.LineId, lineId, StringComparison.Ordinal)
            && l.SectionIds.Contains(sectionId, StringComparer.Ordinal));
}

/// <summary>Abonnement inscrit sur la carte (fichier 02, ADR-010 §2.2). Les dates sont des journées de service, incluses.</summary>
public sealed record SubscriptionContract
{
    /// <summary>Crée un abonnement.</summary>
    /// <param name="index">Emplacement dans le fichier 02, de 0 à <see cref="CardLayout.MaxContracts"/> − 1.</param>
    /// <param name="productCode">Code du produit vendu.</param>
    /// <param name="firstServiceDay">Première journée de service couverte.</param>
    /// <param name="lastServiceDay">Dernière journée de service couverte, au plus tôt la première.</param>
    /// <param name="perimeter">Périmètre.</param>
    /// <param name="variant">Jours couverts.</param>
    /// <param name="sale">Vente d'origine.</param>
    public SubscriptionContract(
        int index,
        string productCode,
        DateOnly firstServiceDay,
        DateOnly lastServiceDay,
        SubscriptionPerimeter perimeter,
        SubscriptionVariant variant,
        SaleReference sale)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, CardLayout.MaxContracts);
        if (lastServiceDay < firstServiceDay)
            throw new ArgumentException("A subscription cannot end before it starts.", nameof(lastServiceDay));
        ArgumentNullException.ThrowIfNull(perimeter);
        ArgumentNullException.ThrowIfNull(sale);
        if (!Enum.IsDefined(variant))
            throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown subscription variant.");

        Index = index;
        ProductCode = OfflineCodes.Require(productCode, nameof(productCode));
        FirstServiceDay = firstServiceDay;
        LastServiceDay = lastServiceDay;
        Perimeter = perimeter;
        Variant = variant;
        Sale = sale;
    }

    /// <summary>Emplacement dans le fichier 02.</summary>
    public int Index { get; }
    /// <summary>Code du produit vendu.</summary>
    public string ProductCode { get; }
    /// <summary>Première journée de service couverte.</summary>
    public DateOnly FirstServiceDay { get; }
    /// <summary>Dernière journée de service couverte.</summary>
    public DateOnly LastServiceDay { get; }
    /// <summary>Périmètre.</summary>
    public SubscriptionPerimeter Perimeter { get; }
    /// <summary>Jours couverts.</summary>
    public SubscriptionVariant Variant { get; }
    /// <summary>Vente d'origine.</summary>
    public SaleReference Sale { get; }

    /// <summary>La journée de service est-elle dans la période de l'abonnement ?</summary>
    public bool IsInPeriod(DateOnly serviceDay) => serviceDay >= FirstServiceDay && serviceDay <= LastServiceDay;

    /// <summary>La variante couvre-t-elle cette journée de service ?</summary>
    public bool CoversDay(DateOnly serviceDay, HolidayCalendar holidays)
    {
        ArgumentNullException.ThrowIfNull(holidays);
        return Variant == SubscriptionVariant.AllDays || holidays.IsSundayOrHoliday(serviceDay);
    }
}

/// <summary>
/// Profil du porteur inscrit sur la carte (fichier 01, ADR-010 §2.5). Un profil expiré invalide les
/// abonnements sans bloquer la carte.
/// </summary>
public sealed record CardProfile
{
    /// <summary>Crée un profil.</summary>
    /// <param name="profileCode">Code du profil (opaque : scolaire, universitaire, gratuité, civil…).</param>
    /// <param name="lastServiceDay">Dernière journée de service du profil, ou null s'il n'expire pas (civil).</param>
    public CardProfile(string profileCode, DateOnly? lastServiceDay)
    {
        ProfileCode = OfflineCodes.Require(profileCode, nameof(profileCode));
        LastServiceDay = lastServiceDay;
    }

    /// <summary>Code du profil.</summary>
    public string ProfileCode { get; }
    /// <summary>Dernière journée de service du profil, ou null.</summary>
    public DateOnly? LastServiceDay { get; }

    /// <summary>Le profil est-il valable cette journée de service ?</summary>
    public bool IsValidOn(DateOnly serviceDay) => LastServiceDay is not { } last || serviceDay <= last;
}
