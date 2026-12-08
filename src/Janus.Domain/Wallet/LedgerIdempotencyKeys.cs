namespace Janus.Domain.Wallet;

/// <summary>
/// Construction des clés d'idempotence du journal comptable (unicité garantie par IX_WalletLedgerEntries_IdempotencyKey).
/// ATTENTION : le format est contractuel ; le modifier permettrait de rejouer deux fois un même mouvement.
/// </summary>
public static class LedgerIdempotencyKeys
{
    /// <summary>Débit d'une validation : un seul débit par (terminal, événement).</summary>
    public static string FareDebit(string terminalId, Guid eventId) => $"fare:{terminalId}:{eventId:N}";

    /// <summary>Crédit administratif : un seul crédit par operationId client.</summary>
    public static string AdminCredit(Guid operationId) => $"credit:{operationId:N}";

    /// <summary>Ouverture ou ajustement administratif absolu : identifiant unique par écriture.</summary>
    public static string AdminSet(Guid writeId) => $"admin-set:{writeId:N}";

    /// <summary>Solde d'ouverture d'une carte de démonstration.</summary>
    public static string SeedOpening(string cardUid) => $"opening:seed:{cardUid}";

    // Règlement des passages remontés (lot 6A.2, décision S5) : une clé par écriture carte, identifiée par le
    // compteur de transactions de la carte. Un compteur n'est réglé qu'une fois (CARD_COUNTER_REWIND sinon).

    /// <summary>Crédit inscrit sur la carte par l'écriture de compteur <paramref name="counter"/>.</summary>
    public static string EdgeCredit(int cardId, long counter) => FormattableString.Invariant($"edge-credit:{cardId}:{counter}");
    /// <summary>Alignement du miroir sur le solde de la carte avant l'écriture de compteur <paramref name="counter"/>.</summary>
    public static string EdgeAdjust(int cardId, long counter) => FormattableString.Invariant($"edge-adjust:{cardId}:{counter}");
    /// <summary>Comblement du trou de compteurs <paramref name="fromCounter"/> à <paramref name="toCounter"/>, après le délai d'attente.</summary>
    public static string EdgeGap(int cardId, long fromCounter, long toCounter) => FormattableString.Invariant($"edge-gap:{cardId}:{fromCounter}-{toCounter}");
    /// <summary>Ajustement inverse d'un passage arrivé après le comblement de son trou (son effet était déjà dans le comblement).</summary>
    public static string EdgeLate(int cardId, long counter) => FormattableString.Invariant($"edge-late:{cardId}:{counter}");
}
