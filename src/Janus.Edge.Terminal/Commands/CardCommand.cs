using Janus.Edge.PcSc;

namespace Janus.Edge.Terminal.Commands;

/// <summary>Premier essai d'un lecteur et d'une carte, sans réglage ni plateforme.</summary>
internal static class CardCommand
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public static async Task<int> RunAsync(string? readerName)
    {
        using var field = new PcScCardField(readerName);
        field.ReadUid(); // un lecteur absent se dit tout de suite
        await Console.Out.WriteLineAsync($"Posez une carte sur {field.ReaderName}…");
        for (var waited = TimeSpan.Zero; waited < Patience; waited += TimeSpan.FromMilliseconds(200))
        {
            if (field.Identify() is { } card)
            {
                await Console.Out.WriteLineAsync($"Numéro : {card.Uid}");
                await Console.Out.WriteLineAsync($"Modèle : {card.Model ?? "autre carte sans contact"}");
                await Console.Out.WriteLineAsync($"ATR    : {card.Atr}");
                if (card.Uid.Length == 8 && card.Uid.StartsWith("08", StringComparison.Ordinal))
                    await Console.Out.WriteLineAsync("Ce numéro change à chaque lecture (téléphone, ou carte réglée ainsi).");
                return 0;
            }
            await Task.Delay(200);
        }
        await Console.Error.WriteLineAsync("Aucune carte lue.");
        return 1;
    }
}
