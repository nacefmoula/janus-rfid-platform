using Janus.Domain.Network;
using Janus.Domain.Organizations;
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
    /// <summary>Fichier qui contient la clé d'enrôlement, lu une seule fois ; vide : commande <c>enroll</c>.</summary>
    public string EnrollmentKeyFile { get; set; } = "";
    /// <summary>Dossier de la borne : identité, journal, état. Il doit garder ses données sans courant.</summary>
    public string DataDirectory { get; set; } = "";
    /// <summary>Matériel.</summary>
    public HardwareKind Hardware { get; set; }
    /// <summary>Partie du nom du lecteur PC/SC ; vide : premier lecteur sans contact.</summary>
    public string ReaderName { get; set; } = "";
    /// <summary>Dossier des fichiers de passage (état, position, carte simulée), en mémoire de préférence ; vide : <see cref="DataDirectory"/>.</summary>
    public string RuntimeDirectory { get; set; } = "";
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
}

/// <summary>Contrôle des réglages, avant tout démarrage.</summary>
internal sealed class TerminalOptionsValidator(IHostEnvironment environment) : IValidateOptions<TerminalOptions>
{
    public ValidateOptionsResult Validate(string? name, TerminalOptions options)
    {
        var errors = new List<string>();
        if (!OrganizationCodes.IsValidTerminalCode(options.Code))
            errors.Add("Terminal:Code est obligatoire : le code affiché dans « Équipements ».");
        if (!OrganizationCodes.IsValidOrganizationCode(options.Organization))
            errors.Add("Terminal:Organization est obligatoire : le code de la société.");
        if (!Uri.TryCreate(options.Platform, UriKind.Absolute, out var platform) || platform.Scheme != Uri.UriSchemeHttps || platform.UserInfo.Length > 0)
            errors.Add("Terminal:Platform est obligatoire : l'adresse https:// des équipements, par exemple https://janus.example:8444.");
        if (options.ServerAuthority.Length > 0 && !File.Exists(options.ServerAuthority))
            errors.Add($"Terminal:ServerAuthority : le fichier {options.ServerAuthority} n'existe pas.");
        if (!Path.IsPathFullyQualified(options.DataDirectory))
            errors.Add("Terminal:DataDirectory doit être un chemin complet.");
        if (!NetworkCodes.IsValid(options.Line) || !NetworkCodes.IsValid(options.Section))
            errors.Add("Terminal:Line et Terminal:Section sont obligatoires : la ligne et la section servies quand le véhicule ne dit rien.");
        if (options.Hardware == HardwareKind.None || !Enum.IsDefined(options.Hardware))
            errors.Add("Terminal:Hardware est obligatoire : Simulated ou SimulatedCards.");
        else if (environment.IsProduction())
            errors.Add("Terminal:Hardware : aucun pilote de vraie carte n'est installé, et une borne simulée ne démarre pas en production (docs/MISE_EN_SERVICE_BORNE.md).");
        if (options.PollInterval < TimeSpan.FromMilliseconds(10) || options.PollInterval > TimeSpan.FromSeconds(1))
            errors.Add("Terminal:PollInterval doit être entre 10 ms et 1 s.");
        if (options.SyncInterval < TimeSpan.FromSeconds(5) || options.SyncInterval > TimeSpan.FromHours(1))
            errors.Add("Terminal:SyncInterval doit être entre 5 s et 1 h.");
        if (options.SentRetention < TimeSpan.FromDays(1))
            errors.Add("Terminal:SentRetention doit être d'au moins un jour.");
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
