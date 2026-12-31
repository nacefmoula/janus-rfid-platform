using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Features.OnlineSales;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.OnlineSales;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Janus.Domain.Tills;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Tills;

/// <summary>Encaissement d'un titre numérique.</summary>
/// <param name="ApplicationId">Dossier complet, préparé au guichet ou accordé en ligne.</param>
/// <param name="ExpectedAmountMillimes">Prix montré au client : la vente est refusée s'il a changé.</param>
/// <param name="ProductCode">Abonnement montré au client.</param>
/// <param name="FirstServiceDay">Premier jour montré au client.</param>
/// <param name="PhotoId">Photo que l'agent a comparée à la personne.</param>
/// <param name="Method"><c>CASH</c> ou <c>CARD</c> ; absent si le titre est gratuit.</param>
public sealed record CounterPassSaleRequest(long? ApplicationId, int? ExpectedAmountMillimes, string? ProductCode, DateOnly? FirstServiceDay, long? PhotoId, string? Method);

/// <summary>Titre vendu.</summary>
public sealed record CounterPassSaleView(long PassId, long ApplicationId, int AmountMillimes, string? Method, DateOnly FirstServiceDay, DateOnly LastServiceDay, DateTimeOffset SoldAt);

/// <summary>
/// Vente d'un titre numérique au guichet (ADR-020). Le dossier est accordé, le titre délivré et l'argent rattaché à la caisse dans une seule
/// transaction : il n'existe ni titre sans encaissement, ni encaissement sans titre.
/// </summary>
public static class CounterPassSaleEndpoints
{
    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapCounterPassSaleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/organizations/{organizationCode}/counters/{counterCode}/till/passes", SellAsync)
            .RequireAuthorization(AccountPermissions.CounterOperate).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> SellAsync(
        string organizationCode, string counterCode, CounterPassSaleRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (request?.ApplicationId is not { } applicationId || request.ExpectedAmountMillimes is not { } expected || expected < 0)
            return Results.BadRequest(new { error = "invalid_sale", message = "applicationId and expectedAmountMillimes are required." });
        if (expected == 0 ? request.Method is not null : !PaymentMethods.All.Contains(request.Method, StringComparer.Ordinal))
            return Results.BadRequest(new { error = "invalid_method", message = $"method must be one of: {string.Join(", ", PaymentMethods.All)}, and absent when nothing is paid." });
        var (counter, error) = await TillEndpoints.FindCounterAsync(organizationCode, counterCode, user, db, cancellationToken);
        if (counter is null)
            return error!;
        if (!counter.Active)
            return TillEndpoints.Revoked();
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            // La caisse d'abord : elle ne peut pas se fermer entre l'encaissement et son calcul.
            await TillEndpoints.LockAsync(db, counter.Id, cancellationToken);
            // Le client avant son dossier, comme son effacement : les deux ne s'attendent jamais l'un l'autre.
            if (await db.SubscriptionApplications.AsNoTracking().Where(a => a.Id == applicationId && a.OrganizationId == organization.Id).Select(a => (long?)a.HolderId).SingleOrDefaultAsync(cancellationToken) is not { } holderId)
                return Results.NotFound(new { error = "application_not_found" });
            await ApplicationEditor.HolderLock(db, holderId, cancellationToken);
            var application = (await ApplicationStore.LockAsync(db, applicationId, cancellationToken))!;
            // Réponse perdue en route : la même demande rend la même vente.
            if (application.Status == ApplicationStatuses.Issued)
                return await SaleOfAsync(db, applicationId, counter.Id, cancellationToken) is { } sold && sold.AmountMillimes == expected && sold.Method == request.Method
                    ? Results.Ok(sold)
                    : Results.Conflict(new { error = "already_paid", message = "This title is already paid, at another counter or online." });
            if (await TillEndpoints.OpenTillAsync(db, counter.Id, cancellationToken) is not { } opening)
                return Results.Conflict(new { error = "till_not_open", message = "This till is not open." });

            var (now, actor) = (timeProvider.GetUtcNow(), ReferentialTransaction.ActorOf(user));
            var today = clock.ServiceDayOf(now);
            if (await OnlineCatalog.ReadAsync(db, organization.Id, today, cancellationToken) is not { } catalog)
                return NotSold();
            // Un dossier envoyé en ligne se décide d'abord, avec ses images : la caisse ne remplace pas cet examen.
            if (application.Status != ApplicationStatuses.Approved && !ApplicationStatuses.IsEditable(application.Status))
                return Results.Conflict(new { error = "application_not_ready", message = "This application waits for a decision, or is closed." });
            var view = await ApplicationStore.ViewAsync(db, application, today, now, cancellationToken);
            if (view.Missing is { } missing)
                return Results.Conflict(new { error = missing, message = "The application is not complete." });
            if (view.LastServiceDay is null)
                return NotSold();
            // Le voyageur peut encore changer son dossier de chez lui : on ne vend que ce que l'agent a sous les yeux.
            if (view.ProductCode != request.ProductCode || view.FirstServiceDay != request.FirstServiceDay || view.Photo?.Id != request.PhotoId)
                return Results.Conflict(new { error = "application_changed", message = "The application changed since it was shown: read it again." });
            if (application.Status != ApplicationStatuses.Approved)
            {
                // Une image envoyée en ligne ne suffit pas ici : sans document vu par l'agent, personne ne répond du tarif réduit.
                if (ProofDocumentTypes.For(view.ProfileNature).Count > 0 && application.ProofId is null)
                    return Results.Conflict(new { error = "proof_required", message = "The agent must see the document that opens this fare." });
                application.SubmittedAt = now;
                if (!await ApplicationStore.ApproveAsync(db, application, catalog, today, actor, now, cancellationToken))
                    return NotSold();
            }
            if (application.PriceMillimes != expected)
                return Results.Conflict(new { error = "price_changed", message = "The price changed: show the new one before taking the money.", priceMillimes = application.PriceMillimes });
            // Un titre gratuit est déjà délivré par l'accord.
            if (application.Status == ApplicationStatuses.Approved)
            {
                ApplicationStore.Log(db, application, ApplicationEventTypes.Paid, actor, now, counter.Code);
                if (!await ApplicationStore.IssueAsync(db, application, catalog, today, now, cancellationToken))
                    return NotSold();
            }
            await db.SaveChangesAsync(cancellationToken);
            var pass = await db.DigitalPasses.AsNoTracking().SingleAsync(p => p.ApplicationId == applicationId, cancellationToken);
            db.CounterPassSales.Add(new CounterPassSale
            {
                OrganizationId = organization.Id, CounterId = counter.Id, CounterCode = counter.Code, OpeningId = opening.Id, PassId = pass.Id, AmountMillimes = pass.AmountMillimes,
                Method = request.Method, SoldBy = actor, SoldAt = now
            });
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(await SaleOfAsync(db, applicationId, counter.Id, cancellationToken), statusCode: StatusCodes.Status201Created);
        }, cancellationToken, serializeOrganization: false);
    }

    private static Task<CounterPassSaleView?> SaleOfAsync(JanusDbContext db, long applicationId, int counterId, CancellationToken cancellationToken) =>
        db.CounterPassSales.AsNoTracking().Where(s => s.CounterId == counterId)
            .Join(db.DigitalPasses.Where(p => p.ApplicationId == applicationId), s => s.PassId, p => p.Id,
                (s, p) => new CounterPassSaleView(p.Id, p.ApplicationId, s.AmountMillimes, s.Method, p.FirstServiceDay, p.LastServiceDay, s.SoldAt))
            .SingleOrDefaultAsync(cancellationToken);

    private static IResult NotSold() => Results.Conflict(new { error = "not_sold", message = "This subscription is no longer sold at this fare, or the fare ends before its first day." });
}
