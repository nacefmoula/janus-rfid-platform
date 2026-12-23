using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;

namespace Janus.Edge.Hardware;

/// <summary>
/// Journal local de la borne (DT §9.3) : chaque décision y est écrite avant le signal, et chaque
/// écriture carte y est inscrite « en cours » avant la validation de la carte, puis confirmée.
/// Il porte aussi la file d'envoi : un passage terminé y attend la réponse de la plateforme.
/// Implémentations : en mémoire (essais), et SQLite dans <c>Janus.Edge.Storage</c> (lot 6C), qui survit à une coupure de courant.
/// </summary>
/// <remarks>
/// Un événement resté « en cours » (courant coupé entre l'écriture de la carte et sa confirmation) n'est jamais envoyé : la borne
/// ne sait pas si la carte a été écrite. Il reste au journal ; la plateforme voit le trou de séquence (<c>TERMINAL_SEQUENCE_GAP</c>).
/// </remarks>
public interface IEventJournal
{
    /// <summary>Inscrit un événement définitif (aucune écriture carte). Retourne sa séquence.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    long Append(EdgeJournalEntry entry);

    /// <summary>Inscrit un événement « en cours », avant la validation de la carte. Retourne sa séquence.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible : la carte ne doit pas être écrite.</exception>
    long Begin(EdgeJournalEntry entry);

    /// <summary>Confirme un événement en cours avec la preuve de la carte.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    void Confirm(long sequence, CardTransactionProof proof);

    /// <summary>Marque un événement en cours comme abandonné : la carte n'a pas été écrite.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    void Abort(long sequence, string reason);

    /// <summary>Nombre d'événements terminés qui attendent encore la réponse de la plateforme.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    int UnsentCount { get; }

    /// <summary>Événements terminés qui attendent encore la réponse de la plateforme, du plus ancien au plus récent.</summary>
    /// <param name="max">Nombre maximal d'événements rendus.</param>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    IReadOnlyList<EdgeJournalEntry> Unsent(int max);

    /// <summary>Enregistre les réponses de la plateforme, toutes ou aucune : ces événements ne seront plus envoyés.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible : les événements repartiront, la plateforme reconnaît un doublon.</exception>
    void RecordUploads(IReadOnlyCollection<EdgeJournalUpload> uploads);

    /// <summary>Efface les événements reçus par la plateforme et plus anciens que <paramref name="before"/>. Un événement non reçu n'est jamais effacé.</summary>
    /// <returns>Nombre d'événements effacés.</returns>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    int PurgeSent(DateTimeOffset before);
}

/// <summary>Réponse de la plateforme pour un événement du journal.</summary>
/// <param name="Sequence">Séquence de l'événement.</param>
/// <param name="Result">RECORDED, DUPLICATE, CONFLICT, ANOMALY ou INVALID.</param>
public sealed record EdgeJournalUpload(long Sequence, string Result);

/// <summary>Type d'un événement du journal.</summary>
public enum EdgeJournalEventType
{
    /// <summary>Passage, accepté ou refusé.</summary>
    Validation = 0,
    /// <summary>Écriture carte abandonnée (carte retirée) : la carte n'a pas changé.</summary>
    CardWriteAborted = 2
}

/// <summary>État d'un événement du journal.</summary>
public enum EdgeJournalStatus
{
    /// <summary>Définitif, sans écriture carte.</summary>
    Final = 0,
    /// <summary>Écriture carte en cours : inscrit avant la validation de la carte.</summary>
    InProgress = 1,
    /// <summary>Écriture carte validée, preuve jointe.</summary>
    Confirmed = 2,
    /// <summary>Écriture carte abandonnée : la carte n'a pas changé.</summary>
    Aborted = 3
}

/// <summary>
/// Événement du journal, futur élément d'un lot remonté à la plateforme (ADR-009 §4.1, contrat v2 de l'ADR-010 §7.1) :
/// aucun montant, aucun solde.
/// La séquence est attribuée par le journal.
/// </summary>
public sealed record EdgeJournalEntry
{
    /// <summary>Séquence monotone du calculateur, attribuée par le journal.</summary>
    public long Sequence { get; init; }
    /// <summary>Identifiant d'idempotence de l'événement vers la plateforme.</summary>
    public required Guid EventId { get; init; }
    /// <summary>Type d'événement.</summary>
    public required EdgeJournalEventType EventType { get; init; }
    /// <summary>État.</summary>
    public required EdgeJournalStatus Status { get; init; }
    /// <summary>Heure du passage selon le véhicule.</summary>
    public required DateTimeOffset OccurredAt { get; init; }
    /// <summary>Équipement.</summary>
    public required string EquipmentId { get; init; }
    /// <summary>UID de la carte (connu dès l'anticollision).</summary>
    public required string CardUid { get; init; }
    /// <summary>Décision.</summary>
    public required ValidationDecision Decision { get; init; }
    /// <summary>Raison de la décision.</summary>
    public required string Reason { get; init; }
    /// <summary>Usage : abonnement si accepté, aucun sinon.</summary>
    public required PassageUsage Usage { get; init; }
    /// <summary>Emplacement de l'abonnement utilisé (accepté seulement).</summary>
    public int? ContractIndex { get; init; }
    /// <summary>Vente de l'abonnement utilisé (accepté seulement).</summary>
    public SaleReference? ContractSale { get; init; }
    /// <summary>Journée de service du passage, calculée par la borne.</summary>
    public required DateOnly ServiceDay { get; init; }
    /// <summary>
    /// Compteur de transactions lu sur la carte avant toute écriture ; null si la carte n'a pas pu être lue.
    /// La plateforme rapproche les passages d'une carte dans l'ordre de ce compteur.
    /// </summary>
    public long? CardTransactionCounter { get; init; }
    /// <summary>Dernier compteur connu de la borne pour cette carte au moment du passage ; null si elle ne l'avait jamais vue.</summary>
    public long? LastKnownCardCounter { get; init; }
    /// <summary>Marqueurs remontés (listes périmées, section par défaut, compteur qui recule, données invalides).</summary>
    public SubscriptionPassageMarkers Markers { get; init; }
    /// <summary>Version des listes appliquées.</summary>
    public long ListVersion { get; init; }
    /// <summary>Ligne de montée.</summary>
    public required string LineId { get; init; }
    /// <summary>Section de montée.</summary>
    public required string SectionId { get; init; }
    /// <summary>Origine de la section.</summary>
    public SectionSource SectionSource { get; init; }
    /// <summary>Preuve de la carte, une fois l'écriture confirmée.</summary>
    public CardTransactionProof? Proof { get; init; }
    /// <summary>Raison de l'abandon de l'écriture carte.</summary>
    public string? AbortReason { get; init; }
    /// <summary>Réponse de la plateforme ; null tant qu'elle n'a pas répondu.</summary>
    public string? UploadResult { get; init; }
}

/// <summary>Mémoire de la borne indisponible (disque plein, fichier abîmé ou déjà ouvert…).</summary>
public sealed class JournalUnavailableException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public JournalUnavailableException() : base("The local event journal is unavailable.") { }
    /// <summary>Crée l'exception avec un message.</summary>
    public JournalUnavailableException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public JournalUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}
