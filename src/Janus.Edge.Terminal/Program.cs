using System.Security.Cryptography;
using Janus.Edge.Hardware;
using Janus.Edge.Terminal.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal;

/// <summary>Point d'entrée : une commande, un code de sortie.</summary>
internal static class TerminalProgram
{
    private const string Help = """
        janus-terminal : programme de la borne JANUS

          run       Met la borne en service (par défaut).
          enroll    Échange la clé affichée dans « Équipements » contre l'identité de la borne. La clé se lit sur l'entrée standard.
          check     Vérifie les réglages, l'identité, la plateforme, l'horloge et le lecteur.
          status    Affiche l'état de la borne en marche. Code de sortie 0 si elle est en service.
          card      Identifie la prochaine carte posée sur le lecteur PC/SC.
          tap UID   Pose une carte simulée sur la borne en marche.

        Réglages : /etc/janus-terminal/appsettings.json, ou le fichier désigné par JANUS_TERMINAL_SETTINGS, ou des variables
        Terminal__Code, Terminal__Platform…
        """;

    private static async Task<int> Main(string[] args)
    {
        var command = args.Length > 0 ? args[0] : "run";
        try
        {
            switch (command)
            {
                case "run":
                    using (var host = TerminalHost.Build(args[Math.Min(args.Length, 1)..]))
                    {
                        TerminalHost.Resume(host.Services);
                        await host.RunAsync();
                    }
                    return 0;
                case "enroll":
                    return await EnrollCommand.RunAsync();
                case "check":
                    return await CheckCommand.RunAsync();
                case "status":
                    return StatusCommand.Run();
                case "card":
                    return await CardCommand.RunAsync(args.Length > 1 ? args[1] : null);
                case "tap" when args.Length == 2:
                    return await TapCommand.RunAsync(args[1]);
                default:
                    Console.WriteLine(Help);
                    return command is "help" or "--help" or "-h" ? 0 : 2;
            }
        }
        catch (OptionsValidationException ex)
        {
            Console.Error.WriteLine("Réglages incomplets :");
            foreach (var failure in ex.Failures)
                Console.Error.WriteLine($"  - {failure}");
            return 78; // EX_CONFIG : systemd ne redémarre pas la borne en boucle pour cela
        }
        catch (Exception ex) when (ex is JournalUnavailableException or InvalidDataException or CardReaderUnavailableException or CryptographicException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"La borne ne peut pas démarrer : {ex.Message}");
            return 1;
        }
    }
}
