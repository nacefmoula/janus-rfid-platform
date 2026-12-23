using Janus.Edge.Storage;

namespace Janus.Edge.Tests;

/// <summary>Disque d'une borne, dans un dossier jetable.</summary>
internal sealed class EdgeDisk : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("janus-edge-");
    private int _copies;

    /// <summary>Fichier de la borne, dans un dossier qui n'existe pas encore.</summary>
    public string Path => System.IO.Path.Combine(_root.FullName, "memoire", "borne.db");

    /// <summary>Allume la borne : ouvre sa mémoire, ou la crée.</summary>
    public SqliteEdgeStore Open(string equipmentId = "BUS-001", long resumeAfterSequence = 0) => SqliteEdgeStore.Open(Path, equipmentId, resumeAfterSequence);

    /// <summary>
    /// Coupe le courant : rend une copie du disque tel qu'il est à cet instant, alors que la borne tourne encore. Rien n'est fermé
    /// proprement ; les dernières écritures sont encore dans le journal d'écriture anticipée.
    /// </summary>
    /// <param name="lostBytes">Octets perdus à la fin de ce journal : dernière écriture interrompue.</param>
    public string CutPower(int lostBytes = 0)
    {
        var copy = System.IO.Path.Combine(_root.FullName, $"apres-coupure-{++_copies}.db");
        File.Copy(Path, copy);
        var pending = Path + "-wal";
        if (File.Exists(pending))
        {
            var bytes = File.ReadAllBytes(pending);
            File.WriteAllBytes(copy + "-wal", bytes[..^lostBytes]);
        }
        return copy;
    }

    public void Dispose() => _root.Delete(recursive: true);
}
