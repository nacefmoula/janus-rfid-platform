using Janus.Domain.Network;

namespace Janus.Domain.Catalog;

/// <summary>
/// Grille de prix d'une organisation (ADR-010 §2.2 et §2.7, lot 7.1b) : un prix en millimes pour chaque couple produit et
/// profil vendu, et les frais de nouvelle carte. Publiée en une fois, versionnée, jamais modifiée (table en ajout seul) ;
/// elle prend effet au plus tôt le lendemain, donc jamais sur une journée commencée.
/// </summary>
public sealed class PriceGrid : IDatedVersion
{
    /// <summary>Identifiant technique.</summary>
    public int Id { get; set; }
    /// <summary>Organisation propriétaire.</summary>
    public int OrganizationId { get; set; }
    /// <inheritdoc />
    public int Version { get; set; }
    /// <inheritdoc />
    public DateOnly EffectiveFrom { get; set; }
    /// <summary>Frais fixes de nouvelle carte, en millimes (enregistrés comme une vente au lot 7.2).</summary>
    public int NewCardFeeMillimes { get; set; }
    /// <summary>Motif obligatoire.</summary>
    public required string Reason { get; set; }
    /// <summary>Acteur authentifié.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Prix de la grille.</summary>
    public ICollection<PriceGridEntry> Entries { get; } = new List<PriceGridEntry>();
}

/// <summary>Prix d'un produit pour un profil dans une grille.</summary>
public sealed class PriceGridEntry
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation propriétaire (celle de la grille).</summary>
    public int OrganizationId { get; set; }
    /// <summary>Grille.</summary>
    public int PriceGridId { get; set; }
    /// <summary>Produit.</summary>
    public int ProductId { get; set; }
    /// <summary>Profil.</summary>
    public int ProfileId { get; set; }
    /// <summary>Prix en millimes, de 0 à <see cref="PriceGridRules.MaxAmountMillimes"/> ; 0 pour un profil à gratuité.</summary>
    public int PriceMillimes { get; set; }
}

/// <summary>Prix proposé dans une publication de grille, avant validation.</summary>
/// <param name="ProductCode">Code du produit.</param>
/// <param name="ProfileCode">Code du profil.</param>
/// <param name="PriceMillimes">Prix en millimes.</param>
public sealed record PriceDraft(string? ProductCode, string? ProfileCode, int? PriceMillimes);

/// <summary>Profil vu par la règle des grilles : identifiant, nature, et statut de sa version en vigueur à la date d'effet de la grille.</summary>
/// <param name="Id">Identifiant du profil.</param>
/// <param name="Nature">Nature (voir <see cref="ProfileNatures"/>).</param>
/// <param name="StatusOnEffectiveDay">Statut en vigueur à la date d'effet de la grille ; null si le profil n'est pas encore en vigueur.</param>
public sealed record GridProfile(int Id, string Nature, string? StatusOnEffectiveDay);

/// <summary>Grille validée.</summary>
public sealed record ValidPriceGrid(DateOnly EffectiveFrom, int NewCardFeeMillimes, IReadOnlyList<(int ProductId, int ProfileId, int PriceMillimes)> Prices);

/// <summary>Règles de publication d'une grille de prix (lot 7.1b).</summary>
public static class PriceGridRules
{
    /// <summary>
    /// Plafond de contrôle d'un prix ou des frais de carte : 1 000 TND (1 000 000 millimes). Un abonnement annuel coûte
    /// quelques centaines de dinars ; au-delà, c'est presque toujours une faute de frappe.
    /// </summary>
    public const int MaxAmountMillimes = 1_000_000;

    /// <summary>Nombre maximal de prix dans une grille.</summary>
    public const int MaxEntries = 2_000;

    /// <summary>
    /// Valide une grille complète. Chaque couple produit et profil apparaît au plus une fois ; le produit existe ; le profil
    /// est actif à la date d'effet ; un prix va de 0 à <see cref="MaxAmountMillimes"/> et vaut 0 pour un profil à gratuité ;
    /// les frais de nouvelle carte vont de 0 à <see cref="MaxAmountMillimes"/>. Un couple absent n'est pas vendu.
    /// </summary>
    /// <param name="effectiveFrom">Première journée de service de la grille.</param>
    /// <param name="newCardFeeMillimes">Frais de nouvelle carte.</param>
    /// <param name="prices">Prix de la grille.</param>
    /// <param name="today">Journée de service en cours.</param>
    /// <param name="products">Produits de l'organisation (identifiant par code).</param>
    /// <param name="profiles">Profils de l'organisation, par code.</param>
    public static (ValidPriceGrid? Grid, NetworkRefusal? Refusal) Validate(
        DateOnly? effectiveFrom, int? newCardFeeMillimes, IReadOnlyList<PriceDraft>? prices, DateOnly today,
        IReadOnlyDictionary<string, int> products, IReadOnlyDictionary<string, GridProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(products);
        ArgumentNullException.ThrowIfNull(profiles);
        if (effectiveFrom is not { } day)
            return Refuse("invalid_effective_from", "effectiveFrom (yyyy-MM-dd service day) is required.");
        if (!ReferentialChangeWindow.IsOpen(day, today))
            return Refuse("effective_from_too_early", "A price grid takes effect at the earliest on the next service day.");
        if (newCardFeeMillimes is not { } fee || fee < 0 || fee > MaxAmountMillimes)
            return Refuse("invalid_card_fee", $"newCardFeeMillimes must be between 0 and {MaxAmountMillimes} millimes.");
        if (prices is null || prices.Count == 0 || prices.Count > MaxEntries)
            return Refuse("invalid_prices", $"A price grid lists 1 to {MaxEntries} prices.");

        var valid = new List<(int, int, int)>(prices.Count);
        var seen = new HashSet<(int, int)>();
        foreach (var price in prices)
        {
            var productCode = NetworkCodes.Normalize(price?.ProductCode);
            if (!NetworkCodes.IsValid(productCode) || !products.TryGetValue(productCode!, out var productId))
                return Refuse("product_not_found", $"Product '{productCode}' does not exist in the organization.");
            var profileCode = NetworkCodes.Normalize(price!.ProfileCode);
            if (!NetworkCodes.IsValid(profileCode) || !profiles.TryGetValue(profileCode!, out var profile))
                return Refuse("profile_not_found", $"Profile '{profileCode}' does not exist in the organization.");
            if (profile.StatusOnEffectiveDay != ProfileStatuses.Active)
                return Refuse("profile_not_active", $"Profile '{profileCode}' is not active on the effective day of the grid.");
            if (price.PriceMillimes is not { } amount || amount < 0 || amount > MaxAmountMillimes)
                return Refuse("invalid_price", $"The price of '{productCode}' for '{profileCode}' must be between 0 and {MaxAmountMillimes} millimes.");
            if (profile.Nature == ProfileNatures.Free && amount != 0)
                return Refuse("free_profile_price", $"Profile '{profileCode}' is a free profile: its price must be 0.");
            if (!seen.Add((productId, profile.Id)))
                return Refuse("duplicate_price", $"The pair '{productCode}' / '{profileCode}' appears twice.");
            valid.Add((productId, profile.Id, amount));
        }
        return (new ValidPriceGrid(day, fee, valid), null);
    }

    private static (ValidPriceGrid?, NetworkRefusal?) Refuse(string code, string message) => (null, new NetworkRefusal(code, message));
}
