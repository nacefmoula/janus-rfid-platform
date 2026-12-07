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

/// <summary>Carte présentée à la borne : statut d'authentification et, si elle est authentifiée, son image.</summary>
public sealed record CardReadResult
{
    private CardReadResult(CardAuthenticationStatus status, CardImage? card)
    {
        Status = status;
        Card = card;
    }

    /// <summary>Statut de l'authentification.</summary>
    public CardAuthenticationStatus Status { get; }
    /// <summary>Image de la carte, présente seulement si elle est authentifiée.</summary>
    public CardImage? Card { get; }

    /// <summary>Carte authentifiée et lue.</summary>
    public static CardReadResult Authenticated(CardImage card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return new CardReadResult(CardAuthenticationStatus.Authenticated, card);
    }

    /// <summary>Carte dont l'authentification a échoué.</summary>
    public static CardReadResult AuthenticationFailed() => new(CardAuthenticationStatus.Failed, null);

    /// <summary>Module de sécurité indisponible.</summary>
    public static CardReadResult SecureModuleUnavailable() => new(CardAuthenticationStatus.SecureModuleUnavailable, null);
}
