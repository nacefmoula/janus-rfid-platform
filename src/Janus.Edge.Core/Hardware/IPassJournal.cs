using Janus.Domain.Subscriptions;

namespace Janus.Edge.Hardware;

/// <summary>Lecteur de codes QR, au port série ou simulé (ADR-022). Jamais un lecteur qui tape comme un clavier.</summary>
public interface ICodeReader
{
    /// <summary>Texte du code présent devant le lecteur, ou null.</summary>
    /// <exception cref="CodeReaderUnavailableException">Lecteur débranché ou muet.</exception>
    string? ReadCode();
}

/// <summary>Le lecteur de codes ne répond pas.</summary>
public sealed class CodeReaderUnavailableException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public CodeReaderUnavailableException() : base("The code reader does not answer.") { }
    /// <summary>Crée l'exception avec un message.</summary>
    public CodeReaderUnavailableException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public CodeReaderUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Journal des titres numériques présentés à la borne (ADR-022). Chaque réponse y est écrite avant le feu, et y attend la réponse de la
/// plateforme. Il est séparé de celui des cartes : sa numérotation ne fait pas de trou dans la leur.
/// </summary>
public interface IPassJournal
{
    /// <summary>Inscrit une réponse. Rend son numéro.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    long Append(PassJournalEntry entry);

    /// <summary>Ce titre a-t-il été accepté ici entre ces deux instants, bornes comprises ?</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    bool AcceptedBetween(long passId, DateTimeOffset from, DateTimeOffset to);

    /// <summary>Nombre de réponses que la plateforme n'a pas encore reçues.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    int UnsentCount { get; }

    /// <summary>Réponses que la plateforme n'a pas encore reçues, de la plus ancienne à la plus récente.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    IReadOnlyList<PassJournalEntry> Unsent(int max);

    /// <summary>Enregistre les réponses de la plateforme, toutes ou aucune.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    void RecordUploads(IReadOnlyCollection<EdgeJournalUpload> uploads);

    /// <summary>Efface ce que la plateforme a reçu et qui est plus ancien que <paramref name="before"/>.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    int PurgeSent(DateTimeOffset before);
}

/// <summary>
/// Réponse de la borne à un code. Le texte du code n'est jamais gardé : il porte un nom et une année de naissance, et un titre papier
/// recopié resterait valable.
/// </summary>
public sealed record PassJournalEntry
{
    /// <summary>Numéro, attribué par le journal.</summary>
    public long Sequence { get; init; }
    /// <summary>Identifiant d'idempotence.</summary>
    public required Guid EventId { get; init; }
    /// <summary>Heure de la borne.</summary>
    public required DateTimeOffset OccurredAt { get; init; }
    /// <summary>Titre authentique ; null si le code était illisible ou fabriqué.</summary>
    public long? PassId { get; init; }
    /// <summary>Support authentique.</summary>
    public string? CredentialCode { get; init; }
    /// <summary>Feu vert.</summary>
    public required bool Accepted { get; init; }
    /// <summary>Réponse (<c>PassPassageReasons</c>).</summary>
    public required string Reason { get; init; }
    /// <summary>Ligne.</summary>
    public required string LineId { get; init; }
    /// <summary>Section de montée.</summary>
    public required string SectionId { get; init; }
    /// <summary>Origine de la section.</summary>
    public SectionSource SectionSource { get; init; }
    /// <summary>Version des listes.</summary>
    public long ListVersion { get; init; }
    /// <summary>Les listes avaient plus de 24 heures.</summary>
    public bool ListsStale { get; init; }
}
