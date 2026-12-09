using Janus.Domain.Network;
using Janus.Domain.Subscriptions;

namespace Janus.Domain.Catalog;

/// <summary>Variantes stockées (contrainte CK_Products_Variant), correspondant à <see cref="SubscriptionVariant"/>.</summary>
public static class ProductVariants
{
    /// <summary>Toutes les journées de service.</summary>
    public const string AllDays = "ALL_DAYS";
    /// <summary>Dimanches et jours fériés seulement.</summary>
    public const string SundaysAndHolidays = "SUNDAYS_AND_HOLIDAYS";

    /// <summary>Normalise une variante saisie ; null si elle est inconnue.</summary>
    public static string? Normalize(string? variant) => variant?.Trim().ToUpperInvariant() switch
    {
        AllDays => AllDays,
        SundaysAndHolidays => SundaysAndHolidays,
        _ => null
    };

    /// <summary>Variante du modèle d'abonnement.</summary>
    public static SubscriptionVariant ToSubscriptionVariant(string variant) => variant switch
    {
        AllDays => SubscriptionVariant.AllDays,
        SundaysAndHolidays => SubscriptionVariant.SundaysAndHolidays,
        _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown product variant.")
    };
}

/// <summary>
/// Produit vendu (ADR-010 §2.2, lot 7.1b) : durée, variante et périmètre. Un produit ne change jamais (table en ajout seul) :
/// pour le modifier, on crée un autre produit. Il n'a pas de statut : absent de la grille de prix en vigueur, il n'est pas vendu.
/// </summary>
public sealed class Product
{
    /// <summary>Identifiant technique.</summary>
    public int Id { get; set; }
    /// <summary>Organisation propriétaire.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Code du produit (format <see cref="NetworkCodes"/>), unique dans l'organisation, jamais réutilisé, inscrit sur la carte.</summary>
    public required string Code { get; set; }
    /// <summary>Nom lisible.</summary>
    public required string Name { get; set; }
    /// <summary>Durée en journées de service (voir <see cref="SubscriptionDurations"/>).</summary>
    public int DurationDays { get; set; }
    /// <summary>Variante (voir <see cref="ProductVariants"/>).</summary>
    public required string Variant { get; set; }
    /// <summary>Tout le réseau (sinon les sections de <see cref="Sections"/>).</summary>
    public bool WholeNetwork { get; set; }
    /// <summary>Motif obligatoire.</summary>
    public required string Reason { get; set; }
    /// <summary>Acteur authentifié.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Sections couvertes (vide pour tout le réseau).</summary>
    public ICollection<ProductSection> Sections { get; } = new List<ProductSection>();

    /// <summary>Périmètre au sens du modèle d'abonnement.</summary>
    public SubscriptionPerimeter ToPerimeter() => WholeNetwork
        ? SubscriptionPerimeter.Network
        : SubscriptionPerimeter.ForLines(Sections
            .GroupBy(s => s.LineCode, StringComparer.Ordinal)
            .Select(g => new LineSections(g.Key, g.Select(s => s.SectionCode))));
}

/// <summary>Section couverte par un produit (ligne et section par leur code).</summary>
public sealed class ProductSection
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation propriétaire (celle du produit).</summary>
    public int OrganizationId { get; set; }
    /// <summary>Produit.</summary>
    public int ProductId { get; set; }
    /// <summary>Code de la ligne.</summary>
    public required string LineCode { get; set; }
    /// <summary>Code de la section.</summary>
    public required string SectionCode { get; set; }
}

/// <summary>Ligne demandée dans le périmètre d'un produit, avant validation.</summary>
/// <param name="LineCode">Code de la ligne.</param>
/// <param name="SectionCodes">Sections couvertes ; vide ou null = toutes les sections de la version publiée.</param>
public sealed record PerimeterLineDraft(string? LineCode, IReadOnlyList<string?>? SectionCodes);

/// <summary>Produit validé.</summary>
public sealed record ValidProduct(string Code, string Name, int DurationDays, string Variant, bool WholeNetwork, IReadOnlyList<(string LineCode, string SectionCode)> Sections);

/// <summary>Règles de création d'un produit (lot 7.1b).</summary>
public static class ProductRules
{
    /// <summary>Nombre maximal de lignes citées dans le périmètre d'un produit.</summary>
    public const int MaxPerimeterLines = 64;

    /// <summary>
    /// Valide un produit. Durée parmi 7, 30, 182 et 365 ; périmètre « tout le réseau » ou au moins une ligne. Chaque ligne
    /// et section citée doit exister dans la <b>dernière version publiée</b> de la ligne, et cette version doit être active ;
    /// une ligne citée sans section couvre toutes les sections de cette version.
    /// </summary>
    /// <param name="code">Code saisi.</param>
    /// <param name="name">Nom saisi.</param>
    /// <param name="durationDays">Durée en journées de service.</param>
    /// <param name="variant">Variante (ALL_DAYS par défaut).</param>
    /// <param name="wholeNetwork">Tout le réseau.</param>
    /// <param name="lines">Lignes du périmètre (vide pour tout le réseau).</param>
    /// <param name="latestLineVersions">Dernière version publiée de chaque ligne de l'organisation, par code de ligne.</param>
    public static (ValidProduct? Product, NetworkRefusal? Refusal) Validate(
        string? code, string? name, int? durationDays, string? variant, bool wholeNetwork, IReadOnlyList<PerimeterLineDraft>? lines,
        IReadOnlyDictionary<string, NetworkLineVersion> latestLineVersions)
    {
        ArgumentNullException.ThrowIfNull(latestLineVersions);
        var normalizedCode = NetworkCodes.Normalize(code);
        if (!NetworkCodes.IsValid(normalizedCode))
            return Refuse("invalid_product_code", "Product code must be 1 to 16 characters: A-Z, 0-9 and '-', starting with a letter or digit.");
        var normalizedName = NetworkCodes.NormalizeName(name);
        if (normalizedName is null)
            return Refuse("invalid_name", $"Product name must be 1 to {JanusSchemaLimits.NetworkNameMaxLength} characters, without control characters.");
        if (durationDays is not { } days || !SubscriptionDurations.IsAllowed(days))
            return Refuse("invalid_duration", "durationDays must be 7, 30, 182 or 365.");
        var normalizedVariant = ProductVariants.Normalize(variant ?? ProductVariants.AllDays);
        if (normalizedVariant is null)
            return Refuse("invalid_variant", "variant must be ALL_DAYS or SUNDAYS_AND_HOLIDAYS.");

        lines ??= [];
        if (wholeNetwork)
        {
            if (lines.Count != 0)
                return Refuse("invalid_perimeter", "A whole-network product lists no line.");
            return (new ValidProduct(normalizedCode!, normalizedName, days, normalizedVariant, true, []), null);
        }
        if (lines.Count == 0 || lines.Count > MaxPerimeterLines)
            return Refuse("invalid_perimeter", $"A product covers the whole network or 1 to {MaxPerimeterLines} lines.");

        var sections = new SortedSet<(string, string)>(Comparer<(string, string)>.Create((a, b) =>
        {
            var byLine = string.CompareOrdinal(a.Item1, b.Item1);
            return byLine != 0 ? byLine : string.CompareOrdinal(a.Item2, b.Item2);
        }));
        foreach (var line in lines)
        {
            var lineCode = NetworkCodes.Normalize(line?.LineCode);
            if (!NetworkCodes.IsValid(lineCode))
                return Refuse("invalid_line_code", "Invalid line code in the perimeter.");
            if (!latestLineVersions.TryGetValue(lineCode!, out var version))
                return Refuse("perimeter_line_not_found", $"Line '{lineCode}' does not exist in the organization.");
            if (version.Status != LineStatuses.Active)
                return Refuse("perimeter_line_inactive", $"Line '{lineCode}' is inactive in its latest published version.");

            var available = version.Sections.Select(s => s.Code).ToHashSet(StringComparer.Ordinal);
            var requested = line!.SectionCodes is { Count: > 0 } list ? list : [.. available];
            foreach (var raw in requested)
            {
                var sectionCode = NetworkCodes.Normalize(raw);
                if (!NetworkCodes.IsValid(sectionCode))
                    return Refuse("invalid_section_code", "Invalid section code in the perimeter.");
                if (!available.Contains(sectionCode!))
                    return Refuse("perimeter_section_not_found", $"Section '{sectionCode}' is not in the latest published version of line '{lineCode}'.");
                sections.Add((lineCode!, sectionCode!));
            }
        }
        return (new ValidProduct(normalizedCode!, normalizedName, days, normalizedVariant, false, [.. sections]), null);
    }

    private static (ValidProduct?, NetworkRefusal?) Refuse(string code, string message) => (null, new NetworkRefusal(code, message));
}
