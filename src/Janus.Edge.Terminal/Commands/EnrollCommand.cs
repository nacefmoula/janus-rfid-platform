using System.Text;
using Janus.Edge.Upload;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Commands;

/// <summary>Mise en service : la clé d'enrôlement devient une identité que la borne garde et renouvelle seule.</summary>
internal static class EnrollCommand
{
    public static async Task<int> RunAsync(bool replace, Action<HostApplicationBuilder>? configure = null)
    {
        using var host = TerminalHost.Build([], configure);
        var options = host.Services.GetRequiredService<IOptions<TerminalOptions>>().Value;
        var files = host.Services.GetRequiredService<TerminalFiles>();
        if (File.Exists(files.Identity) && !replace)
        {
            await Console.Error.WriteLineAsync($"Cette borne a déjà une identité ({files.Identity}). Pour la remplacer, demandez une nouvelle clé dans « Équipements », puis lancez « janus-terminal enroll --replace ».");
            return 1;
        }

        // Jamais en argument : il resterait dans l'historique et la liste des programmes.
        if (!Console.IsInputRedirected)
            await Console.Out.WriteAsync($"Clé de {options.Code} : ");
        var key = Console.IsInputRedirected ? (await Console.In.ReadLineAsync())?.Trim() : ReadHidden();
        if (string.IsNullOrEmpty(key))
        {
            await Console.Error.WriteLineAsync("Aucune clé reçue.");
            return 1;
        }
        var platform = host.Services.GetRequiredService<PlatformConnection>();
        try
        {
            await platform.EnrollAsync(key, CancellationToken.None);
        }
        catch (EdgePlatformUnavailableException ex)
        {
            var problem = Problem.Of(ex);
            await Console.Error.WriteLineAsync(problem == Problem.Unreachable
                ? $"{options.Platform} ne répond pas : vérifiez l'adresse, le port (8444, ou 4444 en local) et le réseau. ({ex.InnerException?.Message ?? ex.Message})"
                : problem);
            return 1;
        }
        catch (WrongKeyException ex)
        {
            await Console.Error.WriteLineAsync(Problem.Of(ex));
            return 1;
        }
        catch (EdgePlatformException ex)
        {
            await Console.Error.WriteLineAsync(ex.StatusCode is 401 or 403
                ? "Clé refusée : elle a expiré, elle a déjà servi, ou ce n'est pas celle de cette borne. Demandez-en une nouvelle dans « Équipements »."
                : Problem.Of(ex));
            return 1;
        }
        await Console.Out.WriteLineAsync($"{options.Code} a son identité, valable jusqu'au {platform.Identity!.ExpiresAt.ToLocalTime():yyyy-MM-dd} ; elle la renouvellera seule. Si la borne n'est pas encore en marche, démarrez-la.");
        return 0;
    }

    private static string ReadHidden()
    {
        var key = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } pressed)
        {
            if (pressed.Key == ConsoleKey.Backspace && key.Length > 0)
                key.Length--;
            else if (!char.IsControl(pressed.KeyChar))
                key.Append(pressed.KeyChar);
        }
        Console.WriteLine();
        return key.ToString().Trim();
    }
}
