using Janus.Domain.Sales;
using Janus.Edge.Hardware;

namespace Janus.Edge.Counter;

/// <summary>Réponse de la plateforme pour une vente d'un lot.</summary>
/// <param name="SaleNumber">Numéro de vente.</param>
/// <param name="Result">Résultat (<see cref="SaleResults"/>).</param>
/// <param name="Anomalies">Anomalies levées.</param>
/// <param name="Reason">Motif d'un refus.</param>
public sealed record CounterSaleResult(long SaleNumber, string Result, IReadOnlyList<string> Anomalies, string? Reason);

/// <summary>Carte vue par la plateforme.</summary>
/// <param name="State">État maintenant (<see cref="Domain.Cards.CardBlockStates"/>).</param>
/// <param name="ReplacementOf">Carte perdue ou volée que cette carte remplace, d'après son émission reçue ; sinon null.</param>
public sealed record CounterCardStatus(string State, string? ReplacementOf = null);

/// <summary>
/// Plateforme vue par le guichet (G14, étendu par H11) : le catalogue en vigueur, la réception des lots de ventes et le
/// plan de reconstitution d'une carte déclarée perdue ou volée, rien d'autre.
/// </summary>
public interface ICounterPlatform
{
    /// <summary>Catalogue en vigueur à une journée de service (la journée courante si null).</summary>
    /// <exception cref="CounterPlatformUnavailableException">Réseau ou plateforme indisponible.</exception>
    Task<CounterCatalog> GetCatalogAsync(DateOnly? serviceDay, CancellationToken cancellationToken);

    /// <summary>Envoie un lot de ventes confirmées, dans l'ordre du journal.</summary>
    /// <exception cref="CounterPlatformUnavailableException">Réseau ou plateforme indisponible : rien n'est acquis.</exception>
    Task<IReadOnlyList<CounterSaleResult>> SendSalesAsync(Guid batchId, IReadOnlyList<CounterJournalEntry> sales, CancellationToken cancellationToken);

    /// <summary>
    /// Plan de reconstitution d'une carte déclarée perdue ou volée de l'organisation (lot 7.2b-2, H11) ; null si aucune
    /// carte de l'organisation n'est déclarée sous cet UID.
    /// </summary>
    /// <exception cref="CounterPlatformUnavailableException">Réseau ou plateforme indisponible : le remplacement attend le réseau.</exception>
    Task<CounterReplacementPlan?> GetReplacementPlanAsync(string cardUid, CancellationToken cancellationToken);

    /// <summary>
    /// Carte de l'organisation maintenant : son état et la carte qu'elle remplace (guichet guidé, 1b-1 et 1b-2) ; null si
    /// la plateforme ne connaît aucune carte de l'organisation sous cet UID (par exemple émise ici et pas encore envoyée).
    /// </summary>
    /// <exception cref="CounterPlatformUnavailableException">Réseau ou plateforme indisponible : l'état n'est pas connu.</exception>
    Task<CounterCardStatus?> GetCardStatusAsync(string cardUid, CancellationToken cancellationToken);
}

/// <summary>Réseau ou plateforme indisponible : le guichet continue de vendre et renverra plus tard.</summary>
public sealed class CounterPlatformUnavailableException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public CounterPlatformUnavailableException() : base("The platform is unreachable.") { }
    /// <summary>Crée l'exception avec un message.</summary>
    public CounterPlatformUnavailableException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public CounterPlatformUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>La plateforme a refusé la requête entière (jeton révoqué, lot mal formé…).</summary>
public sealed class CounterPlatformException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public CounterPlatformException() { }
    /// <summary>Crée l'exception avec un message.</summary>
    public CounterPlatformException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public CounterPlatformException(string message, Exception innerException) : base(message, innerException) { }
    /// <summary>Crée l'exception avec le statut HTTP et le code d'erreur renvoyés.</summary>
    public CounterPlatformException(int statusCode, string? error) : base($"The platform refused the request ({statusCode}, {error ?? "no error code"}).")
    {
        StatusCode = statusCode;
        Error = error;
    }

    /// <summary>Statut HTTP.</summary>
    public int StatusCode { get; }
    /// <summary>Code d'erreur renvoyé, s'il y en a un.</summary>
    public string? Error { get; }
}

/// <summary>Issue d'une synchronisation.</summary>
public enum CounterSyncStatus
{
    /// <summary>Toutes les ventes confirmées sont acceptées.</summary>
    UpToDate,
    /// <summary>Réseau ou plateforme indisponible : rien n'a changé, renvoyer plus tard.</summary>
    Offline,
    /// <summary>Une vente a été refusée ou est en conflit : la file est arrêtée jusqu'à l'intervention d'un administrateur.</summary>
    Stopped
}

/// <summary>Bilan d'une synchronisation.</summary>
/// <param name="Status">Issue.</param>
/// <param name="Accepted">Ventes acceptées pendant cette synchronisation.</param>
public sealed record CounterSyncReport(CounterSyncStatus Status, int Accepted);

/// <summary>
/// File d'envoi du guichet (décision H5) : les ventes confirmées partent dans l'ordre du journal, jamais une vente en attente
/// ou abandonnée. Le rejeu est idempotent : une vente déjà reçue (<c>DUPLICATE</c>) compte comme acceptée. Un refus
/// (<c>INVALID</c>) ou un conflit (<c>CONFLICT</c>) arrête la file : le guichet ne saute jamais une vente tout seul.
/// </summary>
public sealed class CounterUploader
{
    private readonly ICounterJournal _journal;
    private readonly ICounterPlatform _platform;
    private readonly int _maxSalesPerBatch;

    /// <summary>Crée la file d'envoi.</summary>
    /// <param name="journal">Journal du guichet.</param>
    /// <param name="platform">Plateforme.</param>
    /// <param name="maxSalesPerBatch">Taille maximale d'un lot (200 au plus côté plateforme).</param>
    public CounterUploader(ICounterJournal journal, ICounterPlatform platform, int maxSalesPerBatch = 200)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSalesPerBatch);
        _maxSalesPerBatch = maxSalesPerBatch;
    }

    /// <summary>La file est-elle arrêtée par un refus ou un conflit ?</summary>
    public bool IsStopped => _journal.Entries.Any(e => e.Upload == CounterUploadStatus.Stopped);

    /// <summary>Ventes confirmées pas encore acceptées, dans l'ordre du journal.</summary>
    public IReadOnlyList<CounterJournalEntry> Unsent =>
        [.. _journal.Entries.Where(e => e.Status == CounterJournalStatus.Confirmed && e.Upload == CounterUploadStatus.NotSent).OrderBy(e => e.Sequence)];

    /// <summary>Envoie les ventes confirmées, lot après lot, jusqu'à la fin, une coupure ou un arrêt.</summary>
    /// <exception cref="CounterPlatformException">La plateforme a refusé un lot entier.</exception>
    public async Task<CounterSyncReport> SyncAsync(CancellationToken cancellationToken = default)
    {
        var accepted = 0;
        while (true)
        {
            if (IsStopped)
                return new CounterSyncReport(CounterSyncStatus.Stopped, accepted);
            var batch = Unsent.Take(_maxSalesPerBatch).ToList();
            if (batch.Count == 0)
                return new CounterSyncReport(CounterSyncStatus.UpToDate, accepted);

            IReadOnlyList<CounterSaleResult> results;
            try
            {
                results = await _platform.SendSalesAsync(Guid.NewGuid(), batch, cancellationToken).ConfigureAwait(false);
            }
            catch (CounterPlatformUnavailableException)
            {
                return new CounterSyncReport(CounterSyncStatus.Offline, accepted);
            }

            var bySaleNumber = results.GroupBy(r => r.SaleNumber).ToDictionary(g => g.Key, g => g.Last());
            foreach (var entry in batch)
            {
                if (!bySaleNumber.TryGetValue(entry.Line.SaleNumber, out var result))
                    throw new InvalidOperationException($"The platform did not answer for sale {entry.Line.SaleNumber}.");
                var isAccepted = result.Result is SaleResults.Recorded or SaleResults.Anomaly or SaleResults.Duplicate;
                _journal.RecordUpload(entry.Sequence, isAccepted ? CounterUploadStatus.Accepted : CounterUploadStatus.Stopped, result.Result, result.Reason);
                if (isAccepted)
                    accepted++;
            }
        }
    }
}
