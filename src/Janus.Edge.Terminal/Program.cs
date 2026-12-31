using System.Security.Cryptography;
using Janus.Edge.Hardware;
using Janus.Edge.Terminal.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal;

/// <summary>Point d'entrée : une commande, un code de sortie.</summary>
internal static class TerminalProgram
{
    /// <summary>Réglages à corriger (EX_CONFIG) : systemd ne redémarre pas la borne en boucle pour cela.</summary>
    private const int BadSettings = 78;

    private const string Help = """
        janus-terminal : programme de la borne JANUS

          run                  Met la borne en service (par défaut).
          enroll [--replace]   Échange la clé affichée dans « Équipements » contre l'identité de la borne. La clé se lit sur l'entrée
                               standard. --replace : nouvelle clé pour une borne qui a déjà une identité, même en marche.
          check                Vérifie les réglages, l'identité, la plateforme, l'horloge et le lecteur.
          status               Affiche l'état de la borne en marche.
          card [LECTEUR]       Identifie la prochaine carte posée sur le lecteur PC/SC.
          tap NUMÉRO           Pose une carte simulée sur la borne en marche.
          scan                 Montre un code QR à la borne en marche ; le texte du code se lit sur l'entrée standard.

        Codes de sortie : 0 réussi (status : borne en service), 1 échec, 2 commande mal écrite, 3 carte ou titre refusé, 78 réglages à corriger.

        Réglages : /etc/janus-terminal/appsettings.json, ou le fichier désigné par JANUS_TERMINAL_SETTINGS, ou des variables
        Terminal__Code, Terminal__Platform…
        """;

    internal static async Task<int> Main(string[] args)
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
                case "enroll" when args.Length == 1 || (args.Length == 2 && args[1] == "--replace"):
                    return await EnrollCommand.RunAsync(replace: args.Length == 2);
                case "check" when args.Length == 1:
                    return await CheckCommand.RunAsync();
                case "status" when args.Length == 1:
                    return StatusCommand.Run();
                case "card":
                    return await CardCommand.RunAsync(args.Length > 1 ? string.Join(' ', args[1..]) : null);
                case "tap" when args.Length > 1:
                    return await TapCommand.RunAsync(string.Concat(args[1..]));
                case "scan" when args.Length == 1:
                    return await ScanCommand.RunAsync();
                default:
                    await Console.Out.WriteLineAsync(Help);
                    return command is "help" or "--help" or "-h" ? 0 : 2;
            }
        }
        catch (OptionsValidationException ex)
        {
            await Console.Error.WriteLineAsync("Réglages à corriger :");
            foreach (var failure in ex.Failures)
                await Console.Error.WriteLineAsync($"  - {failure}");
            return BadSettings;
        }
        catch (SettingsException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message);
            return BadSettings;
        }
        catch (Exception ex) when (ex is JournalUnavailableException or CardReaderUnavailableException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            await Console.Error.WriteLineAsync($"{(command == "run" ? "La borne ne peut pas démarrer" : "Commande impossible")} : {Problem.Of(ex)}");
            return 1;
        }
    }
}
