namespace Janus.Domain.Offline;

/// <summary>Issue de la lecture et de l'authentification de la carte par le module de sécurité (étape 1).</summary>
public enum CardAuthenticationStatus
{
    /// <summary>Authentification AES réussie : la carte est authentique et son image est lisible.</summary>
    Authenticated = 0,
    /// <summary>Authentification refusée (clé inconnue, carte clonée, carte d'une autre application).</summary>
    Failed = 1,
    /// <summary>Module de sécurité (SAM) absent ou en panne : incident d'exploitation, pas de fraude.</summary>
    SecureModuleUnavailable = 2
}

/// <summary>
/// Carte présentée à la borne : statut d'authentification et, si elle est authentifiée, son image
/// et son compteur de transactions.
/// </summary>
public sealed record CardReadResult
{
    private CardReadResult(CardAuthenticationStatus status, CardImage? card, long? transactionCounter)
    {
        Status = status;
        Card = card;
        TransactionCounter = transactionCounter;
    }

    /// <summary>Statut de l'authentification.</summary>
    public CardAuthenticationStatus Status { get; }
    /// <summary>Image de la carte, présente seulement si elle est authentifiée.</summary>
    public CardImage? Card { get; }
    /// <summary>
    /// Compteur de transactions lu sur la carte (fichier 06), présent seulement si elle est authentifiée.
    /// Une vraie carte ne le fait jamais reculer.
    /// </summary>
    public long? TransactionCounter { get; }

    /// <summary>Carte authentifiée et lue.</summary>
    /// <param name="card">Image de la carte.</param>
    /// <param name="transactionCounter">Compteur de transactions lu sur la carte, positif ou nul.</param>
    public static CardReadResult Authenticated(CardImage card, long transactionCounter)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentOutOfRangeException.ThrowIfNegative(transactionCounter);
        return new CardReadResult(CardAuthenticationStatus.Authenticated, card, transactionCounter);
    }

    /// <summary>Carte dont l'authentification a échoué.</summary>
    public static CardReadResult AuthenticationFailed() => new(CardAuthenticationStatus.Failed, null, null);

    /// <summary>Module de sécurité indisponible.</summary>
    public static CardReadResult SecureModuleUnavailable() => new(CardAuthenticationStatus.SecureModuleUnavailable, null, null);
}
