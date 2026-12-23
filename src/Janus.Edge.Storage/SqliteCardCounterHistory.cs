using System.Globalization;
using Janus.Domain.Offline;
using Janus.Domain.Validations;
using Janus.Edge.Hardware;
using static Janus.Edge.Storage.SqliteEdgeStore;

namespace Janus.Edge.Storage;

/// <summary>
/// Dernier compteur connu de chaque carte, gardé d'un démarrage à l'autre (lot 6C) : une carte remise à un état antérieur reste
/// refusée après une coupure de courant (K14 du kit de conformité).
/// </summary>
/// <remarks>
/// Une panne du disque n'interrompt jamais un passage : la carte a peut-être déjà été écrite. Le compteur reste alors en mémoire, et
/// c'est le journal, dans le même fichier, qui met la borne en défaut.
/// </remarks>
public sealed class SqliteCardCounterHistory : ICardCounterHistory
{
    private readonly SqliteEdgeStore _store;
    private readonly Dictionary<string, long> _notSaved = new(StringComparer.Ordinal);

    internal SqliteCardCounterHistory(SqliteEdgeStore store) => _store = store;

    /// <inheritdoc />
    public bool SurvivesRestart => true;

    /// <inheritdoc />
    public long? LastKnown(string cardUid)
    {
        var uid = ValidationPolicy.NormalizeCardUid(cardUid);
        long? saved = null;
        try
        {
            saved = _store.Run(connection => Scalar(connection, "SELECT Counter FROM CardCounters WHERE CardUid = $uid", ("$uid", uid))) is { } counter
                ? Convert.ToInt64(counter, CultureInfo.InvariantCulture)
                : null;
        }
        catch (JournalUnavailableException)
        {
            // Voir la remarque de la classe.
        }
        return _notSaved.TryGetValue(uid, out var kept) ? CardCounterPolicy.Advance(saved, kept) : saved;
    }

    /// <inheritdoc />
    public void Record(string cardUid, long counter)
    {
        var uid = ValidationPolicy.NormalizeCardUid(cardUid);
        var known = LastKnown(uid);
        var next = CardCounterPolicy.Advance(known, counter);
        if (next == known && !_notSaved.ContainsKey(uid))
            return;
        try
        {
            _store.Run(connection => Execute(connection,
                "INSERT INTO CardCounters (CardUid, Counter) VALUES ($uid, $counter) ON CONFLICT (CardUid) DO UPDATE SET Counter = excluded.Counter",
                ("$uid", uid), ("$counter", next)));
            _notSaved.Remove(uid);
        }
        catch (JournalUnavailableException)
        {
            _notSaved[uid] = next;
        }
    }
}
