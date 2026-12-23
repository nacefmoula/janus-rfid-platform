using Janus.Edge.Hardware;

namespace Janus.Edge.Upload;

/// <summary>
/// File d'envoi de la borne : les passages terminés partent dans l'ordre du journal, lot après lot. Un passage ne quitte la file
/// qu'avec sa réponse, quelle qu'elle soit : un refus (<c>INVALID</c>, <c>CONFLICT</c>) ne retient pas les suivants. Le rejeu est
/// idempotent : un passage dont la réponse s'est perdue repart, et la plateforme répond <c>DUPLICATE</c>.
/// </summary>
/// <param name="journal">Journal de la borne.</param>
/// <param name="platform">Plateforme.</param>
/// <param name="maxEventsPerBatch">Taille maximale d'un lot (500 au plus côté plateforme).</param>
public sealed class EdgeUploader(IEventJournal journal, IEdgePlatform platform, int maxEventsPerBatch = EdgeUploader.MaxEventsPerBatch)
{
    /// <summary>Taille maximale d'un lot acceptée par la plateforme.</summary>
    public const int MaxEventsPerBatch = 500;

    private readonly IEventJournal _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    private readonly IEdgePlatform _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    private readonly int _maxEventsPerBatch = maxEventsPerBatch is > 0 and <= MaxEventsPerBatch
        ? maxEventsPerBatch
        : throw new ArgumentOutOfRangeException(nameof(maxEventsPerBatch), maxEventsPerBatch, $"A batch holds 1 to {MaxEventsPerBatch} events.");

    /// <summary>Envoie les passages en attente jusqu'au dernier, ou jusqu'à une coupure.</summary>
    /// <param name="listVersion">Version des listes en service, envoyée pour information.</param>
    /// <param name="cancellationToken">Arrêt demandé.</param>
    /// <returns>Réponses reçues pendant cet envoi, avec la séquence du journal.</returns>
    /// <exception cref="EdgePlatformException">La plateforme a refusé un lot entier : ses passages restent dans la file.</exception>
    /// <exception cref="JournalUnavailableException">Journal indisponible : les passages restent dans la file.</exception>
    public async Task<IReadOnlyList<EdgeUploadResult>> SyncAsync(long listVersion, CancellationToken cancellationToken = default)
    {
        var received = new List<EdgeUploadResult>();
        while (_journal.Unsent(_maxEventsPerBatch) is { Count: > 0 } batch)
        {
            IReadOnlyList<EdgeUploadResult> results;
            try
            {
                results = await _platform.SendBatchAsync(Guid.NewGuid(), listVersion, [.. batch.Select(EdgeBatchEvents.ToEvent)], cancellationToken).ConfigureAwait(false);
            }
            catch (EdgePlatformUnavailableException)
            {
                break;
            }

            // La réponse est rapprochée par l'identifiant de l'événement : la séquence renvoyée n'est qu'une déclaration.
            var byEvent = results.GroupBy(r => r.EventId).ToDictionary(g => g.Key, g => g.Last());
            var answered = batch.Where(e => byEvent.ContainsKey(e.EventId)).Select(e => byEvent[e.EventId] with { Sequence = e.Sequence }).ToList();
            if (answered.Count > 0)
                _journal.RecordUploads([.. answered.Select(r => new EdgeJournalUpload(r.Sequence, r.Result))]);
            received.AddRange(answered);
            // Un passage sans réponse reste dans la file ; insister tout de suite ne changerait rien.
            if (answered.Count < batch.Count)
                break;
        }
        return received;
    }
}
