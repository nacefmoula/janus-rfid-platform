using System.Threading.RateLimiting;
using Janus.Api.Configuration;
using Janus.CardSecurity;
using Janus.Domain.EdgeSync;

namespace Janus.Api.Features.EdgeSync;

/// <summary>Limiteur de la réception des lots : un jeton par événement, par borne (ADR-006 §2.1, D7 du lot 6A).</summary>
public sealed class EdgeEventRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    /// <summary>Crée le limiteur : <paramref name="eventsPerSecond"/> en continu, rafale de <paramref name="burst"/>.</summary>
    public EdgeEventRateLimiter(int eventsPerSecond, int burst)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventsPerSecond);
        ArgumentOutOfRangeException.ThrowIfLessThan(burst, EdgeBatchLimits.MaxEvents);
        _limiter = PartitionedRateLimiter.Create<string, string>(terminalId => RateLimitPartition.GetTokenBucketLimiter(terminalId, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = burst,
            TokensPerPeriod = eventsPerSecond,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        }));
    }

    /// <summary>Tente de consommer un jeton par événement ; sinon, délai conseillé avant de rejouer le même lot.</summary>
    public bool TryAcquire(string terminalId, int eventCount, out TimeSpan retryAfter)
    {
        using var lease = _limiter.AttemptAcquire(terminalId, eventCount);
        retryAfter = lease.TryGetMetadata(MetadataName.RetryAfter, out var delay) ? delay : TimeSpan.FromSeconds(1);
        return lease.IsAcquired;
    }

    /// <inheritdoc />
    public void Dispose() => _limiter.Dispose();
}

/// <summary>Bornes de taille d'un lot (ADR-006 §2.1, à confirmer par mesure).</summary>
public static class EdgeBatchLimits
{
    /// <summary>Au plus 500 événements par lot.</summary>
    public const int MaxEvents = 500;
    /// <summary>Au plus 256 Kio par lot.</summary>
    public const int MaxBodyBytes = 256 * 1024;
}

/// <summary>Enregistrement des services de réception des lots (lot 6A.1).</summary>
public static class EdgeSyncServiceCollectionExtensions
{
    /// <summary>Ajoute le SAM central, les paramètres de contrôle et le limiteur par événement.</summary>
    public static IServiceCollection AddJanusEdgeSync(this IServiceCollection services)
    {
        services.AddSingleton<ICentralSecureModule>(sp =>
            CardSecurityModes.Read(sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>()) is null
                ? new UnavailableCentralSecureModule()
                : new SoftwareCentralSecureModule(SimulationKeySet.Test));
        services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            return new EdgeSyncSettings(
                TimeSpan.FromSeconds(ConfigurationReader.GetClampedInt(cfg, "EdgeSync:ClockSkewToleranceSeconds", "EDGE_CLOCK_SKEW_TOLERANCE_SECONDS", 120, 1, 3600)),
                TimeSpan.FromDays(ConfigurationReader.GetClampedInt(cfg, "EdgeSync:StaleEventDays", "EDGE_STALE_EVENT_DAYS", 7, 1, 90)),
                TimeSpan.FromDays(ConfigurationReader.GetClampedInt(cfg, "EdgeSync:CounterGapDeadlineDays", "EDGE_COUNTER_GAP_DEADLINE_DAYS", 7, 1, 90)),
                ServiceDayConfiguration.Read(cfg));
        });
        services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            return new EdgeEventRateLimiter(
                ConfigurationReader.GetClampedInt(cfg, "RateLimiting:EdgeEventsPerSecond", "EDGE_EVENTS_PER_SECOND", 200, 1, 100_000),
                ConfigurationReader.GetClampedInt(cfg, "RateLimiting:EdgeEventBurst", "EDGE_EVENT_BURST", 5000, EdgeBatchLimits.MaxEvents, 1_000_000));
        });
        // Lot 6A.2 : règlement des compteurs, après chaque lot et par une tâche périodique (sans argent depuis le lot 7.0b).
        services.AddSingleton<EdgeSettlementService>();
        services.AddSingleton<ContractWithoutSaleDetector>();
        services.AddHostedService<EdgeSettlementSweeper>();
        return services;
    }
}
