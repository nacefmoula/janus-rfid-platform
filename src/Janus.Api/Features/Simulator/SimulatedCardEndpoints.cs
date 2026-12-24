using System.Security.Claims;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.CardSecurity;
using Janus.Domain.Catalog;
using Janus.Domain.EdgeSync;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Edge.Simulated;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Simulator;

/// <summary>Carte demandée par une borne simulée ; l'UID est dans le corps, jamais dans l'URL.</summary>
public sealed record SimulatedCardRequest(string? CardUid);

/// <summary>
/// Copie d'une carte de démonstration pour une borne simulée (ADR-016) : ce qui serait écrit sur la vraie carte. Montée dans les mêmes
/// conditions que le guichet de démonstration (Development avec <c>CardSecurity:Mode=Simulation</c>, sinon 404) ; ses sceaux sont
/// faits avec les clés de test publiques et ne valent rien ailleurs.
/// </summary>
public static class SimulatedCardEndpoints
{
    /// <summary>Enregistre la route si le simulateur est monté.</summary>
    public static IEndpointRouteBuilder MapSimulatedCardEndpoints(this IEndpointRouteBuilder endpoints, IHostEnvironment environment, IConfiguration configuration)
    {
        if (CounterSimulatorServiceCollectionExtensions.IsEnabled(environment, configuration))
        {
            endpoints.MapPost("/api/terminals/me/simulated-card", CopyAsync)
                .RequireAuthorization(JanusPolicies.TerminalOnly)
                .RequireRateLimiting(JanusRateLimitPolicies.CardsRead);
        }
        return endpoints;
    }

    private static async Task<IResult> CopyAsync(
        SimulatedCardRequest? request, ClaimsPrincipal user, JanusDbContext db, DevelopmentCounterSimulator counter, CancellationToken cancellationToken)
    {
        var uid = request?.CardUid?.Trim().ToUpperInvariant();
        if (!EdgePassageRules.IsSealableCardUid(uid) || JanusClaims.GetOrganizationId(user) is not { } organizationId)
            return Results.BadRequest(new { error = "invalid_card_uid", message = "cardUid must be 4 to 10 bytes in hexadecimal." });
        var written = await FromSalesAsync(db, organizationId, uid!, cancellationToken);
        if (written is null)
            return Results.NotFound(new { error = "card_not_found", message = "No sale is known for this card." });
        // Une carte émise par le guichet hébergé existe déjà : c'est elle qui est copiée, avec une vente pas encore envoyée.
        var issued = await IssuedAsync(counter, uid!, cancellationToken);
        return Results.Ok(issued is not null && issued.TransactionCounter >= written.TransactionCounter ? issued : written);
    }

    private static async Task<VirtualCardFile?> IssuedAsync(DevelopmentCounterSimulator counter, string uid, CancellationToken cancellationToken)
    {
        try
        {
            return await counter.RunAsync(state => Task.FromResult(state.Card(uid)?.ToFile()), cancellationToken);
        }
        catch (CounterSimulatorUnavailableException)
        {
            return null;
        }
    }

    // Les ventes reçues disent ce que le guichet a écrit : la dernière de chaque emplacement est celle qui est sur la carte.
    private static async Task<VirtualCardFile?> FromSalesAsync(JanusDbContext db, int organizationId, string uid, CancellationToken cancellationToken)
    {
        var sales = await db.Sales.AsNoTracking().Where(s => s.OrganizationId == organizationId && s.CardUid == uid)
            .OrderBy(s => s.SoldAt).ThenBy(s => s.Id).ToListAsync(cancellationToken);
        if (sales.FindLast(s => s.ProfileCode is not null) is not { } profile)
            return null;
        var contracts = sales.Where(s => s is { ProductCode: not null, ContractIndex: not null, FirstServiceDay: not null, LastServiceDay: not null })
            .GroupBy(s => s.ContractIndex!.Value).Select(g => g.Last()).ToList();
        var codes = contracts.Select(s => s.ProductCode).ToList();
        var products = (await db.Products.AsNoTracking().Include(p => p.Sections)
                .Where(p => p.OrganizationId == organizationId && codes.Contains(p.Code)).ToListAsync(cancellationToken))
            .GroupBy(p => p.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Id).Last(), StringComparer.Ordinal);
        var seen = db.EdgePassages.AsNoTracking().Where(p => p.OrganizationId == organizationId && p.CardUid == uid);
        var counter = await seen.MaxAsync(p => p.CardTransactionCounter ?? p.CardCounterRead, cancellationToken) ?? 0;
        // Les derniers passages sont écrits sur la carte : une autre borne y lit l'anti-retour.
        var passages = await seen.Where(p => p.CardTransactionCounter != null && p.ContractIndex != null && p.SectionId != null)
            .OrderByDescending(p => p.CardTransactionCounter).Take(CardLayout.PassageRecordCapacity)
            .Select(p => new VirtualPassageFile(p.OccurredAt, p.LineId, p.SectionId!, p.ContractIndex!.Value)).ToListAsync(cancellationToken);

        var card = VirtualCardIssuer.Issue(SimulationKeySet.Test, new VirtualCardPersonalization
        {
            Uid = uid,
            CardLastServiceDay = sales.FindLast(s => s.CardLastServiceDay is not null)?.CardLastServiceDay ?? DateOnly.FromDateTime(profile.SoldAt.UtcDateTime).AddYears(5),
            Profile = new CardProfile(profile.ProfileCode!, profile.ProfileLastServiceDay),
            Contracts = [.. contracts.Where(s => products.ContainsKey(s.ProductCode!)).Select(s => new SubscriptionContract(
                s.ContractIndex!.Value, s.ProductCode!, s.FirstServiceDay!.Value, s.LastServiceDay!.Value, products[s.ProductCode!].ToPerimeter(),
                ProductVariants.ToSubscriptionVariant(products[s.ProductCode!].Variant), new SaleReference(s.CounterCode, s.SaleNumber)))],
        });
        passages.Reverse();
        return card.ToFile() with { TransactionCounter = Math.Max(counter, sales.Max(s => s.CardCounter) ?? 0), Passages = passages };
    }
}
