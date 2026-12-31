using Microsoft.Extensions.DependencyInjection;

namespace Janus.Edge.Terminal.Commands;

/// <summary>Montre un code QR à la borne en marche, puis dit ce qu'elle a répondu.</summary>
internal static class ScanCommand
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan RemovalPause = Services.PassService.RemovalDelay + TimeSpan.FromMilliseconds(200);

    public static async Task<int> RunAsync()
    {
        // Jamais en argument : un titre papier resterait dans l'historique, avec un nom.
        if (!Console.IsInputRedirected)
            await Console.Out.WriteAsync("Texte du code : ");
        var code = (await Console.In.ReadLineAsync())?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            await Console.Error.WriteLineAsync("Aucun code reçu.");
            return 2;
        }
        using var host = TerminalHost.Build([]);
        var files = host.Services.GetRequiredService<TerminalFiles>();
        var before = TerminalSnapshot.Read(files.Status)?.LastPassage?.At;
        TerminalFiles.Replace(files.Code, code, durable: false);
        try
        {
            for (var waited = TimeSpan.Zero; waited < Patience; waited += TimeSpan.FromMilliseconds(100))
            {
                if (TerminalSnapshot.Read(files.Status) is { LastPassage: { Qr: true } passage } && passage.At != before)
                {
                    await Console.Out.WriteLineAsync(
                        $"{(passage.Accepted ? "VERT " : "ROUGE")} {Problem.ReasonName(passage.Reason)} ({passage.Reason})  titre {passage.Card}{(passage.CheckPhoto == true ? "  regarder la photo" : "")}");
                    return passage.Accepted ? 0 : 3;
                }
                await Task.Delay(100);
            }
        }
        finally
        {
            File.Delete(files.Code);
            await Task.Delay(RemovalPause);
        }
        await Console.Error.WriteLineAsync("La borne n'a pas répondu : est-elle en marche et en service ? (janus-terminal status)");
        return 1;
    }
}
