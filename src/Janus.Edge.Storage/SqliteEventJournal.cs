using System.Globalization;
using System.Text.Json;
using Janus.Edge.Hardware;
using Microsoft.Data.Sqlite;
using static Janus.Edge.Storage.SqliteEdgeStore;

namespace Janus.Edge.Storage;

/// <summary>
/// Journal durable de la borne (lot 6C) : chaque méthode rend la main quand son écriture est sur le disque. L'événement est gardé
/// en JSON ; la séquence, l'état et la réponse de la plateforme ont leur colonne, qui fait foi.
/// </summary>
public sealed class SqliteEventJournal : IEventJournal
{
    private const string Columns = "Sequence, Status, Content, UploadResult";
    private const string Waiting = "UploadResult IS NULL AND Status <> 1";

    private readonly SqliteEdgeStore _store;

    internal SqliteEventJournal(SqliteEdgeStore store) => _store = store;

    /// <inheritdoc />
    public long Append(EdgeJournalEntry entry) => Add(entry, EdgeJournalStatus.Final);

    /// <inheritdoc />
    public long Begin(EdgeJournalEntry entry) => Add(entry, EdgeJournalStatus.InProgress);

    /// <inheritdoc />
    public void Confirm(long sequence, CardTransactionProof proof)
    {
        ArgumentNullException.ThrowIfNull(proof);
        Close(sequence, e => e with { Status = EdgeJournalStatus.Confirmed, Proof = proof });
    }

    /// <inheritdoc />
    public void Abort(long sequence, string reason) =>
        Close(sequence, e => e with { Status = EdgeJournalStatus.Aborted, EventType = EdgeJournalEventType.CardWriteAborted, AbortReason = reason });

    /// <summary>Événement de cette séquence, ou null s'il n'existe pas ou n'existe plus.</summary>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    public EdgeJournalEntry? Find(long sequence) => _store.Run(connection => Read(connection, sequence));

    /// <inheritdoc />
    public int UnsentCount => _store.Run(connection =>
        Convert.ToInt32(Scalar(connection, $"SELECT count(*) FROM Events WHERE {Waiting}"), CultureInfo.InvariantCulture));

    /// <inheritdoc />
    public IReadOnlyList<EdgeJournalEntry> Unsent(int max)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        return _store.Run(connection =>
        {
            using var command = Command(connection, $"SELECT {Columns} FROM Events WHERE {Waiting} ORDER BY Sequence LIMIT $max", ("$max", max));
            using var reader = command.ExecuteReader();
            var entries = new List<EdgeJournalEntry>();
            while (reader.Read())
                entries.Add(ToEntry(reader));
            return entries;
        });
    }

    /// <inheritdoc />
    public void RecordUploads(IReadOnlyCollection<EdgeJournalUpload> uploads)
    {
        ArgumentNullException.ThrowIfNull(uploads);
        _store.Run(connection =>
        {
            using var transaction = connection.BeginTransaction();
            foreach (var upload in uploads)
            {
                if (Execute(connection, "UPDATE Events SET UploadResult = $result WHERE Sequence = $sequence AND Status <> 1",
                        ("$result", upload.Result), ("$sequence", upload.Sequence)) == 0)
                    throw new InvalidOperationException($"No finished journal entry with sequence {upload.Sequence}.");
            }
            transaction.Commit();
            return uploads.Count;
        });
    }

    /// <inheritdoc />
    public int PurgeSent(DateTimeOffset before) => _store.Run(connection =>
        Execute(connection, "DELETE FROM Events WHERE UploadResult IS NOT NULL AND OccurredAtMs < $before", ("$before", before.ToUnixTimeMilliseconds())));

    private long Add(EdgeJournalEntry entry, EdgeJournalStatus status)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return _store.Run(connection => Convert.ToInt64(Scalar(connection,
            "INSERT INTO Events (EventId, Status, OccurredAtMs, Content) VALUES ($event, $status, $occurredAt, $content) RETURNING Sequence",
            ("$event", entry.EventId.ToString("D")), ("$status", (int)status), ("$occurredAt", entry.OccurredAt.ToUnixTimeMilliseconds()),
            ("$content", JsonSerializer.Serialize(entry))), CultureInfo.InvariantCulture));
    }

    private void Close(long sequence, Func<EdgeJournalEntry, EdgeJournalEntry> change) => _store.Run(connection =>
    {
        using var transaction = connection.BeginTransaction();
        if (Read(connection, sequence) is not { Status: EdgeJournalStatus.InProgress } entry)
            throw new InvalidOperationException($"No in-progress journal entry with sequence {sequence}.");
        var closed = change(entry);
        Execute(connection, "UPDATE Events SET Status = $status, Content = $content WHERE Sequence = $sequence",
            ("$status", (int)closed.Status), ("$content", JsonSerializer.Serialize(closed)), ("$sequence", sequence));
        transaction.Commit();
        return sequence;
    });

    private static EdgeJournalEntry? Read(SqliteConnection connection, long sequence)
    {
        using var command = Command(connection, $"SELECT {Columns} FROM Events WHERE Sequence = $sequence", ("$sequence", sequence));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ToEntry(reader) : null;
    }

    private static EdgeJournalEntry ToEntry(SqliteDataReader reader)
    {
        var sequence = reader.GetInt64(0);
        EdgeJournalEntry? entry;
        try
        {
            entry = JsonSerializer.Deserialize<EdgeJournalEntry>(reader.GetString(2));
        }
        catch (JsonException ex)
        {
            throw new JournalUnavailableException($"The journal entry {sequence} cannot be read.", ex);
        }
        return (entry ?? throw new JournalUnavailableException($"The journal entry {sequence} is empty.")) with
        {
            Sequence = sequence,
            Status = (EdgeJournalStatus)reader.GetInt32(1),
            UploadResult = reader.IsDBNull(3) ? null : reader.GetString(3),
        };
    }
}
