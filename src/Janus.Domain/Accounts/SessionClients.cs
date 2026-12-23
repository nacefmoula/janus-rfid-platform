namespace Janus.Domain.Accounts;

/// <summary>
/// Application qui a ouvert une session (ADR-014). Une session du site vit dans un cookie ; une session mobile est liée à la clé d'un
/// téléphone et à une seule application, réservée à un seul rôle. L'une ne sert jamais à la place de l'autre.
/// </summary>
public static class SessionClients
{
    /// <summary>Le site, dans un navigateur.</summary>
    public const string Web = "WEB";
    /// <summary>Janus Contrôle, sur le téléphone d'un contrôleur.</summary>
    public const string Inspector = "CONTROLE";
    /// <summary>Janus Voyageur, sur le téléphone d'un voyageur.</summary>
    public const string Traveller = "VOYAGEUR";

    /// <summary>Longueur maximale du nom d'un appareil.</summary>
    public const int DeviceNameMaxLength = 60;
    /// <summary>Appareils connectés en même temps à un compte ; au-delà, le plus ancien est déconnecté.</summary>
    public const int MaxDevices = 5;

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Web, Inspector, Traveller];

    /// <summary>Application mobile demandée ; null si elle n'existe pas (le site n'en est pas une).</summary>
    public static string? NormalizeMobile(string? client)
    {
        var normalized = client?.Trim().ToUpperInvariant();
        return normalized is Inspector or Traveller ? normalized : null;
    }

    /// <summary>Seul rôle admis dans une application mobile.</summary>
    public static string RoleOf(string mobileClient) => mobileClient switch
    {
        Inspector => AccountRoles.Inspector,
        Traveller => AccountRoles.Traveller,
        _ => throw new ArgumentOutOfRangeException(nameof(mobileClient), mobileClient, "Not a mobile application.")
    };

    /// <summary>Durée totale : une journée de travail, ou trente jours pour un voyageur (NIST SP 800-63B-4, AAL1).</summary>
    public static TimeSpan AbsoluteTimeout(string client) => client == Traveller ? TimeSpan.FromDays(30) : SessionToken.AbsoluteTimeout;

    /// <summary>
    /// Durée sans activité. Un téléphone hors réseau n'appelle pas le serveur : seule la durée totale compte alors, et le verrou de
    /// l'écran protège l'appareil.
    /// </summary>
    public static TimeSpan IdleTimeout(string client) => client == Web ? SessionToken.IdleTimeout : AbsoluteTimeout(client);
}
