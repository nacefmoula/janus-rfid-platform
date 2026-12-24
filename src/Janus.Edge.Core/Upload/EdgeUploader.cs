using System.Text.Json;
using Janus.Domain.EdgeSync;
using Janus.Edge.Hardware;

namespace Janus.Edge.Upload;

/// <summary>
/// File d'envoi de la borne : les passages terminés partent dans l'ordre du journal, lot après lot. Un passage ne quitte la file
/// qu'avec sa réponse, quelle qu'elle soit : un refus (<c>INVALID</c>, <c>CONFLICT</c>) ne retient pas les suivants. Le rejeu est
/// idempotent : un passage dont la réponse s'est perdue repart, et la plateforme répond <c>DUPLICATE</c>.
/// </summary>
/// <remarks>
/// <para><b>Taille d'un lot.</b> Bornée en nombre et en octets, sous la limite de la plateforme. Elle est divisée par deux après une
/// coupure, puis ne remonte qu'après plusieurs succès : une liaison lente vide la file sans se couper à chaque envoi.</para>
/// <para><b>Passage illisible.</b> Si la plateforme ne sait pas lire un lot (contrat différent, passage abîmé), il est coupé en deux
/// jusqu'au passage en cause. Celui-ci n'est marqué <c>INVALID</c> que si d'autres passages sont acceptés dans le même envoi : une
/// panne qui refuse tout ne vide jamais la file. Quand les premiers sont tous illisibles, le plus récent sert de preuve. La plateforme
/// verra le trou dans la suite de la borne.</para>
/// </remarks>
/// <param name="journal">Journal de la borne.</param>
/// <param name="platform">Plateforme.</param>
/// <param name="maxEventsPerBatch">Taille maximale d'un lot (500 au plus côté plateforme).</param>
public sealed class EdgeUploader(IEventJournal journal, IEdgePlatform platform, int maxEventsPerBatch = EdgeUploader.MaxEventsPerBatch)
{
    /// <summary>Taille maximale d'un lot acceptée par la plateforme.</summary>
    public const int MaxEventsPerBatch = 500;

    /// <summary>Poids maximal des événements d'un lot : la plateforme accepte 256 Kio, enveloppe comprise.</summary>
    public const int MaxBatchBytes = 200_000;

    // En dessous, une coupure ne vient plus de la taille du lot.
    private const int MinEventsPerBatch = 10;
    // Passages illisibles gardés en attente d'une preuve que d'autres passent.
    private const int MaxIsolated = 20;
    // Après une coupure, succès de suite avant de tenter un lot plus gros.
    private const int SuccessesToGrow = 5;

    private readonly IEventJournal _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    private readonly IEdgePlatform _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    private readonly int _maxEventsPerBatch = maxEventsPerBatch is > 0 and <= MaxEventsPerBatch
        ? maxEventsPerBatch
        : throw new ArgumentOutOfRangeException(nameof(maxEventsPerBatch), maxEventsPerBatch, $"A batch holds 1 to {MaxEventsPerBatch} events.");

    // Gardée d'un envoi à l'autre : la taille qui passe aujourd'hui sur cette liaison.
    private int _size = maxEventsPerBatch;
    private int _cutSuccesses = -1; // négatif : pas de coupure depuis le dernier lot plein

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
        var isolated = new List<EdgeUploadResult>();
        while (true)
        {
            var batch = NextBatch(isolated);
            if (batch.Count == 0)
                return new EdgeUploadRun(received);

            IReadOnlyList<EdgeUploadResult> results;
            try
            {
                results = await _platform.SendBatchAsync(Guid.NewGuid(), listVersion, [.. batch.Select(b => b.Body)], cancellationToken).ConfigureAwait(false);
            }
            catch (EdgePlatformUnavailableException)
            {
                _size = Math.Max(Math.Min(batch.Count / 2, _size), Math.Min(MinEventsPerBatch, _maxEventsPerBatch));
                _cutSuccesses = 0;
                return new EdgeUploadRun(received) { Reached = false };
            }
            catch (EdgePlatformException ex) when (IsUnreadable(ex))
            {
                if (batch.Count > 1)
                {
                    _size = batch.Count / 2;
                    continue;
                }
                isolated.Add(new EdgeUploadResult(batch[0].Body.EventId, batch[0].Sequence, EdgeEventResults.Invalid, [], ex.Error));
                if (isolated.Count > MaxIsolated)
                {
                    switch (await NewestPassesAsync(listVersion, isolated, received, cancellationToken).ConfigureAwait(false))
                    {
                        case null: return new EdgeUploadRun(received) { Reached = false };
                        case false: throw;
                    }
                }
                if (received.Count > 0)
                    Settle(isolated, received);
                continue;
            }

            // La réponse est rapprochée par l'identifiant de l'événement : la séquence renvoyée n'est qu'une déclaration. Un résultat
            // hors du contrat ne vaut pas réponse : le passage reste dans la file.
            var answered = Answered(batch, results);
            var complete = answered.Count == batch.Count;
            Settle(answered, received);
            if (received.Count > 0)
                Settle(isolated, received);
            // Un passage sans réponse reste dans la file ; insister tout de suite ne changerait rien.
            if (!complete)
                return new EdgeUploadRun(received) { Complete = false };
            Grow(batch.Count);
        }
    }

    // Une taille qui vient d'être coupée ne double pas au premier succès : chaque envoi finirait par une coupure, et par une attente.
    private void Grow(int sent)
    {
        if (_cutSuccesses >= 0 && ++_cutSuccesses % SuccessesToGrow != 0)
            return;
        _size = Math.Min(Math.Max(_size, sent) * 2, _maxEventsPerBatch);
        if (_size == _maxEventsPerBatch)
            _cutSuccesses = -1;
    }

    // Les plus anciens passages sont tous illisibles : le plus récent dit si la plateforme en accepte d'autres. Null si le réseau manque.
    private async Task<bool?> NewestPassesAsync(long listVersion, List<EdgeUploadResult> isolated, List<EdgeUploadResult> received, CancellationToken cancellationToken)
    {
        var newest = _journal.Unsent(int.MaxValue)[^1];
        if (isolated.Exists(u => u.Sequence == newest.Sequence))
            return false;
        List<(long Sequence, EdgeBatchEventBody Body)> alone = [(newest.Sequence, EdgeBatchEvents.ToEvent(newest))];
        try
        {
            var answered = Answered(alone, await _platform.SendBatchAsync(Guid.NewGuid(), listVersion, [alone[0].Body], cancellationToken).ConfigureAwait(false));
            Settle(answered, received);
            return received.Count > 0;
        }
        catch (EdgePlatformUnavailableException)
        {
            return null;
        }
        catch (EdgePlatformException ex) when (IsUnreadable(ex))
        {
            return false;
        }
    }

    private static List<EdgeUploadResult> Answered(List<(long Sequence, EdgeBatchEventBody Body)> batch, IReadOnlyList<EdgeUploadResult> results)
    {
        var byEvent = results.Where(r => EdgeEventResults.IsKnown(r.Result)).GroupBy(r => r.EventId).ToDictionary(g => g.Key, g => g.Last());
        return [.. batch.Where(b => byEvent.ContainsKey(b.Body.EventId)).Select(b => byEvent[b.Body.EventId] with { Sequence = b.Sequence })];
    }

    // Les plus anciens passages en attente, sans ceux mis de côté, dans la limite du nombre et du poids.
    private List<(long Sequence, EdgeBatchEventBody Body)> NextBatch(List<EdgeUploadResult> isolated)
    {
        var batch = new List<(long, EdgeBatchEventBody)>();
        var bytes = 0;
        foreach (var entry in _journal.Unsent(_size + isolated.Count).Where(e => !isolated.Exists(u => u.Sequence == e.Sequence)).Take(_size))
        {
            var body = EdgeBatchEvents.ToEvent(entry);
            bytes += JsonSerializer.SerializeToUtf8Bytes(body, PlatformHttp.Json).Length + 1;
            if (bytes > MaxBatchBytes && batch.Count > 0)
                break;
            batch.Add((entry.Sequence, body));
        }
        return batch;
    }

    // Enregistre des réponses au journal, puis les ajoute à celles de l'envoi.
    private void Settle(List<EdgeUploadResult> answered, List<EdgeUploadResult> received)
    {
        if (answered.Count == 0)
            return;
        _journal.RecordUploads([.. answered.Select(r => new EdgeJournalUpload(r.Sequence, r.Result))]);
        received.AddRange(answered);
        answered.Clear();
    }

    // Seul un refus signé de la plateforme elle-même compte : un intermédiaire peut répondre 400 à tout.
    private static bool IsUnreadable(EdgePlatformException refusal) => refusal.Error is "invalid_json" or "batch_too_large";
}

/// <summary>Issue d'un envoi.</summary>
/// <param name="Results">Réponses reçues, avec la séquence du journal.</param>
public sealed record EdgeUploadRun(IReadOnlyList<EdgeUploadResult> Results)
{
    /// <summary>Faux si le réseau ou la plateforme a manqué avant la fin.</summary>
    public bool Reached { get; init; } = true;

    /// <summary>Faux si des passages sont revenus sans réponse connue : ils restent dans la file.</summary>
    public bool Complete { get; init; } = true;
}
