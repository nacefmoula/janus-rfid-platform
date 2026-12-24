using Janus.Domain.EdgeSync;
using Janus.Edge.Hardware;

namespace Janus.Edge.Upload;

/// <summary>
/// File d'envoi de la borne : les passages terminés partent dans l'ordre du journal, lot après lot. Un passage ne quitte la file
/// qu'avec sa réponse, quelle qu'elle soit : un refus (<c>INVALID</c>, <c>CONFLICT</c>) ne retient pas les suivants. Le rejeu est
/// idempotent : un passage dont la réponse s'est perdue repart, et la plateforme répond <c>DUPLICATE</c>.
/// </summary>
/// <remarks>
/// Si la plateforme ne sait pas lire un lot (contrat différent, passage abîmé), il est coupé en deux jusqu'au passage en cause.
/// Celui-ci n'est marqué <c>INVALID</c> que si d'autres passages sont acceptés dans le même envoi : une panne qui refuse tout ne
/// vide jamais la file. La plateforme verra le trou dans la suite de la borne.
/// </remarks>
/// <param name="journal">Journal de la borne.</param>
/// <param name="platform">Plateforme.</param>
/// <param name="maxEventsPerBatch">Taille maximale d'un lot (500 au plus côté plateforme).</param>
public sealed class EdgeUploader(IEventJournal journal, IEdgePlatform platform, int maxEventsPerBatch = EdgeUploader.MaxEventsPerBatch)
{
    /// <summary>Taille maximale d'un lot acceptée par la plateforme.</summary>
    public const int MaxEventsPerBatch = 500;

    // Passages illisibles mis de côté dans un même envoi.
    private const int MaxIsolated = 20;

    private readonly IEventJournal _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    private readonly IEdgePlatform _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    private readonly int _maxEventsPerBatch = maxEventsPerBatch is > 0 and <= MaxEventsPerBatch
        ? maxEventsPerBatch
        : throw new ArgumentOutOfRangeException(nameof(maxEventsPerBatch), maxEventsPerBatch, $"A batch holds 1 to {MaxEventsPerBatch} events.");

    /// <summary>Envoie les passages en attente jusqu'au dernier, ou jusqu'à une coupure.</summary>
    /// <param name="listVersion">Version des listes en service, envoyée pour information.</param>
    /// <param name="cancellationToken">Arrêt demandé.</param>
    /// <returns>Réponses reçues pendant cet envoi, avec la séquence du journal.</returns>
    /// <exception cref="EdgePlatformException">La plateforme a refusé la demande : ses passages restent dans la file.</exception>
    /// <exception cref="JournalUnavailableException">Journal indisponible : les passages restent dans la file.</exception>
    public async Task<IReadOnlyList<EdgeUploadResult>> SyncAsync(long listVersion, CancellationToken cancellationToken = default) =>
        (await RunAsync(listVersion, cancellationToken).ConfigureAwait(false)).Results;

    /// <summary>Comme <see cref="SyncAsync"/>, en disant aussi si la plateforme a répondu jusqu'au bout.</summary>
    /// <inheritdoc cref="SyncAsync"/>
    public async Task<EdgeUploadRun> RunAsync(long listVersion, CancellationToken cancellationToken = default)
    {
        var received = new List<EdgeUploadResult>();
        var unreadable = new List<EdgeUploadResult>();
        var size = _maxEventsPerBatch;
        var reached = true;
        while (_journal.Unsent(size + unreadable.Count) is { } waiting)
        {
            EdgeJournalEntry[] batch = [.. waiting.Where(e => !unreadable.Exists(u => u.Sequence == e.Sequence)).Take(size)];
            if (batch.Length == 0)
                break;

            IReadOnlyList<EdgeUploadResult> results;
            try
            {
                results = await _platform.SendBatchAsync(Guid.NewGuid(), listVersion, [.. batch.Select(EdgeBatchEvents.ToEvent)], cancellationToken).ConfigureAwait(false);
            }
            catch (EdgePlatformUnavailableException)
            {
                reached = false;
                break;
            }
            catch (EdgePlatformException ex) when (IsUnreadable(ex))
            {
                if (batch.Length > 1)
                {
                    size = batch.Length / 2;
                    continue;
                }
                // Autant de passages illisibles d'affilée : ce ne sont plus eux qui sont en cause.
                if (unreadable.Count == MaxIsolated)
                    throw;
                unreadable.Add(new EdgeUploadResult(batch[0].EventId, batch[0].Sequence, EdgeEventResults.Invalid, [], ex.Error));
                continue;
            }

            // La réponse est rapprochée par l'identifiant de l'événement : la séquence renvoyée n'est qu'une déclaration.
            var byEvent = results.GroupBy(r => r.EventId).ToDictionary(g => g.Key, g => g.Last());
            var answered = batch.Where(e => byEvent.ContainsKey(e.EventId)).Select(e => byEvent[e.EventId] with { Sequence = e.Sequence }).ToList();
            Record(answered);
            received.AddRange(answered);
            // Un passage sans réponse reste dans la file ; insister tout de suite ne changerait rien.
            if (answered.Count < batch.Length)
                break;
            size = Math.Min(size * 2, _maxEventsPerBatch);
        }

        if (received.Count > 0 && unreadable.Count > 0)
        {
            Record(unreadable);
            received.AddRange(unreadable);
        }
        return new EdgeUploadRun(received, reached);
    }

    private void Record(List<EdgeUploadResult> answered)
    {
        if (answered.Count > 0)
            _journal.RecordUploads([.. answered.Select(r => new EdgeJournalUpload(r.Sequence, r.Result))]);
    }

    // Seul un refus signé de la plateforme elle-même compte : un intermédiaire peut répondre 400 à tout.
    private static bool IsUnreadable(EdgePlatformException refusal) => refusal.Error is "invalid_json" or "batch_too_large";
}

/// <summary>Issue d'un envoi.</summary>
/// <param name="Results">Réponses reçues, avec la séquence du journal.</param>
/// <param name="Reached">Faux si le réseau ou la plateforme a manqué avant la fin.</param>
public sealed record EdgeUploadRun(IReadOnlyList<EdgeUploadResult> Results, bool Reached);
