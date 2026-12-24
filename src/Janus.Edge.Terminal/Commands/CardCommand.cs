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
        Console.WriteLine($"Posez une carte sur {field.ReaderName}…");
        for (var waited = TimeSpan.Zero; waited < Patience; waited += TimeSpan.FromMilliseconds(200))
        {
            if (field.Identify() is { } card)
            {
                Console.WriteLine($"Numéro : {card.Uid}");
                Console.WriteLine($"Modèle : {card.Model ?? "autre carte sans contact"}");
                Console.WriteLine($"ATR    : {card.Atr}");
                if (card.Uid.Length == 8 && card.Uid.StartsWith("08", StringComparison.Ordinal))
                    Console.WriteLine("Ce numéro change à chaque lecture (téléphone, ou carte réglée ainsi).");
                return 0;
            }
            await Task.Delay(200);
        }
        Console.Error.WriteLine("Aucune carte lue.");
        return 1;
    }
}
