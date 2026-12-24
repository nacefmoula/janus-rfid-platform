namespace Janus.Edge.Hardware;

/// <summary>
/// Champ d'un lecteur sans contact : dit seulement quelle carte est posée, sans l'authentifier. Un UID se copie : à lui seul, il ne
/// prouve rien et n'ouvre jamais le passage.
/// </summary>
public interface ICardField
{
    /// <summary>UID de la carte posée (hexadécimal, majuscules), ou null si le champ est vide.</summary>
    /// <exception cref="CardReaderUnavailableException">Lecteur débranché ou muet.</exception>
    /// <exception cref="CardUnreadableException">Une carte est posée mais ne donne pas son numéro ; dit une fois par présentation.</exception>
    string? ReadUid();
}

/// <summary>Carte posée, mais illisible malgré plusieurs essais : abîmée, d'un autre type, ou plusieurs cartes ensemble.</summary>
public sealed class CardUnreadableException : CardOperationException
{
    /// <summary>Crée l'exception.</summary>
    public CardUnreadableException() : base("The card on the reader does not give its number.") { }
    /// <summary>Crée l'exception avec un message.</summary>
    public CardUnreadableException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public CardUnreadableException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>Le lecteur de cartes ne répond pas.</summary>
public sealed class CardReaderUnavailableException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public CardReaderUnavailableException() : base("The card reader is unavailable.") { }
    /// <summary>Crée l'exception avec un message.</summary>
    public CardReaderUnavailableException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public CardReaderUnavailableException(string message, Exception innerException) : base(message, innerException) { }

    /// <summary>Lecteurs branchés quand aucun ne convient ; null si le service lui-même ne répond pas.</summary>
    public IReadOnlyList<string>? Connected { get; init; }
    /// <summary>Nom demandé, qu'aucun lecteur branché ne porte.</summary>
    public string? Wanted { get; init; }
}
