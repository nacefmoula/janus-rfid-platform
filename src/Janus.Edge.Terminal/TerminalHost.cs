using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Storage;
using Janus.Edge.Terminal.Hardware;
using Janus.Edge.Terminal.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Systemd;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal;

/// <summary>Assemblage du programme : réglages, matériel choisi, mémoire durable, services.</summary>
internal static class TerminalHost
{
    /// <summary>Réglages de cette machine, écrits à l'installation.</summary>
    private const string MachineSettings = "/etc/janus-terminal/appsettings.json";

    /// <summary>Variable qui désigne un autre fichier de réglages, pour essayer une borne sans l'installer.</summary>
    private const string SettingsVariable = "JANUS_TERMINAL_SETTINGS";

    /// <summary>Construit le programme sans le démarrer.</summary>
    /// <exception cref="SettingsException">Fichier de réglages absent ou illisible.</exception>
    public static IHost Build(string[] args, Action<HostApplicationBuilder>? configure = null)
    {
        // Les réglages se lisent une fois : pas de surveillance de fichiers sur une borne.
        var defaults = new ConfigurationManager();
        defaults.AddInMemoryCollection(new Dictionary<string, string?> { ["hostBuilder:reloadConfigOnChange"] = "false" });
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, Configuration = defaults, ContentRootPath = AppContext.BaseDirectory });
        AddMachineSettings(builder.Configuration);

        // La détection de la bibliothèque regarde le programme parent, que le service durci ne voit pas (ProtectProc) : le canal que
        // systemd ouvre pour ses services suffit à le reconnaître.
        if (Environment.GetEnvironmentVariable("NOTIFY_SOCKET") is { Length: > 0 })
        {
            builder.Logging.AddSystemdConsole();
            builder.Services.AddSingleton<ISystemdNotifier, Supervisor>();
            builder.Services.AddSingleton<IHostLifetime, SystemdLifetime>();
        }
        builder.Services.AddOptions<TerminalOptions>().ValidateOnStart();
        builder.Services.AddSingleton<IConfigureOptions<TerminalOptions>, TerminalOptionsReader>();
        builder.Services.AddSingleton<IValidateOptions<TerminalOptions>, TerminalOptionsValidator>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<TerminalFiles>();
        builder.Services.AddSingleton<TerminalHealth>();
        builder.Services.AddSingleton<PlatformConnection>(sp => new PlatformConnection(
            sp.GetRequiredService<IOptions<TerminalOptions>>(), sp.GetRequiredService<TerminalFiles>(), sp.GetRequiredService<TerminalHealth>(), sp.GetService<Func<Identity.EquipmentIdentity?, HttpMessageHandler>>()));
        builder.Services.AddSingleton<ITerminalHardware, SimulatedHardware>();
        builder.Services.AddSingleton<FileVehicle>();
        builder.Services.AddSingleton<IVehicle>(sp => sp.GetRequiredService<FileVehicle>());
        builder.Services.AddSingleton<PassageBell>();
        builder.Services.AddSingleton(sp => SqliteEdgeStore.Open(sp.GetRequiredService<TerminalFiles>().Memory, sp.GetRequiredService<IOptions<TerminalOptions>>().Value.Code));
        builder.Services.AddSingleton<IEventJournal>(sp => sp.GetRequiredService<SqliteEdgeStore>().Journal);
        builder.Services.AddSingleton<IPassJournal>(sp => sp.GetRequiredService<SqliteEdgeStore>().Passes);
        builder.Services.AddSingleton<ICardCounterHistory>(sp => sp.GetRequiredService<SqliteEdgeStore>().CounterHistory);
        builder.Services.AddSingleton(sp => new EdgeLists(
            sp.GetRequiredService<SqliteEdgeStore>().Lists, () => sp.GetRequiredService<PlatformConnection>().ListsPublicKey,
            sp.GetRequiredService<IOptions<TerminalOptions>>().Value.Organization, sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<FileVehicle>());
        builder.Services.AddHostedService<PassageService>();
        builder.Services.AddHostedService<PassService>();
        builder.Services.AddHostedService<SyncService>();
        builder.Services.AddHostedService<StatusService>();
        configure?.Invoke(builder);
        return builder.Build();
    }

    /// <summary>
    /// Reprend l'identité et les dernières listes gardées, avant le premier passage : une borne rallumée sans réseau est en service
    /// aussitôt.
    /// </summary>
    public static void Resume(IServiceProvider services)
    {
        services.GetRequiredService<TerminalFiles>().CleanUp();
        var platform = services.GetRequiredService<PlatformConnection>();
        if (!platform.Load())
            return;
        var lists = services.GetRequiredService<EdgeLists>();
        var health = services.GetRequiredService<TerminalHealth>();
        try
        {
            services.GetRequiredService<SqliteEdgeStore>().ResumeAfter(platform.Identity!.LastSequence);
        }
        catch (JournalUnavailableException ex)
        {
            health.Disk(Problem.Of(ex)); // disque plein : la borne démarre et le dit ; les échanges recommenceront
        }
        if (lists.Restore())
            health.Lists(DateTimeOffset.FromUnixTimeSeconds(lists.Current!.IssuedAt));
        else if (lists.RestoreRefusal is { } refusal)
            health.ListsRefused(Problem.Of(refusal));
    }

    // Avant les variables d'environnement, qui gardent le dernier mot.
    private static void AddMachineSettings(ConfigurationManager configuration)
    {
        var chosen = Environment.GetEnvironmentVariable(SettingsVariable);
        var path = Path.GetFullPath(chosen ?? MachineSettings);
        if (chosen is not null && !File.Exists(path))
            throw new SettingsException($"Le fichier de réglages {path} n'existe pas (variable {SettingsVariable}).");
        var machine = new JsonConfigurationSource { Path = path, Optional = true, ReloadOnChange = false };
        machine.ResolveFileProvider();
        IList<IConfigurationSource> sources = configuration.Sources;
        var variables = sources.ToList().FindLastIndex(s => s is EnvironmentVariablesConfigurationSource);
        try
        {
            sources.Insert(Math.Max(variables, 0), machine);
        }
        catch (InvalidDataException ex)
        {
            var line = (ex.InnerException?.InnerException as System.Text.Json.JsonException ?? ex.InnerException as System.Text.Json.JsonException)?.LineNumber;
            throw new SettingsException($"Le fichier de réglages {path} n'est pas du JSON valable{(line is { } n ? $" (ligne {n + 1})" : "")}.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException($"Le fichier de réglages {path} ne peut pas être lu : {ex.Message}", ex);
        }
    }
}
