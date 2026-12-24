using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal;

/// <summary>Fichiers de la borne. Le premier dossier garde ses données sans courant ; le second peut être en mémoire.</summary>
internal sealed class TerminalFiles(IOptions<TerminalOptions> options)
{
    private readonly string _data = options.Value.DataDirectory;
    private readonly string _runtime = options.Value.RuntimeDirectory.Length > 0 ? options.Value.RuntimeDirectory : options.Value.DataDirectory;

    /// <summary>Jeton, certificat et clé privée.</summary>
    public string Identity => Path.Combine(_data, "identity.json");
    /// <summary>Journal, compteurs des cartes et listes signées.</summary>
    public string Memory => Path.Combine(_data, "terminal.db");
    /// <summary>Cartes virtuelles déjà vues (simulation).</summary>
    public string Cards => Path.Combine(_data, "cards");
    /// <summary>État de la borne, relu par <c>janus-terminal status</c>.</summary>
    public string Status => Path.Combine(_runtime, "status.json");
    /// <summary>Position écrite par le véhicule.</summary>
    public string Boarding => Path.Combine(_runtime, "boarding.json");
    /// <summary>Carte posée par <c>janus-terminal tap</c> (simulation).</summary>
    public string Field => Path.Combine(_runtime, "field");

    /// <summary>
    /// Remplace un fichier d'un seul coup : un lecteur voit l'ancien ou le nouveau, jamais un morceau. Seul le compte de la borne peut le lire.
    /// </summary>
    /// <param name="path">Fichier.</param>
    /// <param name="content">Nouveau contenu.</param>
    /// <param name="durable">Attendre que le disque l'ait écrit.</param>
    /// <param name="shared">Lisible aussi par le groupe de la borne (état, sans secret).</param>
    public static void Replace(string path, string content, bool durable, bool shared = false)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
            Directory.CreateDirectory(directory);
        var temporary = path + ".new";
        var stream = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            stream.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | (shared ? UnixFileMode.GroupRead : UnixFileMode.None);
        using (var file = new FileStream(temporary, stream))
        {
            file.Write(System.Text.Encoding.UTF8.GetBytes(content));
            file.Flush(flushToDisk: durable);
        }
        File.Move(temporary, path, overwrite: true);
    }
}
