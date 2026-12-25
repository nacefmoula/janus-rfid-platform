using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.OnlineSales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales.Payments;

/// <summary>
/// Suite d'un paiement (ADR-018, décisions 5 à 8). Trois chemins y mènent : le retour du voyageur, la notification du prestataire et la
/// tâche de fond. Tous posent la même question au prestataire, et la rejouer ne change rien.
/// </summary>
public sealed class PaymentSettlement(
    JanusDbContext db, IPaymentGateway gateway, IConfiguration configuration, TimeProvider timeProvider, ServiceDayClock clock, ILogger<PaymentSettlement> logger)
{
    /// <summary>Demande l'état du paiement et en tire les conséquences. Rend l'état final, ou null si le paiement est inconnu.</summary>
    /// <exception cref="PaymentGatewayException">Le prestataire ne répond pas : rien n'a changé.</exception>
    public async Task<string?> SettleAsync(long paymentId, CancellationToken cancellationToken)
    {
        var known = await db.OnlinePayments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
        if (known is null)
            return null;
        // Un paiement ouvert chez un ancien prestataire ne se vérifie plus chez le nouveau.
        if (known.Status is PaymentStatuses.Paid or PaymentStatuses.ToRefund || known.Provider != gateway.Provider)
            return known.Status;
        // La question part avant la transaction : le dossier n'est pas verrouillé pendant que le prestataire réfléchit.
        var answer = await gateway.CheckAsync(known.ProviderPaymentId, cancellationToken);
        if (answer.Status == PaymentStatuses.Pending)
            return known.Status;

        string? status = null;
        await OnlineTransaction.RunAsync(db, configuration, async () =>
        {
            var application = (await ApplicationStore.LockAsync(db, known.ApplicationId, cancellationToken))!;
            var payment = await db.OnlinePayments.SingleAsync(p => p.Id == paymentId, cancellationToken);
            if (payment.Status is PaymentStatuses.Paid or PaymentStatuses.ToRefund)
            {
                status = payment.Status;
                return Results.Ok();
            }
            var now = timeProvider.GetUtcNow();
            status = await ApplyAsync(application, payment, answer, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok();
        }, cancellationToken);
        return status;
    }

    private async Task<string> ApplyAsync(SubscriptionApplication application, OnlinePayment payment, ProviderAnswer answer, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var status = PaymentRules.Settle(answer, payment.AmountMillimes, application.Status);
        if (status == PaymentStatuses.Paid)
        {
            var today = clock.ServiceDayOf(now);
            var catalog = await OnlineCatalog.ReadAsync(db, application.OrganizationId, today, cancellationToken);
            if (catalog is null || !await ApplicationStore.IssueAsync(db, application, catalog, today, now, cancellationToken))
                status = PaymentStatuses.ToRefund;
            else
                ApplicationStore.Log(db, application, ApplicationEventTypes.Paid, payment.Provider, now, answer.Method);
        }
        if (status == PaymentStatuses.ToRefund)
        {
            ApplicationStore.Log(db, application, ApplicationEventTypes.RefundNeeded, payment.Provider, now, answer.Method);
            logger.LogWarning("Online payment {PaymentId} was received without a pass to issue: it must be refunded.", payment.Id);
        }
        payment.Status = status;
        payment.Method = answer.Method;
        payment.SettledAt = now;
        return status;
    }
}
