namespace Janus.Domain.Offline;

/// <summary>Comparaison du compteur de transactions lu sur une carte avec le dernier compteur connu.</summary>
public enum CardCounterCheck
{
    /// <summary>Aucun compteur connu pour cette carte : rien à comparer.</summary>
    FirstSeen = 0,
    /// <summary>Compteur égal ou supérieur au dernier connu (d'autres bornes ont pu écrire entre-temps).</summary>
    InOrder = 1,
    /// <summary>Compteur inférieur au dernier connu : la carte a été remise à un état antérieur.</summary>
    Rewound = 2
}

/// <summary>
/// Compteur de transactions de la carte (ADR-009 §5, <c>CARD_COUNTER_REWIND</c>). Une carte DESFire
/// n'en fait jamais reculer le compteur : un compteur plus bas que le dernier vu révèle une copie de la
/// carte restaurée à un état antérieur.
/// </summary>
/// <remarks>
/// Le SAM seul ne peut pas le voir : le sceau d'une copie restaurée est authentique. Il faut le comparer
/// au dernier compteur connu, gardé par la borne (pour les cartes qu'elle a vues) ou par la plateforme
/// (pour toutes les bornes). La même comparaison sert aux deux.
/// </remarks>
public static class CardCounterPolicy
{
    /// <summary>Compare le compteur lu au dernier compteur connu.</summary>
    /// <param name="observedCounter">Compteur lu sur la carte, positif ou nul.</param>
    /// <param name="lastKnownCounter">Dernier compteur connu, ou null si la carte n'a jamais été vue.</param>
    public static CardCounterCheck Compare(long observedCounter, long? lastKnownCounter)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(observedCounter);
        if (lastKnownCounter is not { } lastKnown)
            return CardCounterCheck.FirstSeen;
        ArgumentOutOfRangeException.ThrowIfNegative(lastKnown, nameof(lastKnownCounter));
        return observedCounter < lastKnown ? CardCounterCheck.Rewound : CardCounterCheck.InOrder;
    }

    /// <summary>
    /// Nouveau dernier compteur connu après une observation : le plus grand des deux. Il ne recule jamais,
    /// même quand la carte observée a reculé.
    /// </summary>
    public static long Advance(long? lastKnownCounter, long observedCounter)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(observedCounter);
        return lastKnownCounter is { } lastKnown ? Math.Max(lastKnown, observedCounter) : observedCounter;
    }
}
