using System.Globalization;
using System.Text.Json;
using Janus.Edge.Hardware;
using static Janus.Edge.Storage.SqliteEdgeStore;

namespace Janus.Edge.Storage;

/// <summary>Journal durable des titres numériques présentés à la borne (ADR-022), dans le même fichier que celui des cartes.</summary>
public sealed class SqlitePassJournal : IPassJournal
{
    private readonly SqliteEdgeStore _store;

    internal SqlitePassJournal(SqliteEdgeStore store) => _store = store;

    /// <inheritdoc />
    public long Append(PassJournalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return _store.Run(connection => Convert.ToInt64(Scalar(connection,
            "INSERT INTO Passes (EventId, PassId, Accepted, OccurredAtMs, Content) VALUES ($event, $pass, $accepted, $occurredAt, $content) RETURNING Sequence",
            ("$event", entry.EventId.ToString("D")), ("$pass", entry.PassId), ("$accepted", entry.Accepted ? 1 : 0),
            ("$occurredAt", entry.OccurredAt.ToUnixTimeMilliseconds()), ("$content", JsonSerializer.Serialize(entry))), CultureInfo.InvariantCulture));
    }

    /// <inheritdoc />
    public bool AcceptedBetween(long passId, DateTimeOffset from, DateTimeOffset to) => _store.Run(connection => Scalar(connection,
        "SELECT 1 FROM Passes WHERE PassId = $pass AND Accepted = 1 AND OccurredAtMs BETWEEN $from AND $to LIMIT 1",
        ("$pass", passId), ("$from", from.ToUnixTimeMilliseconds()), ("$to", to.ToUnixTimeMilliseconds())) is not null);

    /// <inheritdoc />
    public int UnsentCount => _store.Run(connection =>
        Convert.ToInt32(Scalar(connection, "SELECT count(*) FROM Passes WHERE UploadResult IS NULL"), CultureInfo.InvariantCulture));

    /// <inheritdoc />
    public IReadOnlyList<PassJournalEntry> Unsent(int max)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        return _store.Run(connection =>
        {
            using var command = Command(connection, "SELECT Sequence, Content FROM Passes WHERE UploadResult IS NULL ORDER BY Sequence LIMIT $max", ("$max", max));
            using var reader = command.ExecuteReader();
            var entries = new List<PassJournalEntry>();
            while (reader.Read())
                entries.Add(Read(reader.GetInt64(0), reader.GetString(1)));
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
                Execute(connection, "UPDATE Passes SET UploadResult = $result WHERE Sequence = $sequence", ("$result", upload.Result), ("$sequence", upload.Sequence));
            transaction.Commit();
            return uploads.Count;
        });
    }

    /// <inheritdoc />
    public int PurgeSent(DateTimeOffset before) => _store.Run(connection =>
        Execute(connection, "DELETE FROM Passes WHERE UploadResult IS NOT NULL AND OccurredAtMs < $before", ("$before", before.ToUnixTimeMilliseconds())));

    private static PassJournalEntry Read(long sequence, string content)
    {
        try
        {
            return JsonSerializer.Deserialize<PassJournalEntry>(content)! with { Sequence = sequence };
        }
        catch (JsonException ex)
        {
            throw new JournalUnavailableException($"The pass journal entry {sequence} cannot be read.", ex);
        }
    }
}
