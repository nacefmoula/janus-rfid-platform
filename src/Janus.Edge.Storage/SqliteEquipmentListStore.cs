using Janus.Edge.Hardware;
using static Janus.Edge.Storage.SqliteEdgeStore;

namespace Janus.Edge.Storage;

/// <summary>Dernières listes signées de la borne, gardées d'un démarrage à l'autre (lot 6C).</summary>
public sealed class SqliteEquipmentListStore : IEquipmentListStore
{
    private readonly SqliteEdgeStore _store;

    internal SqliteEquipmentListStore(SqliteEdgeStore store) => _store = store;

    /// <inheritdoc />
    public string? Load() => _store.Run(connection => Scalar(connection, "SELECT Document FROM Lists")) as string;

    /// <inheritdoc />
    public void Save(string document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _store.Run(connection => Execute(connection,
            "INSERT INTO Lists (Id, Document) VALUES (1, $document) ON CONFLICT (Id) DO UPDATE SET Document = excluded.Document", ("$document", document)));
    }
}
