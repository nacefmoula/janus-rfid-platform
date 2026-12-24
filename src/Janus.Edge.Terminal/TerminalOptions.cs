using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal;

/// <summary>Matériel de la borne.</summary>
public enum HardwareKind
{
    /// <summary>Pas choisi : la borne ne démarre pas.</summary>
    None = 0,
    /// <summary>Tout est simulé ; la commande <c>tap</c> pose une carte.</summary>
    Simulated,
    /// <summary>
    /// Vrai lecteur PC/SC, cartes simulées : n'importe quelle carte sans contact posée sur le lecteur ouvre la carte virtuelle qui porte
    /// son numéro. Montre le matériel, ne prouve pas la carte : essais seulement.
    /// </summary>
    SimulatedCards
}

/// <summary>Réglages de la borne : section <c>Terminal</c>, ou variables <c>Terminal__…</c>.</summary>
public sealed class TerminalOptions
{
    /// <summary>Nom de la section.</summary>
    public const string SectionName = "Terminal";

    /// <summary>Code de la borne, donné à son enrôlement.</summary>
    public string Code { get; set; } = "";
    /// <summary>Code de sa société.</summary>
    public string Organization { get; set; } = "";
    /// <summary>Adresse de la plateforme pour les équipements, par exemple <c>https://janus.example:8444</c>.</summary>
    public string Platform { get; set; } = "";
    /// <summary>Certificat (PEM) de l'autorité du serveur ; vide : autorités de la machine.</summary>
    public string ServerAuthority { get; set; } = "";
    /// <summary>Fichier qui contient la clé d'enrôlement, lu tant que la borne n'a pas d'identité ; vide : commande <c>enroll</c>.</summary>
    public string EnrollmentKeyFile { get; set; } = "";
    /// <summary>Dossier de la borne : identité, journal, listes. Il doit garder ses données sans courant.</summary>
    public string DataDirectory { get; set; } = "";
    /// <summary>Dossier de l'état et de la carte simulée, en mémoire de préférence ; vide : <see cref="DataDirectory"/>. Seule la borne y écrit.</summary>
    public string RuntimeDirectory { get; set; } = "";
    /// <summary>Position écrite par le logiciel de bord, dans un dossier à lui ; vide : aucune, la ligne et la section par défaut servent.</summary>
    public string BoardingFile { get; set; } = "";
    /// <summary>Matériel.</summary>
    public HardwareKind Hardware { get; set; }
    /// <summary>Partie du nom du lecteur PC/SC ; vide : premier lecteur sans contact.</summary>
    public string ReaderName { get; set; } = "";
    /// <summary>Ligne par défaut du véhicule.</summary>
    public string Line { get; set; } = "";
    /// <summary>Section par défaut du véhicule.</summary>
    public string Section { get; set; } = "";
    /// <summary>Âge maximal de la position écrite par le véhicule ; au-delà, la ligne et la section par défaut servent.</summary>
    public TimeSpan MaxBoardingAge { get; set; } = TimeSpan.FromMinutes(15);
    /// <summary>Intervalle entre deux lectures du champ.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(50);
    /// <summary>Intervalle entre deux demandes de listes et deux envois sans passage (ADR-010 §5 : 60 s).</summary>
    public TimeSpan SyncInterval { get; set; } = TimeSpan.FromSeconds(60);
    /// <summary>Durée pendant laquelle un passage reçu par la plateforme reste au journal.</summary>
    public TimeSpan SentRetention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Réglages mal écrits, trouvés à la lecture.</summary>
    internal List<string> Mistakes { get; } = [];
}

/// <summary>
/// Lecture des réglages. Celle de .NET s'arrête à la première erreur, en anglais ; un technicien devant un bus a besoin de toutes, avec
/// le nom de chaque réglage.
/// </summary>
internal sealed class TerminalOptionsReader(IConfiguration configuration) : IConfigureOptions<TerminalOptions>
{
    public void Configure(TerminalOptions options)
    {
        var known = typeof(TerminalOptions).GetProperties().ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var setting in configuration.GetSection(TerminalOptions.SectionName).GetChildren())
        {
            var name = $"{TerminalOptions.SectionName}:{setting.Key}";
            var value = setting.Value?.Trim() ?? "";
            if (!known.TryGetValue(setting.Key, out var property) || setting.GetChildren().Any())
                options.Mistakes.Add($"{name} n'existe pas : vérifiez son orthographe.");
            else if (property.PropertyType == typeof(string))
                property.SetValue(options, value);
            else if (value.Length == 0)
                continue;
            else if (property.PropertyType == typeof(TimeSpan) && TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var duration))
                property.SetValue(options, duration);
            else if (property.PropertyType == typeof(TimeSpan))
                options.Mistakes.Add($"{name} : « {value} » n'est pas une durée. Écrivez-la heures:minutes:secondes, par exemple 00:01:00.");
            else if (!int.TryParse(value, CultureInfo.InvariantCulture, out _) && Enum.TryParse<HardwareKind>(value, ignoreCase: true, out var hardware) && hardware != HardwareKind.None)
                property.SetValue(options, hardware);
            else
                options.Mistakes.Add($"{name} : « {value} » n'existe pas. Écrivez Simulated ou SimulatedCards.");
        }
    }
}

/// <summary>Contrôle des réglages, avant tout démarrage.</summary>
internal sealed class TerminalOptionsValidator(IHostEnvironment environment) : IValidateOptions<TerminalOptions>
{
    public ValidateOptionsResult Validate(string? name, TerminalOptions options)
    {
        var errors = new List<string>(options.Mistakes);
        if (!OrganizationCodes.IsValidTerminalCode(options.Code))
            errors.Add("Terminal:Code manque ou n'est pas valable : recopiez le code affiché dans « Équipements », en majuscules.");
        if (!OrganizationCodes.IsValidOrganizationCode(options.Organization))
            errors.Add("Terminal:Organization manque ou n'est pas valable : c'est le code de la société, en majuscules.");
        if (!Uri.TryCreate(options.Platform, UriKind.Absolute, out var platform) || platform.Scheme != Uri.UriSchemeHttps || platform.UserInfo.Length > 0)
            errors.Add("Terminal:Platform manque ou n'est pas valable : l'adresse https:// des équipements, par exemple https://janus.example:8444.");
        if (options.ServerAuthority.Length > 0 && AuthorityMistake(options.ServerAuthority) is { } authority)
            errors.Add($"Terminal:ServerAuthority : {authority}");
        if (!Path.IsPathFullyQualified(options.DataDirectory))
            errors.Add("Terminal:DataDirectory manque ou n'est pas un chemin complet.");
        if (options.RuntimeDirectory.Length > 0 && !Path.IsPathFullyQualified(options.RuntimeDirectory))
            errors.Add("Terminal:RuntimeDirectory n'est pas un chemin complet.");
        if (options.BoardingFile.Length > 0 && !Path.IsPathFullyQualified(options.BoardingFile))
            errors.Add("Terminal:BoardingFile n'est pas un chemin complet.");
        if (!NetworkCodes.IsValid(options.Line) || !NetworkCodes.IsValid(options.Section))
            errors.Add("Terminal:Line et Terminal:Section manquent ou ne sont pas valables : la ligne et la section servies quand le véhicule ne dit rien, telles qu'écrites dans « Lignes ».");
        if (options.Hardware == HardwareKind.None && !options.Mistakes.Exists(m => m.Contains(nameof(options.Hardware), StringComparison.OrdinalIgnoreCase)))
            errors.Add("Terminal:Hardware manque : écrivez Simulated ou SimulatedCards.");
        else if (options.Hardware != HardwareKind.None && !environment.IsDevelopment())
            errors.Add("Terminal:Hardware : aucun pilote de vraie carte n'est installé, et une borne simulée ne démarre pas en production. Pour un essai : DOTNET_ENVIRONMENT=Development (docs/MISE_EN_SERVICE_BORNE.md).");
        if (options.PollInterval < TimeSpan.FromMilliseconds(10) || options.PollInterval > TimeSpan.FromSeconds(1))
            errors.Add("Terminal:PollInterval doit être entre 10 ms et 1 s.");
        if (options.SyncInterval < TimeSpan.FromSeconds(5) || options.SyncInterval > TimeSpan.FromHours(1))
            errors.Add("Terminal:SyncInterval doit être entre 5 s et 1 h.");
        if (options.SentRetention < TimeSpan.FromDays(1))
            errors.Add("Terminal:SentRetention doit être d'au moins un jour.");
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(ServiceDayClock.DefaultTimeZoneId, out _))
            errors.Add("Cette machine ne connaît pas les fuseaux horaires : sudo apt install tzdata.");
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static string? AuthorityMistake(string path)
    {
        if (!File.Exists(path))
            return $"le fichier {path} n'existe pas.";
        try
        {
            using var certificate = X509CertificateLoader.LoadCertificate(File.ReadAllBytes(path));
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return $"ce compte ne peut pas lire {path} (sudo chmod 644).";
        }
        catch (CryptographicException)
        {
            return $"{path} n'est pas un certificat (PEM).";
        }
    }
}

/// <summary>Fichier de réglages absent ou illisible.</summary>
internal sealed class SettingsException(string message, Exception? innerException = null) : Exception(message, innerException);
