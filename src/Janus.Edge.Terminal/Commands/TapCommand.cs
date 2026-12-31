using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Commands;

/// <summary>Pose une carte simulée sur la borne en marche, puis dit ce qu'elle a répondu.</summary>
internal static class TapCommand
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan RemovalPause = Services.PassageService.RemovalDelay + TimeSpan.FromMilliseconds(200);

    public static async Task<int> RunAsync(string number)
    {
        // Comme il est écrit sur une carte ou à l'écran : espaces, tirets et deux-points sont permis.
        var cardUid = string.Concat(number.Where(c => c is not (' ' or '-' or ':'))).ToUpperInvariant();
        if (cardUid.Length is < 8 or > 20 || cardUid.Length % 2 != 0 || !cardUid.All(char.IsAsciiHexDigit))
        {
            await Console.Error.WriteLineAsync("Ce numéro ne convient pas : il faut 8 à 20 caractères, chiffres et lettres de A à F.");
            return 2;
        }
        using var host = TerminalHost.Build([]);
        if (host.Services.GetRequiredService<IOptions<TerminalOptions>>().Value.Hardware != HardwareKind.Simulated)
        {
            await Console.Error.WriteLineAsync("Cette borne a un vrai lecteur : posez-y une carte.");
            return 2;
        }
        var files = host.Services.GetRequiredService<TerminalFiles>();
        var before = TerminalSnapshot.Read(files.Status)?.LastPassage?.At;
        TerminalFiles.Replace(files.Field, cardUid, durable: false);
        try
        {
            for (var waited = TimeSpan.Zero; waited < Patience; waited += TimeSpan.FromMilliseconds(100))
            {
                if (TerminalSnapshot.Read(files.Status) is { LastPassage: { Qr: null } passage } && passage.At != before)
                {
                    await Console.Out.WriteLineAsync($"{(passage.Accepted ? "VERT " : "ROUGE")} {Problem.ReasonName(passage.Reason)} ({passage.Reason})  carte {passage.Card}");
                    return passage.Accepted ? 0 : 3;
                }
                await Task.Delay(100);
            }
        }
        finally
        {
            File.Delete(files.Field);
            // La borne voit la carte partir : la commande suivante sera une nouvelle présentation.
            await Task.Delay(RemovalPause);
        }
        await Console.Error.WriteLineAsync("La borne n'a pas répondu : est-elle en marche et en service ? (janus-terminal status)");
        return 1;
    }
}
