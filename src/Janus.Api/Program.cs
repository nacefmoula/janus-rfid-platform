using Janus.Api.Configuration;
using Janus.Api.Features;
using Janus.Api.Features.Accounts;
using Janus.Api.Features.Demo;
using Janus.Api.Features.EdgeSync;
using Janus.Api.Features.Holders;
using Janus.Api.Features.Network;
using Janus.Api.Features.OnlineSales;
using Janus.Api.Features.Simulator;
using Janus.Api.Infrastructure.ErrorHandling;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Observability;
using Janus.Api.Security;

// Racine de composition : uniquement l'assemblage des services et du pipeline HTTP.
// La logique métier vit dans Janus.Domain et Features/* ; l'infrastructure dans Infrastructure/*.

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

builder.Services
    // Même réponse JSON pour une requête illisible dans tous les environnements (voir UseJanusExceptionHandler).
    .Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true)
    .AddJanusJson()
    .AddSingleton(TimeProvider.System)
    .AddJanusPersistence()
    .AddJanusSecurity()
    .AddJanusEdgeSync()
    .AddJanusNetwork()
    .AddJanusHolders()
    .AddJanusOnlineSales()
    .AddJanusCounterSimulator()
    .AddJanusTerminalSimulator()
    .AddJanusObservability();

var app = builder.Build();

// Validation fail-fast de la configuration (secrets, rôles PostgreSQL, tarif) avant toute connexion.
var startupMode = StartupConfigurationValidator.Validate(app.Configuration, app.Environment, args);

// REV-03 : ordre strict du pipeline : ExceptionHandler -> en-têtes de réponse -> Routing -> ClientCertificate -> ForwardedHeaders -> Authentication -> RateLimiter -> Authorization -> contrôles de session
app.UseJanusExceptionHandler();
app.UseJanusResponseHeaders();
app.UseRouting();
app.UseJanusClientCertificate();
app.UseJanusTrustedForwardedHeaders(app.Configuration);
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseJanusSessionGuards();

app.MapJanusMetrics();

// Mode db-migrator : applique les migrations puis rend un code de sortie (0 / 1) sans démarrer l'API.
var migrationExitCode = await DatabaseMigrationRunner.RunAsync(app, startupMode);
if (migrationExitCode is int exitCode)
{
    return exitCode;
}

// LOT-5A : bornes de démonstration enrôlées par empreinte de jeton (Development uniquement) ; arrêt explicite si incohérence.
if (await DemoTerminalEnrollment.RunAsync(app) is int enrollmentExitCode)
{
    return enrollmentExitCode;
}

// ADR-011 : un compte de démonstration par rôle (Development uniquement, si Accounts:DemoPassword est donné).
await DemoAccounts.SeedAsync(app);

// Une année d'activité fictive pour montrer les statistiques (Development uniquement, sur demande).
if (await DemoActivitySeeder.RunAsync(app, args) is int demoExitCode)
{
    return demoExitCode;
}

app.MapJanusEndpoints(app.Environment, app.Configuration);
app.Lifetime.ApplicationStarted.Register(Janus.Api.Features.EdgeSync.EdgeSyncMetrics.Publish);

await app.RunAsync();
return 0;
