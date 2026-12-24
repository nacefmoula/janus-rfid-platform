using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Janus.Api.Tests;

public class JanusApiFactory : WebApplicationFactory<Program>
{
    public SimulatedTimeProvider SimulatedTime { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>Réglages propres à un test (écrasent les valeurs par défaut ci-dessous ; une valeur null retire le réglage).</summary>
    public Dictionary<string, string?> ExtraSettings { get; } = new();

    public static string TerminalToken => Environment.GetEnvironmentVariable("TERMINAL_DEMO_TOKEN") ?? "dev-terminal-token-change-me";
    public static string Terminal02Token => Environment.GetEnvironmentVariable("TERMINAL_02_TOKEN") ?? "dev-terminal-02-token-change-me";
    public static string AdminToken => Environment.GetEnvironmentVariable("ADMIN_DEMO_TOKEN") ?? "dev-admin-token-change-me";
    public static string ScrapeToken => Environment.GetEnvironmentVariable("METRICS_SCRAPE_TOKEN") ?? "dev-metrics-scrape-token-change-me";

    /// <summary>Clé des seconds facteurs (exigée hors Development), tirée au hasard à chaque exécution des tests.</summary>
    public static readonly string AccountsSecretKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    public string RuntimeConnectionString { get; private set; } = "";
    public string MigrationConnectionString { get; private set; } = "";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((context, config) =>
        {
            var dbConn = Environment.GetEnvironmentVariable("ConnectionStrings__JanusDb")
                ?? (Environment.GetEnvironmentVariable("POSTGRES_DB") != null
                    ? $"Host=localhost;Port=5433;Database={Environment.GetEnvironmentVariable("POSTGRES_DB")};Username={Environment.GetEnvironmentVariable("POSTGRES_RUNTIME_USER") ?? "janus_runtime"};Password={Environment.GetEnvironmentVariable("POSTGRES_RUNTIME_PASSWORD") ?? "local-dev-runtime-password-change-me"}"
                    : "Host=localhost;Port=5433;Database=janus_db;Username=janus_runtime;Password=local-dev-runtime-password-change-me");

            var migrationConn = Environment.GetEnvironmentVariable("ConnectionStrings__MigrationDb")
                ?? (Environment.GetEnvironmentVariable("POSTGRES_DB") != null
                    ? $"Host=localhost;Port=5433;Database={Environment.GetEnvironmentVariable("POSTGRES_DB")};Username={Environment.GetEnvironmentVariable("POSTGRES_USER") ?? "janus_app"};Password={Environment.GetEnvironmentVariable("POSTGRES_PASSWORD") ?? "local-dev-db-password-change-me"}"
                    : "Host=localhost;Port=5433;Database=janus_db;Username=janus_app;Password=local-dev-db-password-change-me");

            RuntimeConnectionString = dbConn;
            MigrationConnectionString = migrationConn;

            var termToken = Environment.GetEnvironmentVariable("TERMINAL_DEMO_TOKEN") ?? "dev-terminal-token-change-me";
            var term2Token = Environment.GetEnvironmentVariable("TERMINAL_02_TOKEN") ?? "dev-terminal-02-token-change-me";
            var adminToken = Environment.GetEnvironmentVariable("ADMIN_DEMO_TOKEN") ?? "dev-admin-token-change-me";
            var scrapeToken = Environment.GetEnvironmentVariable("METRICS_SCRAPE_TOKEN") ?? "dev-metrics-scrape-token-change-me";

            var dict = new Dictionary<string, string?>
            {
                ["ConnectionStrings:JanusDb"] = dbConn,
                ["ConnectionStrings:MigrationDb"] = migrationConn,
                ["TerminalAuth:DemoToken"] = termToken,
                ["TerminalAuth:Terminal2Token"] = term2Token,
                ["AdminAuth:DemoToken"] = adminToken,
                ["MetricsAuth:ScrapeToken"] = scrapeToken,
                // Clés de sceau de test : acceptées en Development seulement (les tests en Production les retirent d'office).
                ["CardSecurity:Mode"] = context.HostingEnvironment.IsDevelopment() ? "Simulation" : null,
                // Lot 7.2c : pas de purge automatique dans les tests (base partagée) ; les tests de la purge l'appellent
                // pour leur propre organisation, ou réactivent la tâche explicitement.
                ["Holders:PurgeIntervalHours"] = "0",
                // ADR-011 : clé des seconds facteurs (exigée hors Development) ; le serveur de test n'a pas d'adresse d'origine,
                // donc tous les tests d'une classe partagent la même fenêtre d'essais de connexion.
                ["Accounts:SecretKey"] = AccountsSecretKey,
                ["RateLimiting:LoginPermitLimit"] = "100000",
                ["RateLimiting:MobileLoginPermitLimit"] = "100000",
                ["RateLimiting:PasswordPermitLimit"] = "100000",
                // ADR-012 : les équipements de test travaillent avec leur seul jeton ; EquipmentIdentityTests exige les certificats.
                ["EquipmentTls:Required"] = "false"
            };
            foreach (var (key, value) in ExtraSettings)
            {
                dict[key] = value;
            }
            config.AddInMemoryCollection(dict);
        });

        builder.ConfigureServices(services =>
        {
            var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(TimeProvider));
            if (descriptor != null)
            {
                services.Remove(descriptor);
            }
            services.AddSingleton<TimeProvider>(SimulatedTime);
        });
    }

    public JanusDbContext CreateDbContext()
    {
        var scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<JanusDbContext>();
    }

    public JanusDbContext CreateMigrationDbContext()
    {
        var options = new DbContextOptionsBuilder<JanusDbContext>()
            .UseNpgsql(MigrationConnectionString)
            .Options;
        return new JanusDbContext(options);
    }
}
