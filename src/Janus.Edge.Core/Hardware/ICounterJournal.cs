using Janus.Domain.Sales;

namespace Janus.Edge.Hardware;

/// <summary>
/// Journal local signé du guichet (ADR-010 §6.3, décisions H2 et H5) : chaque vente y est inscrite, signée et chaînée,
/// <b>avant</b> l'écriture de la carte, puis confirmée. Il porte la file d'envoi vers la plateforme.
/// Implémentation : en mémoire (lot 7.2b) ; SQLite viendra avec la suite du lot 6C (décision H6).
/// </summary>
/// <remarks>
/// Une seule vente peut être en attente à la fois : le guichet sert un client à la fois, et la suivante ne peut ni chaîner
/// une vente non confirmée ni réutiliser son numéro avant qu'elle soit tranchée. Seules les ventes confirmées sont
/// chaînées et envoyées ; une vente abandonnée n'a jamais quitté le guichet, son numéro est réutilisé.
/// </remarks>
public interface ICounterJournal
{
    /// <summary>Position de la chaîne avant la première entrée de ce journal (vente 0 et empreinte de départ par défaut).</summary>
    CounterChainPosition Origin { get; }

    /// <summary>Entrées, par séquence croissante.</summary>
    IReadOnlyList<CounterJournalEntry> Entries { get; }

    /// <summary>Inscrit une vente en attente ; retourne sa séquence.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible : rien n'est inscrit.</exception>
    /// <exception cref="InvalidOperationException">Une vente est déjà en attente.</exception>
    long AddPending(CounterJournalEntry entry);

    /// <summary>Confirme une vente en attente.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    void Confirm(long sequence);

    /// <summary>Abandonne une vente en attente (jamais envoyée ; son numéro sera réutilisé).</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    void Abandon(long sequence, string reason);

    /// <summary>Enregistre la réponse de la plateforme pour une vente confirmée.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    void RecordUpload(long sequence, CounterUploadStatus status, string result, string? reason);
}

/// <summary>Position de la chaîne des ventes : numéro et empreinte de la dernière vente confirmée.</summary>
/// <param name="SaleNumber">Numéro de la dernière vente (0 : aucune).</param>
/// <param name="LineHash">Empreinte de sa ligne (<see cref="SaleJournalFormat.GenesisHash"/> : aucune).</param>
public sealed record CounterChainPosition(long SaleNumber, string LineHash)
{
    /// <summary>Début d'un journal : aucune vente.</summary>
    public static CounterChainPosition Genesis { get; } = new(0, SaleJournalFormat.GenesisHash);
}

/// <summary>État d'une vente dans le journal du guichet.</summary>
public enum CounterJournalStatus
{
    /// <summary>Inscrite et signée, carte pas encore écrite (ou réponse de la carte perdue).</summary>
    Pending,
    /// <summary>Carte écrite (ou vente sans écriture) : la vente est chaînée et sera envoyée.</summary>
    Confirmed,
    /// <summary>Carte non écrite, vente abandonnée : jamais envoyée, numéro réutilisé.</summary>
    Abandoned
}

/// <summary>État d'envoi d'une vente confirmée.</summary>
public enum CounterUploadStatus
{
    /// <summary>Pas encore acceptée par la plateforme.</summary>
    NotSent,
    /// <summary>Acceptée : enregistrée, avec anomalie, ou déjà reçue.</summary>
    Accepted,
    /// <summary>Refusée ou en conflit : la file s'arrête jusqu'à l'intervention d'un administrateur.</summary>
    Stopped
}

/// <summary>Une vente du journal du guichet.</summary>
public sealed record CounterJournalEntry
{
    /// <summary>Séquence locale, attribuée par le journal (distincte du numéro de vente, réutilisable après un abandon).</summary>
    public long Sequence { get; init; }
    /// <summary>Vente signée.</summary>
    public required SaleJournalLine Line { get; init; }
    /// <summary>Ligne canonique.</summary>
    public required string Canonical { get; init; }
    /// <summary>Empreinte de la ligne.</summary>
    public required string LineHash { get; init; }
    /// <summary>Signature du guichet.</summary>
    public required string Signature { get; init; }
    /// <summary>État dans le journal.</summary>
    public CounterJournalStatus Status { get; init; }
    /// <summary>Fichier 01 à écrire (renouvellement de profil), conservé pour rejouer la même écriture.</summary>
    public CardEnvironmentFile? WrittenEnvironment { get; init; }
    /// <summary>Abonnement à écrire, conservé pour rejouer la même écriture.</summary>
    public CardContractFile? WrittenContract { get; init; }
    /// <summary>Motif d'abandon.</summary>
    public string? AbandonReason { get; init; }
    /// <summary>État d'envoi.</summary>
    public CounterUploadStatus Upload { get; init; }
    /// <summary>Résultat renvoyé par la plateforme.</summary>
    public string? UploadResult { get; init; }
    /// <summary>Motif renvoyé par la plateforme pour un refus.</summary>
    public string? UploadReason { get; init; }
}

/// <summary>Lecture du journal du guichet.</summary>
public static class CounterJournalExtensions
{
    /// <summary>Position de la dernière vente confirmée, ou l'origine du journal.</summary>
    public static CounterChainPosition LastConfirmed(this ICounterJournal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        var last = journal.Entries.LastOrDefault(e => e.Status == CounterJournalStatus.Confirmed);
        return last is null ? journal.Origin : new CounterChainPosition(last.Line.SaleNumber, last.LineHash);
    }

    /// <summary>Vente en attente, ou null.</summary>
    public static CounterJournalEntry? PendingEntry(this ICounterJournal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        return journal.Entries.SingleOrDefault(e => e.Status == CounterJournalStatus.Pending);
    }
}
