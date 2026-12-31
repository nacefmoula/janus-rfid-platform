using Janus.Edge.Hardware;

namespace Janus.Edge.Simulated;

/// <summary>Journal des titres numériques en mémoire, pour les essais : perdu au redémarrage.</summary>
public sealed class InMemoryPassJournal : IPassJournal
{
    private readonly List<(PassJournalEntry Entry, bool Sent)> _entries = [];
    private long _lastSequence;

    /// <inheritdoc />
    public long Append(PassJournalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entries.Add((entry with { Sequence = ++_lastSequence }, false));
        return _lastSequence;
    }

    /// <inheritdoc />
    public bool AcceptedBetween(long passId, DateTimeOffset from, DateTimeOffset to) =>
        _entries.Exists(e => e.Entry.Accepted && e.Entry.PassId == passId && e.Entry.OccurredAt >= from && e.Entry.OccurredAt <= to);

    /// <inheritdoc />
    public int UnsentCount => _entries.Count(e => !e.Sent);

    /// <inheritdoc />
    public IReadOnlyList<PassJournalEntry> Unsent(int max) => [.. _entries.Where(e => !e.Sent).Take(max).Select(e => e.Entry)];

    /// <inheritdoc />
    public void RecordUploads(IReadOnlyCollection<EdgeJournalUpload> uploads)
    {
        ArgumentNullException.ThrowIfNull(uploads);
        var sent = uploads.Select(u => u.Sequence).ToHashSet();
        for (var i = 0; i < _entries.Count; i++)
        {
            if (sent.Contains(_entries[i].Entry.Sequence))
                _entries[i] = (_entries[i].Entry, true);
        }
    }

    /// <inheritdoc />
    public int PurgeSent(DateTimeOffset before) => _entries.RemoveAll(e => e.Sent && e.Entry.OccurredAt < before);
}
