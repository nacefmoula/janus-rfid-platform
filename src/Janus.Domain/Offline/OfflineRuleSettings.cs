namespace Janus.Domain.Offline;

/// <summary>
/// Paramètres de la règle de décision hors ligne (ADR-009 §2.3 et §3.2 à §3.3).
/// Les valeurs par défaut sont celles de l'annexe B du cahier des charges ; elles seront
/// fournies à la borne par la section <c>config</c> du paquet descendant (lot 6B).
/// </summary>
public sealed record OfflineRuleSettings
{
    /// <summary>Plafond par défaut du porte-monnaie de la carte : 50 TND (F-TIT-06).</summary>
    public const int DefaultWalletCapMillimes = 50_000;

    /// <summary>Valeurs de l'annexe B : anti-retour 60 s, correspondance 60 min, plafond 50 TND, listes valables 24 h.</summary>
    public static OfflineRuleSettings Default { get; } = new(
        antiPassbackWindow: TimeSpan.FromSeconds(60),
        transferWindow: TimeSpan.FromMinutes(60),
        walletCapMillimes: DefaultWalletCapMillimes,
        maxListAge: TimeSpan.FromHours(24));

    /// <summary>Crée un jeu de paramètres ; toutes les durées et le plafond doivent être strictement positifs.</summary>
    /// <param name="antiPassbackWindow">Fenêtre anti-retour, lue sur la carte, toutes bornes confondues.</param>
    /// <param name="transferWindow">Fenêtre de correspondance gratuite après un passage payant.</param>
    /// <param name="walletCapMillimes">Plafond du porte-monnaie de la carte.</param>
    /// <param name="maxListAge">Âge maximal des listes avant le mode dégradé.</param>
    public OfflineRuleSettings(TimeSpan antiPassbackWindow, TimeSpan transferWindow, int walletCapMillimes, TimeSpan maxListAge)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(antiPassbackWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(transferWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(walletCapMillimes);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxListAge, TimeSpan.Zero);
        AntiPassbackWindow = antiPassbackWindow;
        TransferWindow = transferWindow;
        WalletCapMillimes = walletCapMillimes;
        MaxListAge = maxListAge;
    }

    /// <summary>Fenêtre anti-retour (annexe B : 60 s).</summary>
    public TimeSpan AntiPassbackWindow { get; }
    /// <summary>Fenêtre de correspondance (F-TAR-05 : 60 min).</summary>
    public TimeSpan TransferWindow { get; }
    /// <summary>Plafond du porte-monnaie de la carte, en millimes (F-TIT-06 : 50 TND).</summary>
    public int WalletCapMillimes { get; }
    /// <summary>Âge maximal des listes avant le mode dégradé (annexe B : 24 h).</summary>
    public TimeSpan MaxListAge { get; }
}
