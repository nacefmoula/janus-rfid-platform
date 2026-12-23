using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Janus.Api.Features.Accounts;

/// <summary>
/// Comptes de démonstration, un par rôle, créés au démarrage en Development seulement et si <c>Accounts:DemoPassword</c> est
/// donné. La page de connexion les propose alors en un geste. Hors Development, ce réglage arrête le démarrage
/// (<see cref="AccountsConfiguration"/>) et la route n'existe pas.
/// </summary>
public static partial class DemoAccounts
{
    private static readonly DemoAccount[] Accounts =
    [
        new("nizar.baccar", "Nizar Baccar", AccountRoles.Manager),
        new("leila.hamdi", "Leïla Hamdi", AccountRoles.CounterClerk, DemoTerminalEnrollment.DemoCounterCode),
        new("rania.sassi", "Rania Sassi", AccountRoles.Accountant),
        new("sami.ouni", "Sami Ouni", AccountRoles.Inspector),
        new("voyageur.demo", "Voyageur", AccountRoles.Traveller),
        new("plateforme", "Administrateur de la plateforme", AccountRoles.Platform)
    ];

    /// <summary>Crée les comptes manquants ; sans effet hors Development ou sans mot de passe de démonstration.</summary>
    public static async Task SeedAsync(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var settings = app.Services.GetRequiredService<AccountsSettings>();
        if (!app.Environment.IsDevelopment() || settings.DemoPassword is not { } password)
            return;
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        try
        {
            var logins = Accounts.Select(a => a.Login).ToArray();
            var existing = await db.Accounts.AsNoTracking().Where(a => logins.Contains(a.Login)).Select(a => a.Login).ToListAsync();
            var now = app.Services.GetRequiredService<TimeProvider>().GetUtcNow();
            foreach (var demo in Accounts.Where(a => !existing.Contains(a.Login)))
            {
                // Le voyageur n'existe qu'avec l'activité de démonstration : il lui faut une carte et des trajets.
                var holderId = demo.Role == AccountRoles.Traveller ? await FindTravellerAsync(db, app.Services.GetRequiredService<ServiceDayClock>().ServiceDayOf(now)) : null;
                if (demo.Role != AccountRoles.Traveller || holderId is not null)
                    await CreateAsync(db, demo, password, now, holderId);
            }
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException || ex is InvalidOperationException { InnerException: NpgsqlException })
        {
            // Base injoignable : l'API démarre quand même, comme pour les bornes de démonstration.
            LogDatabaseUnavailable(app.Logger, ex.GetType().Name);
        }
    }

    /// <summary>Enregistre la liste des comptes de démonstration (Development seulement).</summary>
    public static IEndpointRouteBuilder MapDemoAccountEndpoints(this IEndpointRouteBuilder endpoints, IHostEnvironment environment)
    {
        if (!environment.IsDevelopment())
            return endpoints;
        endpoints.MapGet("/api/session/demo-accounts", async (AccountsSettings settings, JanusDbContext db, CancellationToken cancellationToken) =>
        {
            if (settings.DemoPassword is not { } password)
                return Results.Ok(Array.Empty<DemoAccountView>());
            var logins = Accounts.Select(a => a.Login).ToArray();
            var existing = await db.Accounts.AsNoTracking().Where(a => logins.Contains(a.Login)).Select(a => a.Login).ToListAsync(cancellationToken);
            return Results.Ok(Accounts.Where(a => existing.Contains(a.Login)).Select(a => new DemoAccountView(a.Login, a.DisplayName, a.Role, password)).ToArray());
        })
            .AllowAnonymous().RequireRateLimiting(JanusRateLimitPolicies.CardsRead);
        return endpoints;
    }

    /// <summary>Premier étudiant de la démonstration qui a une carte et un abonnement en cours.</summary>
    private static async Task<long?> FindTravellerAsync(JanusDbContext db, DateOnly today) =>
        await db.Sales.AsNoTracking()
            .Where(s => s.OrganizationId == OrganizationDefaults.DemoOrganizationId && s.ProfileCode == "UNIVERSITAIRE" && s.HolderId != null && s.FirstServiceDay <= today && s.LastServiceDay >= today.AddDays(5)
                        && db.CardHolders.Any(l => l.HolderId == s.HolderId) && !db.Accounts.Any(a => a.HolderId == s.HolderId))
            .OrderBy(s => s.HolderId).Select(s => s.HolderId).FirstOrDefaultAsync();

    private static async Task CreateAsync(JanusDbContext db, DemoAccount demo, string password, DateTimeOffset now, long? holderId)
    {
        int? organizationId = demo.Role == AccountRoles.Platform ? null : OrganizationDefaults.DemoOrganizationId;
        var counterId = demo.CounterCode is null ? null : await db.Terminals.AsNoTracking().Where(t => t.Code == demo.CounterCode).Select(t => (int?)t.Id).SingleOrDefaultAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var account = new Account
        {
            OrganizationId = organizationId,
            Login = demo.Login,
            DisplayName = holderId is null ? demo.DisplayName : null,
            HolderId = holderId,
            Role = demo.Role,
            CounterId = counterId,
            Status = AccountStatus.Active,
            PasswordHash = PasswordHash.Create(password),
            PasswordChangedAt = now,
            CreatedAt = now,
            CreatedBy = DemoTerminalEnrollment.BootstrapActor
        };
        db.Accounts.Add(account);
        try
        {
            await db.SaveChangesAsync();
            db.AccountAuditLogs.Add(new AccountAuditLog
            {
                OrganizationId = organizationId,
                AccountId = account.Id,
                Action = AccountAuditActions.Created,
                Reason = "Compte de démonstration créé au démarrage (Development)",
                Actor = DemoTerminalEnrollment.BootstrapActor,
                CreatedAt = now
            });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException ex) when (PostgresErrors.TryGetSqlState(ex) == PostgresErrors.UniqueViolation)
        {
            // Une autre instance vient de créer le même compte.
            await tx.RollbackAsync();
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private sealed record DemoAccount(string Login, string DisplayName, string Role, string? CounterCode = null);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Demo accounts not created at startup: the database is unavailable ({ExceptionType}). Restart the API once PostgreSQL is reachable.")]
    private static partial void LogDatabaseUnavailable(ILogger logger, string exceptionType);
}
