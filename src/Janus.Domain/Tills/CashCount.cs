using System.Globalization;

namespace Janus.Domain.Tills;

/// <summary>Comptage des espèces, coupure par coupure. Le total est calculé ici, jamais repris de l'écran.</summary>
public static class CashCount
{
    /// <summary>Billets et pièces tunisiens en cours, en millimes.</summary>
    public static IReadOnlyList<int> Denominations { get; } = [50_000, 20_000, 10_000, 5_000, 2_000, 1_000, 500, 200, 100, 50, 20, 10, 5];

    /// <summary>Nombre maximal d'une même coupure.</summary>
    public const int MaxPieces = 100_000;

    /// <summary>
    /// Total et écriture normalisée d'un comptage. Retourne faux pour une coupure inconnue, répétée, ou un nombre négatif ou absurde.
    /// </summary>
    public static bool TryRead(IReadOnlyDictionary<int, int>? pieces, out long total, out string text)
    {
        total = 0;
        text = "";
        if (pieces is null || pieces.Any(p => !Denominations.Contains(p.Key) || p.Value is < 0 or > MaxPieces))
            return false;
        var present = pieces.Where(p => p.Value > 0).OrderByDescending(p => p.Key).ToArray();
        total = present.Sum(p => (long)p.Key * p.Value);
        text = string.Join(',', present.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}x{p.Value}")));
        return true;
    }
}
