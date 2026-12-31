using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal;

/// <summary>
/// Fichiers de la borne. Le premier dossier garde ses données sans courant ; le second peut être en mémoire. Elle est seule à y écrire :
/// le logiciel de bord a son propre dossier (<see cref="TerminalOptions.BoardingFile"/>).
/// </summary>
internal sealed class TerminalFiles(IOptions<TerminalOptions> options)
{
    private const string Unfinished = ".new";
    // Plus récent, un fichier provisoire est peut-être celui que « enroll » écrit en ce moment.
    private static readonly TimeSpan Abandoned = TimeSpan.FromMinutes(1);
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
    /// <summary>Carte posée par <c>janus-terminal tap</c> (simulation).</summary>
    public string Field => Path.Combine(_runtime, "field");
    /// <summary>Code QR montré par <c>janus-terminal scan</c> (simulation).</summary>
    public string Code => Path.Combine(_runtime, "code");

    /// <summary>
    /// Remplace un fichier d'un seul coup : un lecteur voit l'ancien ou le nouveau, jamais un morceau. Seul le compte de la borne peut le
    /// lire. Le fichier provisoire a un nom imprévisible et doit être nouveau : un lien posé là par un autre programme n'est jamais suivi.
    /// </summary>
    /// <param name="path">Fichier.</param>
    /// <param name="content">Nouveau contenu.</param>
    /// <param name="durable">Attendre que le disque l'ait écrit.</param>
    /// <param name="shared">Lisible aussi par le groupe de la borne (état, sans secret).</param>
    public static void Replace(string path, string content, bool durable, bool shared = false)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
            Directory.CreateDirectory(directory);
        var temporary = $"{path}.{RandomNumberGenerator.GetHexString(12, lowercase: true)}{Unfinished}";
        var stream = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            stream.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | (shared ? UnixFileMode.GroupRead : UnixFileMode.None);
        try
        {
            using (var file = new FileStream(temporary, stream))
            {
                file.Write(System.Text.Encoding.UTF8.GetBytes(content));
                file.Flush(flushToDisk: durable);
            }
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    /// <summary>Le dossier des données accepte-t-il une écriture ? À vérifier avant une demande qu'on ne pourra pas refaire.</summary>
    /// <exception cref="IOException">Disque plein ou en lecture seule.</exception>
    public void CheckWritable()
    {
        var probe = Path.Combine(_data, "check");
        Replace(probe, "ok", durable: true);
        File.Delete(probe);
    }

    /// <summary>Retire les fichiers provisoires laissés par une coupure.</summary>
    public void CleanUp()
    {
        foreach (var directory in new[] { _data, _runtime, Cards }.Distinct().Where(Directory.Exists))
        {
            foreach (var left in Directory.EnumerateFiles(directory, "*" + Unfinished).Where(f => DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > Abandoned))
                File.Delete(left);
        }
    }
}
