using System.Globalization;

namespace Janus.Api.Configuration;

/// <summary>Réglages de l'identité des équipements (ADR-012), lus et vérifiés au démarrage.</summary>
/// <param name="Required">Un équipement sans certificat client ne peut que demander le sien.</param>
/// <param name="AuthorityCertificatePath">Certificat de l'autorité des équipements (PEM) ; null : autorité de Development, en mémoire.</param>
/// <param name="AuthorityKeyPath">Clé privée de cette autorité (PEM).</param>
/// <param name="ListSigningKeyPath">Clé privée ECDSA P-256 qui signe les listes des bornes (PEM) ; null : clé de Development, en mémoire.</param>
/// <param name="CertificateLifetimeDays">Durée de validité d'un certificat d'équipement.</param>
public sealed record EquipmentTlsSettings(
    bool Required, string? AuthorityCertificatePath, string? AuthorityKeyPath, string? ListSigningKeyPath, int CertificateLifetimeDays);

/// <summary>Lecture fail-fast de l'identité des équipements.</summary>
public static class EquipmentTlsConfiguration
{
    /// <summary>Clé de configuration de l'exigence du certificat.</summary>
    public const string RequiredName = "EquipmentTls:Required";

    /// <summary>Durée de validité par défaut d'un certificat, en jours.</summary>
    public const int DefaultLifetimeDays = 90;

    /// <summary>Durée de validité maximale d'un certificat, en jours.</summary>
    public const int MaxLifetimeDays = 397;

    /// <summary>
    /// Lit les réglages. Hors Development, le certificat est exigé sauf réglage contraire explicite, et les fichiers de l'autorité et
    /// de la signature des listes doivent exister : une clé tirée en mémoire ne survivrait pas à un redémarrage.
    /// </summary>
    public static EquipmentTlsSettings Read(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var isDev = environment.IsDevelopment();
        var required = ReadRequired(configuration, isDev);
        var certificate = ReadPath(configuration, "EquipmentTls:AuthorityCertificatePath");
        var key = ReadPath(configuration, "EquipmentTls:AuthorityKeyPath");
        var listKey = ReadPath(configuration, "EquipmentTls:ListSigningKeyPath");
        if (certificate is null != key is null)
            throw new InvalidOperationException("Configuration error: 'EquipmentTls:AuthorityCertificatePath' and 'EquipmentTls:AuthorityKeyPath' go together.");
        if (!isDev && (certificate is null || listKey is null) && required)
            throw new InvalidOperationException("Production configuration error: 'EquipmentTls:AuthorityCertificatePath', 'EquipmentTls:AuthorityKeyPath' and 'EquipmentTls:ListSigningKeyPath' must name PEM files in non-development environments.");
        return new EquipmentTlsSettings(required, certificate, key, listKey, ReadLifetime(configuration));
    }

    private static bool ReadRequired(IConfiguration configuration, bool isDev)
    {
        var text = configuration[RequiredName];
        if (string.IsNullOrWhiteSpace(text))
            return !isDev;
        return bool.TryParse(text.Trim(), out var required)
            ? required
            : throw new InvalidOperationException($"Configuration error: '{RequiredName}' must be true or false.");
    }

    private static string? ReadPath(IConfiguration configuration, string name)
    {
        var path = configuration[name]?.Trim();
        if (string.IsNullOrEmpty(path))
            return null;
        return File.Exists(path) ? path : throw new InvalidOperationException($"Configuration error: the file named by '{name}' does not exist or cannot be read.");
    }

    private static int ReadLifetime(IConfiguration configuration)
    {
        var text = configuration["EquipmentTls:CertificateLifetimeDays"];
        if (string.IsNullOrWhiteSpace(text))
            return DefaultLifetimeDays;
        return int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days is >= 1 and <= MaxLifetimeDays
            ? days
            : throw new InvalidOperationException($"Configuration error: 'EquipmentTls:CertificateLifetimeDays' must be an integer between 1 and {MaxLifetimeDays}.");
    }
}
