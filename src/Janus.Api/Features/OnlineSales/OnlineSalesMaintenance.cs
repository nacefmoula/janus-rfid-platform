using Janus.Api.Configuration;
using Janus.Api.Features.OnlineSales.Payments;
using Janus.Api.Features.OnlineSales.Photos;
using Janus.Api.Features.Passes;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.OnlineSales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales;

/// <summary>
/// Entretien des dossiers : vérifie les paiements restés sans réponse, ferme les dossiers sans suite et efface les photos dont le titre
/// est fini (ADR-018 décision 7, ADR-019 décision 11).
/// </summary>
public sealed class OnlineSalesMaintenance(IServiceScopeFactory scopes, TimeProvider timeProvider, ServiceDayClock clock, ILogger<OnlineSalesMaintenance> logger)
{
    private const int BatchSize = 200;
    // Le voyageur vient peut-être de payer : la notification a le temps d'arriver d'abord.
    private static readonly TimeSpan PaymentGrace = TimeSpan.FromMinutes(3);

    /// <summary>Fait un passage complet.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await CheckPaymentsAsync(cancellationToken);
        await CloseAbandonedAsync(cancellationToken);
        await EraseOldPhotosAsync(cancellationToken);
    }

    private async Task CheckPaymentsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        var before = timeProvider.GetUtcNow() - PaymentGrace;
        var waiting = await db.OnlinePayments.AsNoTracking().Where(p => p.Status == PaymentStatuses.Pending && p.CreatedAt < before).OrderBy(p => p.Id).Select(p => p.Id).Take(BatchSize).ToListAsync(cancellationToken);
        foreach (var id in waiting)
        {
            await using var one = scopes.CreateAsyncScope();
            try
            {
                await one.ServiceProvider.GetRequiredService<PaymentSettlement>().SettleAsync(id, cancellationToken);
            }
            catch (PaymentGatewayException ex)
            {
                // Le prestataire ne répond pas : les suivants attendront aussi le prochain passage.
                logger.LogWarning(ex, "The payment provider does not answer; {Count} online payment(s) still wait.", waiting.Count);
                return;
            }
        }
    }

    private async Task CloseAbandonedAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var before = now - ApplicationRules.OpenFor;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        // Un paiement encore ouvert retient son dossier : l'argent peut arriver.
        var old = await db.SubscriptionApplications.AsNoTracking()
            .Where(a => ApplicationStatuses.Open.Contains(a.Status) && a.CreatedAt < before && !db.OnlinePayments.Any(p => p.ApplicationId == a.Id && p.Status == PaymentStatuses.Pending))
            .OrderBy(a => a.Id).Select(a => a.Id).Take(BatchSize).ToListAsync(cancellationToken);
        foreach (var id in old)
        {
            await OnlineTransaction.RunAsync(db, configuration, async () =>
            {
                if (await ApplicationStore.LockAsync(db, id, cancellationToken) is { } application && ApplicationStatuses.IsOpen(application.Status))
                {
                    await ApplicationStore.CloseAsync(db, application, ApplicationStatuses.Expired, ApplicationEventTypes.Expired, ApplicationRules.AutomaticActor, now, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                }
                return Results.Ok();
            }, cancellationToken);
            db.ChangeTracker.Clear();
        }
    }

    private async Task EraseOldPhotosAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        var now = timeProvider.GetUtcNow();
        var ended = clock.ServiceDayOf(now).AddDays(-ApplicationRules.PhotoKeptDays);
        await db.ApplicationFiles.Where(f => f.Content != null && db.DigitalPasses.Any(p => p.ApplicationId == f.ApplicationId && p.LastServiceDay < ended))
            .ExecuteUpdateAsync(f => f.SetProperty(x => x.Content, (byte[]?)null).SetProperty(x => x.ErasedAt, now), cancellationToken);
    }
}

/// <summary>Tâche de fond de l'entretien. Une erreur ponctuelle ne l'arrête pas.</summary>
public sealed class OnlineSalesSweeper(OnlineSalesMaintenance maintenance, OnlineSalesSettings settings, ILogger<OnlineSalesSweeper> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Enabled)
            return;
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await maintenance.RunAsync(stoppingToken);
            }
#pragma warning disable CA1031 // Une erreur ponctuelle n'arrête pas la tâche : prochain passage.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Online sales maintenance failed; next attempt at the next interval.");
            }
        }
    }
}

/// <summary>Services de la vente en ligne et des titres numériques.</summary>
public static class OnlineSalesServiceCollectionExtensions
{
    /// <summary>Ajoute les réglages, l'analyse des photos, le prestataire de paiement, la signature des titres et l'entretien.</summary>
    public static IServiceCollection AddJanusOnlineSales(this IServiceCollection services)
    {
        services.AddSingleton(sp => OnlineSalesConfiguration.Read(sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>()));
        services.AddSingleton<FileProtector>();
        services.AddSingleton<PassSigner>();
        services.AddSingleton<IPhotoAnalyzer, PhotoAnalyzer>();
        services.AddScoped<PassIssuer>();
        services.AddScoped<PaymentSettlement>();
        services.AddHttpClient<FlouciPaymentGateway>((sp, http) =>
        {
            http.BaseAddress = sp.GetRequiredService<OnlineSalesSettings>().FlouciUrl;
            http.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddSingleton<SimulatedPaymentGateway>();
        services.AddScoped<IPaymentGateway>(sp => sp.GetRequiredService<OnlineSalesSettings>().PaymentProvider == PaymentProviders.Flouci
            ? sp.GetRequiredService<FlouciPaymentGateway>()
            : sp.GetRequiredService<SimulatedPaymentGateway>());
        services.AddSingleton<OnlineSalesMaintenance>();
        services.AddHostedService<OnlineSalesSweeper>();
        return services;
    }
}
