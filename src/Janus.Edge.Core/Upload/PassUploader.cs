using Janus.Domain.EdgeSync;
using Janus.Edge.Hardware;

namespace Janus.Edge.Upload;

/// <summary>Titre numérique présenté à une borne, tel qu'elle l'envoie à <c>POST /api/terminals/me/pass-passages</c>.</summary>
/// <param name="EventId">Identifiant d'idempotence.</param>
/// <param name="OccurredAt">Heure de la borne.</param>
/// <param name="PassId">Titre authentique, ou null.</param>
/// <param name="CredentialCode">Support authentique, ou null.</param>
/// <param name="Accepted">Feu vert.</param>
/// <param name="Reason">Réponse de la borne.</param>
/// <param name="LineId">Ligne.</param>
/// <param name="SectionId">Section de montée.</param>
/// <param name="SectionSource">GPS, DRIVER ou LINE_DEFAULT.</param>
/// <param name="ListVersion">Version des listes.</param>
/// <param name="ListsStale">Les listes avaient plus de 24 heures.</param>
public sealed record PassPassageBody(
    Guid EventId, DateTimeOffset OccurredAt, long? PassId, string? CredentialCode, bool Accepted, string Reason, string LineId, string SectionId, string SectionSource,
    long ListVersion, bool ListsStale);

/// <summary>Réponse de la plateforme pour un titre présenté.</summary>
/// <param name="EventId">Événement.</param>
/// <param name="Result">RECORDED, DUPLICATE, ANOMALY, CONFLICT ou INVALID.</param>
/// <param name="Reason">Raison d'un INVALID ou d'une ANOMALY.</param>
public sealed record PassPassageAnswer(Guid EventId, string Result, string? Reason);

/// <summary>Réception des titres numériques présentés aux bornes.</summary>
public interface IPassPlatform
{
    /// <summary>Envoie des réponses, de la plus ancienne à la plus récente.</summary>
    /// <exception cref="EdgePlatformUnavailableException">Réseau ou plateforme indisponible : rien n'est acquis.</exception>
    /// <exception cref="EdgePlatformException">La plateforme a refusé la demande.</exception>
    Task<IReadOnlyList<PassPassageAnswer>> SendPassesAsync(IReadOnlyList<PassPassageBody> events, CancellationToken cancellationToken);
}

/// <summary>Tout ce qu'une borne demande à la plateforme.</summary>
public interface ITerminalPlatform : IEdgePlatform, IPassPlatform;

/// <summary>
/// File d'envoi des titres numériques. La plateforme répond événement par événement, donc un événement refusé ne retient pas les autres.
/// Un envoi répété est sans effet.
/// </summary>
public sealed class PassUploader(IPassJournal journal, IPassPlatform platform)
{
    /// <summary>Taille maximale d'un envoi.</summary>
    public const int MaxEvents = 100;

    /// <summary>Envoie ce qui attend, jusqu'au bout ou jusqu'à une coupure.</summary>
    /// <returns>Réponses reçues, avec le numéro du journal.</returns>
    /// <exception cref="EdgePlatformException">La plateforme a refusé la demande : les événements restent dans la file.</exception>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    public async Task<EdgeUploadRun> RunAsync(CancellationToken cancellationToken = default)
    {
        var received = new List<EdgeUploadResult>();
        while (journal.Unsent(MaxEvents) is { Count: > 0 } batch)
        {
            IReadOnlyList<PassPassageAnswer> answers;
            try
            {
                answers = await platform.SendPassesAsync([.. batch.Select(ToBody)], cancellationToken).ConfigureAwait(false);
            }
            catch (EdgePlatformUnavailableException)
            {
                return new EdgeUploadRun(received) { Reached = false };
            }
            var known = answers.Where(a => EdgeEventResults.IsKnown(a.Result)).GroupBy(a => a.EventId).ToDictionary(g => g.Key, g => g.Last());
            var answered = batch.Where(e => known.ContainsKey(e.EventId))
                .Select(e => new EdgeUploadResult(e.EventId, e.Sequence, known[e.EventId].Result, [], known[e.EventId].Reason)).ToList();
            journal.RecordUploads([.. answered.Select(r => new EdgeJournalUpload(r.Sequence, r.Result))]);
            received.AddRange(answered);
            // Un événement sans réponse reste dans la file ; insister tout de suite ne changerait rien.
            if (answered.Count < batch.Count)
                return new EdgeUploadRun(received) { Complete = false };
        }
        return new EdgeUploadRun(received);
    }

    private static PassPassageBody ToBody(PassJournalEntry entry) => new(
        entry.EventId, entry.OccurredAt, entry.PassId, entry.CredentialCode, entry.Accepted, entry.Reason, entry.LineId, entry.SectionId,
        EdgeContractCodes.Format(entry.SectionSource), entry.ListVersion, entry.ListsStale);
}
