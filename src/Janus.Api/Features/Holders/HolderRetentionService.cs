using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Holders;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Holders;

/// <summary>Bilan d'un passage de purge.</summary>
/// <param name="Purged">Porteurs purgés.</param>
/// <param name="Kept">Porteurs présélectionnés mais gardés après recalcul sous verrou (vente arrivée entre-temps, déjà effacé).</param>
/// <param name="Busy">Porteurs ignorés parce que verrouillés trop longtemps ; repris au passage suivant.</param>
public sealed record HolderPurgeReport(int Purged, int Kept, int Busy);

/// <summary>Aperçu de la purge (P8) : des identifiants, jamais de noms.</summary>
/// <param name="OrganizationCode">Organisation.</param>
/// <param name="Today">Journée de service de l'aperçu.</param>
/// <param name="RetentionDays">Durée de conservation en vigueur.</param>
/// <param name="EndOfPurposeBefore">Un porteur est dû si sa fin du but est strictement avant cette journée.</param>
/// <param name="DueCount">Nombre de porteurs dus.</param>
/// <param name="HolderIds">Les identifiants que le prochain passage purgerait (au plus <see cref="HolderRetention.MaxPurgesPerPass"/>).</param>
public sealed record HolderPurgePreview(string OrganizationCode, DateOnly Today, int RetentionDays, DateOnly EndOfPurposeBefore, int DueCount, IReadOnlyList<long> HolderIds);

/// <summary>
/// Purge des porteurs en fin de conservation (lot 7.2c, G10 ; plan P3, P6 et P7). Un passage présélectionne au plus
/// <see cref="HolderRetention.MaxPurgesPerPass"/> porteurs dus, puis traite chacun dans sa propre transaction : verrou
/// <c>FOR UPDATE</c> du porteur, recalcul de la fin du but sous ce verrou, puis le même effacement que la route
/// d'effacement, avec l'acteur <c>SYSTEM</c> et le motif <c>PURPOSE_ENDED</c>. Idempotent : un porteur déjà effacé est
/// ignoré. Sûr avec plusieurs instances de l'API (verrou de ligne). Les journaux ne contiennent que des nombres.
/// </summary>
public sealed class HolderRetentionService(
    IServiceScopeFactory scopeFactory,
    HolderRetentionSettings settings,
    ServiceDayClock clock,
    TimeProvider timeProvider,
    IConfiguration configuration,
    ILogger<HolderRetentionService> logger)
{
    /// <summary>Exécute un passage pour toutes les organisations (tâche), ou pour une seule.</summary>
    public async Task<HolderPurgeReport> PurgeDueAsync(int? organizationId, CancellationToken cancellationToken)
    {
        var today = clock.ServiceDayOf(timeProvider.GetUtcNow());
        var cutoff = HolderRetention.PurgeCutoff(today, settings.RetentionDays);
        List<(long Id, int OrganizationId)> candidates;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
            var ids = await HolderRetentionStore.DueCandidates(db, organizationId, cutoff, clock.StartOf(cutoff).ToUniversalTime())
                .OrderBy(id => id)
                .Take(HolderRetention.MaxPurgesPerPass)
                .ToListAsync(cancellationToken);
            candidates = (await db.Holders.AsNoTracking().Where(h => ids.Contains(h.Id)).Select(h => new { h.Id, h.OrganizationId }).ToListAsync(cancellationToken))
                .OrderBy(h => h.Id).Select(h => (h.Id, h.OrganizationId)).ToList();
        }

        int purged = 0, kept = 0, busy = 0;
        foreach (var (holderId, holderOrganization) in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (await PurgeOneAsync(holderOrganization, holderId, cancellationToken))
            {
                case true: purged++; break;
                case false: kept++; break;
                case null: busy++; break;
            }
        }
        if (purged > 0)
            HolderMetrics.RecordPurged(purged);
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("Holder retention purge: {Purged} holder(s) purged, {Kept} kept after recheck, {Busy} busy.", purged, kept, busy);
        return new HolderPurgeReport(purged, kept, busy);
    }

    /// <summary>Aperçu de ce que le prochain passage purgerait pour l'organisation (P8).</summary>
    public async Task<HolderPurgePreview> PreviewAsync(JanusDbContext db, int organizationId, string organizationCode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var today = clock.ServiceDayOf(timeProvider.GetUtcNow());
        var cutoff = HolderRetention.PurgeCutoff(today, settings.RetentionDays);
        var due = HolderRetentionStore.DueCandidates(db, organizationId, cutoff, clock.StartOf(cutoff).ToUniversalTime());
        var count = await due.CountAsync(cancellationToken);
        var ids = await due.OrderBy(id => id).Take(HolderRetention.MaxPurgesPerPass).ToListAsync(cancellationToken);
        return new HolderPurgePreview(organizationCode, today, settings.RetentionDays, cutoff, count, ids);
    }

    /// <summary>Purge un porteur : true s'il est purgé, false s'il est gardé, null s'il est verrouillé trop longtemps.</summary>
    private async Task<bool?> PurgeOneAsync(int organizationId, long holderId, CancellationToken cancellationToken)
    {
        var lockTimeoutMs = ConfigurationReader.GetClampedInt(configuration, "Database:LockTimeoutMs", "DATABASE_LOCK_TIMEOUT_MS", 5000, 50, 60000);
        var statementTimeoutMs = ConfigurationReader.GetClampedInt(configuration, "Database:StatementTimeoutMs", "DATABASE_STATEMENT_TIMEOUT_MS", 10000, 100, 120000);
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            await PostgresTransactions.ApplyTimeoutsAsync(db, lockTimeoutMs, statementTimeoutMs);
            var holder = await HolderRetentionStore.LockAsync(db, organizationId, holderId, cancellationToken);
            if (holder is null || holder.IsErased)
            {
                await tx.RollbackAsync(CancellationToken.None);
                return false;
            }
            // Recalcul sous le verrou : une vente reçue depuis la présélection (ou qui tenait le porteur) compte.
            var now = timeProvider.GetUtcNow();
            var today = clock.ServiceDayOf(now);
            var state = await HolderRetentionStore.LoadAsync(db, holder, clock, today, cancellationToken);
            if (!HolderRetention.IsDue(state.EndOfPurpose, today, settings.RetentionDays))
            {
                await tx.RollbackAsync(CancellationToken.None);
                return false;
            }
            await HolderRetentionStore.EraseAsync(db, holder, HolderReasonCodes.PurposeEnded, HolderRetention.SystemActor, now, cancellationToken);
            await tx.CommitAsync(CancellationToken.None);
            return true;
        }
        catch (Exception ex) when (PostgresErrors.TryGetSqlState(ex) is PostgresErrors.LockNotAvailable or PostgresErrors.QueryCanceled
                                   && !cancellationToken.IsCancellationRequested)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return null;
        }
    }
}

/// <summary>
/// Tâche de purge (P6) : un premier passage au démarrage, puis toutes les <c>Holders:PurgeIntervalHours</c> heures
/// (24 par défaut, 0 la désactive). Une erreur ponctuelle (base indisponible) n'arrête pas la tâche.
/// </summary>
public sealed class HolderRetentionSweeper(HolderRetentionService retention, HolderRetentionSettings settings, ILogger<HolderRetentionSweeper> logger)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (settings.PurgeIntervalHours == 0)
        {
            logger.LogInformation("Holder retention purge disabled.");
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromHours(settings.PurgeIntervalHours));
        do
        {
            try
            {
                await retention.PurgeDueAsync(null, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Une erreur ponctuelle n'arrête pas la tâche : prochain passage.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Holder retention purge failed; next attempt at the next interval.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>Métrique de la purge (P8) : un compteur sans label (jamais d'identifiant de porteur ni d'organisation).</summary>
public static class HolderMetrics
{
    private static readonly System.Diagnostics.Metrics.Counter<long> PurgedTotal = Observability.JanusMetrics.Meter.CreateCounter<long>(
        "janus_holders_purged_total", unit: "{holder}", description: "Porteurs purgés en fin de conservation");

    /// <summary>Ajoute des porteurs purgés.</summary>
    public static void RecordPurged(int count) => PurgedTotal.Add(count);
}

/// <summary>Services des porteurs (lot 7.2c).</summary>
public static class HolderServiceCollectionExtensions
{
    /// <summary>Ajoute les réglages de conservation, le service de purge et sa tâche.</summary>
    public static IServiceCollection AddJanusHolders(this IServiceCollection services)
    {
        services.AddSingleton(sp => HolderRetentionConfiguration.Read(sp.GetRequiredService<IConfiguration>()));
        services.AddSingleton<HolderRetentionService>();
        services.AddHostedService<HolderRetentionSweeper>();
        return services;
    }
}
