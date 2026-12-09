namespace Janus.Domain.Subscriptions;

/// <summary>Durées d'abonnement vendues, en journées de service (ADR-010 §2.2).</summary>
public static class SubscriptionDurations
{
    /// <summary>Durées autorisées : 7, 30, 182 et 365 journées.</summary>
    public static IReadOnlyList<int> All { get; } = [7, 30, 182, 365];

    /// <summary>La durée fait-elle partie des durées vendues ?</summary>
    public static bool IsAllowed(int days) => All.Contains(days);
}

/// <summary>Motifs de refus du calcul d'une période d'abonnement (contrat figé par test).</summary>
public static class SubscriptionTermRefusals
{
    /// <summary>Durée hors de 7, 30, 182 et 365 journées.</summary>
    public const string DurationNotAllowed = "DURATION_NOT_ALLOWED";
    /// <summary>Début choisi avant la journée de la vente.</summary>
    public const string StartBeforeSaleDay = "START_BEFORE_SALE_DAY";
    /// <summary>Profil déjà expiré à la première journée de l'abonnement.</summary>
    public const string ProfileExpiredAtStart = "PROFILE_EXPIRED_AT_START";
}

/// <summary>Période calculée d'un abonnement, ou motif de refus de la vente.</summary>
public sealed record SubscriptionTermResult
{
    private SubscriptionTermResult(DateOnly? first, DateOnly? last, bool truncated, string? refusal)
    {
        FirstServiceDay = first;
        LastServiceDay = last;
        TruncatedByProfile = truncated;
        Refusal = refusal;
    }

    /// <summary>Première journée couverte, si la vente est possible.</summary>
    public DateOnly? FirstServiceDay { get; }
    /// <summary>Dernière journée couverte, si la vente est possible : c'est la date de fin réelle à afficher avant le paiement.</summary>
    public DateOnly? LastServiceDay { get; }
    /// <summary>La fin a-t-elle été ramenée à la fin du profil ? (Le prix reste le plein tarif.)</summary>
    public bool TruncatedByProfile { get; }
    /// <summary>Motif de refus (<see cref="SubscriptionTermRefusals"/>), ou null.</summary>
    public string? Refusal { get; }
    /// <summary>La vente est-elle possible ?</summary>
    public bool IsAllowed => Refusal is null;

    internal static SubscriptionTermResult Allowed(DateOnly first, DateOnly last, bool truncated) => new(first, last, truncated, null);

    internal static SubscriptionTermResult Refused(string refusal) => new(null, null, truncated: false, refusal);
}

/// <summary>
/// Période d'un abonnement à la vente (ADR-010 §2.2 et §2.5) : N journées à partir de la première, jamais au-delà
/// du profil. Utilisée par le guichet (lot 7.2) pour écrire le contrat et afficher la fin réelle avant le paiement.
/// </summary>
public static class SubscriptionTerm
{
    /// <summary>Calcule la période d'un abonnement.</summary>
    /// <param name="saleServiceDay">Journée de service de la vente.</param>
    /// <param name="firstServiceDay">Première journée choisie au guichet, au plus tôt celle de la vente.</param>
    /// <param name="durationDays">Durée vendue.</param>
    /// <param name="profile">Profil du porteur au moment de la vente.</param>
    public static SubscriptionTermResult Compute(DateOnly saleServiceDay, DateOnly firstServiceDay, int durationDays, CardProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!SubscriptionDurations.IsAllowed(durationDays))
            return SubscriptionTermResult.Refused(SubscriptionTermRefusals.DurationNotAllowed);
        if (firstServiceDay < saleServiceDay)
            return SubscriptionTermResult.Refused(SubscriptionTermRefusals.StartBeforeSaleDay);
        if (!profile.IsValidOn(firstServiceDay))
            return SubscriptionTermResult.Refused(SubscriptionTermRefusals.ProfileExpiredAtStart);

        var last = firstServiceDay.AddDays(durationDays - 1);
        if (profile.LastServiceDay is { } profileLast && profileLast < last)
            return SubscriptionTermResult.Allowed(firstServiceDay, profileLast, truncated: true);
        return SubscriptionTermResult.Allowed(firstServiceDay, last, truncated: false);
    }
}
