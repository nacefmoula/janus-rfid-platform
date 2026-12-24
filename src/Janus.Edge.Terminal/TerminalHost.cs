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
    public static IHost Build(string[] args, Action<HostApplicationBuilder>? configure = null)
    {
        // Les réglages se lisent une fois : pas de surveillance de fichiers sur une borne.
        var defaults = new ConfigurationManager();
        defaults.AddInMemoryCollection(new Dictionary<string, string?> { ["hostBuilder:reloadConfigOnChange"] = "false" });
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, Configuration = defaults, ContentRootPath = AppContext.BaseDirectory });
        // Avant les variables d'environnement, qui gardent le dernier mot.
        var chosen = Environment.GetEnvironmentVariable(SettingsVariable);
        var machine = new JsonConfigurationSource { Path = Path.GetFullPath(chosen ?? MachineSettings), Optional = chosen is null, ReloadOnChange = false };
        machine.ResolveFileProvider();
        var variables = builder.Configuration.Sources.ToList().FindLastIndex(s => s is EnvironmentVariablesConfigurationSource);
        builder.Configuration.Sources.Insert(Math.Max(variables, 0), machine);

        // La détection de la bibliothèque regarde le programme parent, que le service durci ne voit pas (ProtectProc) : le canal que
        // systemd ouvre pour ses services suffit à le reconnaître.
        if (Environment.GetEnvironmentVariable("NOTIFY_SOCKET") is { Length: > 0 })
        {
            builder.Logging.AddSystemdConsole();
            builder.Services.AddSingleton<ISystemdNotifier, Supervisor>();
            builder.Services.AddSingleton<IHostLifetime, SystemdLifetime>();
        }
        builder.Services.AddOptions<TerminalOptions>().BindConfiguration(TerminalOptions.SectionName, binder => binder.ErrorOnUnknownConfiguration = true).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<TerminalOptions>, TerminalOptionsValidator>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<TerminalFiles>();
        builder.Services.AddSingleton<TerminalHealth>();
        builder.Services.AddSingleton<PlatformConnection>(sp => new PlatformConnection(
            sp.GetRequiredService<IOptions<TerminalOptions>>(), sp.GetRequiredService<TerminalFiles>(), sp.GetRequiredService<TerminalHealth>(), sp.GetService<Func<Identity.EquipmentIdentity?, HttpMessageHandler>>()));
        builder.Services.AddSingleton<ITerminalHardware, SimulatedHardware>();
        builder.Services.AddSingleton<IVehicle, FileVehicle>();
        builder.Services.AddSingleton<PassageBell>();
        builder.Services.AddSingleton(sp => SqliteEdgeStore.Open(sp.GetRequiredService<TerminalFiles>().Memory, sp.GetRequiredService<IOptions<TerminalOptions>>().Value.Code));
        builder.Services.AddSingleton<IEventJournal>(sp => sp.GetRequiredService<SqliteEdgeStore>().Journal);
        builder.Services.AddSingleton<ICardCounterHistory>(sp => sp.GetRequiredService<SqliteEdgeStore>().CounterHistory);
        builder.Services.AddSingleton(sp => new EdgeLists(
            sp.GetRequiredService<SqliteEdgeStore>().Lists, () => sp.GetRequiredService<PlatformConnection>().ListsPublicKey,
            sp.GetRequiredService<IOptions<TerminalOptions>>().Value.Organization, sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddHostedService<PassageService>();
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
        var enrolled = services.GetRequiredService<PlatformConnection>().Load();
        var lists = services.GetRequiredService<EdgeLists>();
        if (enrolled && lists.Restore())
            services.GetRequiredService<TerminalHealth>().Lists(DateTimeOffset.FromUnixTimeSeconds(lists.Current!.IssuedAt));
    }
}
