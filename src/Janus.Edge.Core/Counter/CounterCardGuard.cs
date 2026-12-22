using Janus.Domain.Cards;

namespace Janus.Edge.Counter;

/// <summary>Carte contrôlée avant une vente.</summary>
/// <param name="State">État (<see cref="CardBlockStates"/>) ; null si la plateforme ne connaît pas la carte ou n'a pas répondu.</param>
/// <param name="Checked">La plateforme a-t-elle répondu ? Faux hors réseau : l'état n'est pas connu.</param>
/// <param name="ReplacementOf">Carte perdue ou volée que cette carte remplace, d'après la plateforme ou le journal du guichet ; sinon null.</param>
/// <param name="ReplacementIncomplete">Remplacement à terminer avant de vendre un abonnement (guichet guidé 1b-2).</param>
public sealed record CounterCardCheck(string? State, bool Checked, string? ReplacementOf = null, bool ReplacementIncomplete = false);

/// <summary>
/// Contrôle de la carte avant une vente (guichet guidé, 1b-1 et 1b-2). En ligne, le guichet lit la carte à la plateforme et
/// refuse, avant toute écriture, une vente sur une carte bloquée et un abonnement sur une carte de remplacement pas terminée.
/// Hors réseau, il ne connaît pas l'état de la carte : il vend, et la plateforme relèvera <c>SALE_CARD_BLOCKED</c> à la
/// réception si la carte était déjà bloquée. Il refuse seulement l'abonnement sur une carte de remplacement émise ici et
/// arrêtée avant ses frais, la dernière étape.
/// </summary>
public static class CounterCardGuard
{
    /// <summary>Contrôle la carte ; hors réseau, rend un état inconnu au lieu d'échouer.</summary>
    /// <param name="platform">Plateforme.</param>
    /// <param name="counter">Logiciel du guichet, pour ce que son journal sait et que la plateforme n'a pas encore reçu.</param>
    /// <param name="cardUid">Carte présentée.</param>
    /// <param name="cancellationToken">Annulation.</param>
    public static async Task<CounterCardCheck> CheckAsync(ICounterPlatform platform, CounterSaleService counter, string cardUid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(counter);
        var lost = counter.ReplacedCardOf(cardUid);
        try
        {
            var status = await platform.GetCardStatusAsync(cardUid, cancellationToken).ConfigureAwait(false);
            lost ??= status?.ReplacementOf;
            var plan = lost is null ? null : await platform.GetReplacementPlanAsync(lost, cancellationToken).ConfigureAwait(false);
            return new CounterCardCheck(status?.State, true, lost, plan is not null && counter.IsReplacementIncomplete(plan, cardUid));
        }
        catch (CounterPlatformUnavailableException)
        {
            return new CounterCardCheck(null, false, lost, lost is not null && !counter.HasChargedNewCardFee(lost));
        }
    }

    /// <summary>Refus d'un renouvellement de profil, ou null s'il est permis (carte utilisable, inconnue ou état non lu).</summary>
    public static string? RenewalRefusal(CounterCardCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return check.State switch
        {
            CardBlockStates.Lost or CardBlockStates.Stolen => CounterRefusals.CardDeclaredLost,
            CardBlockStates.Blocked => CounterRefusals.CardBlocked,
            _ => null,
        };
    }

    /// <summary>
    /// Refus d'un abonnement, ou null s'il est permis. Il prendrait l'emplacement d'un abonnement encore dû : le remplacement
    /// se termine d'abord.
    /// </summary>
    public static string? SubscriptionRefusal(CounterCardCheck check) =>
        RenewalRefusal(check) ?? (check.ReplacementIncomplete ? CounterRefusals.ReplacementIncomplete : null);
}
