using System.Security.Cryptography;

namespace Janus.Api.Configuration;

/// <summary>Réglages des comptes nominatifs (ADR-011), lus et vérifiés au démarrage.</summary>
/// <param name="SecretKey">Clé AES-256 qui chiffre les secrets du second facteur.</param>
/// <param name="SecondFactorRequired">Second facteur exigé pour les rôles sensibles.</param>
/// <param name="AdminTokenEnabled">Le jeton d'administration de configuration authentifie encore.</param>
/// <param name="DemoPassword">Mot de passe des comptes de démonstration (Development seulement) ; null : aucun compte créé.</param>
public sealed record AccountsSettings(byte[] SecretKey, bool SecondFactorRequired, bool AdminTokenEnabled, string? DemoPassword);

/// <summary>Lecture fail-fast des réglages des comptes.</summary>
public static class AccountsConfiguration
{
    /// <summary>Clé de configuration de la clé de chiffrement (32 octets en base64).</summary>
    public const string SecretKeyName = "Accounts:SecretKey";
    /// <summary>Clé de configuration du jeton d'administration.</summary>
    public const string AdminTokenEnabledName = "AdminAuth:Enabled";

    private const int SecretKeyBytes = 32;

    /// <summary>
    /// Lit les réglages. Hors Development, une clé absente arrête le démarrage, un second facteur désactivé aussi, et un mot de
    /// passe de démonstration est refusé : aucun compte de démonstration ne peut exister en production.
    /// </summary>
    public static AccountsSettings Read(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var isDev = environment.IsDevelopment();
        var secondFactorRequired = configuration.GetValue("Accounts:SecondFactorRequired", !isDev);
        var demoPassword = configuration["Accounts:DemoPassword"];
        if (!isDev && !secondFactorRequired)
            throw new InvalidOperationException("Production configuration error: 'Accounts:SecondFactorRequired' cannot be false in non-development environments.");
        if (!isDev && !string.IsNullOrWhiteSpace(demoPassword))
            throw new InvalidOperationException("Production configuration error: 'Accounts:DemoPassword' is accepted in Development only.");
        return new AccountsSettings(
            ReadSecretKey(configuration, isDev),
            secondFactorRequired,
            IsAdminTokenEnabled(configuration),
            string.IsNullOrWhiteSpace(demoPassword) ? null : demoPassword.Trim());
    }

    /// <summary>Le jeton d'administration de configuration authentifie (oui par défaut, coupé dès que les comptes suffisent).</summary>
    public static bool IsAdminTokenEnabled(IConfiguration configuration) => configuration.GetValue(AdminTokenEnabledName, true);

    private static byte[] ReadSecretKey(IConfiguration configuration, bool isDev)
    {
        var text = configuration[SecretKeyName];
        if (string.IsNullOrWhiteSpace(text))
        {
            // En Development, une clé fixe et publique : le second facteur de démonstration survit à un redémarrage.
            return isDev
                ? SHA256.HashData("janus:development:accounts:secret-key"u8)
                : throw new InvalidOperationException($"Production configuration error: '{SecretKeyName}' must be a base64 key of {SecretKeyBytes} random bytes in non-development environments.");
        }
        var buffer = new byte[SecretKeyBytes + 3];
        if (!Convert.TryFromBase64String(text.Trim(), buffer, out var length) || length != SecretKeyBytes)
            throw new InvalidOperationException($"Configuration error: '{SecretKeyName}' must be a base64 key of exactly {SecretKeyBytes} bytes.");
        return buffer[..SecretKeyBytes];
    }
}
