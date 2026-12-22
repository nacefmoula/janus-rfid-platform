using Janus.Domain.Cards;

namespace Janus.Edge.Counter;

/// <summary>État d'une carte lu avant une vente.</summary>
/// <param name="State">État (<see cref="CardBlockStates"/>) ; null si la plateforme ne connaît pas la carte ou n'a pas répondu.</param>
/// <param name="Checked">La plateforme a-t-elle répondu ? Faux hors réseau : l'état n'est pas connu.</param>
public sealed record CounterCardCheck(string? State, bool Checked);

/// <summary>
/// Contrôle de la carte avant une vente (guichet guidé 1b-1). En ligne, le guichet lit l'état de la carte à la plateforme et
/// refuse un abonnement ou un renouvellement sur une carte bloquée, avant toute écriture. Hors réseau, il ne peut pas savoir :
/// il vend, et la plateforme relèvera <c>SALE_CARD_BLOCKED</c> à la réception si la carte était déjà bloquée.
/// </summary>
public static class CounterCardGuard
{
    /// <summary>Lit l'état de la carte ; hors réseau, rend un état inconnu au lieu d'échouer.</summary>
    public static async Task<CounterCardCheck> CheckAsync(ICounterPlatform platform, string cardUid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(platform);
        try
        {
            return new CounterCardCheck(await platform.GetCardStateAsync(cardUid, cancellationToken).ConfigureAwait(false), true);
        }
        catch (CounterPlatformUnavailableException)
        {
            return new CounterCardCheck(null, false);
        }
    }

    /// <summary>Refus du guichet pour cet état, ou null si la vente est permise (carte utilisable, inconnue ou état non lu).</summary>
    public static string? RefusalFor(CounterCardCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return check.State switch
        {
            CardBlockStates.Lost or CardBlockStates.Stolen => CounterRefusals.CardDeclaredLost,
            CardBlockStates.Blocked => CounterRefusals.CardBlocked,
            _ => null,
        };
    }
}
