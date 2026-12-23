using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Catalog;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Cards;

/// <summary>Abonnement présent sur une carte, d'après la dernière vente reçue pour son emplacement.</summary>
public sealed record CardContractView(
    int Slot, string ProductCode, string ProductName, string Variant, bool WholeNetwork, IReadOnlyList<string> Lines,
    DateOnly FirstServiceDay, DateOnly LastServiceDay);

/// <summary>Ce que le serveur sait d'une carte : son profil et ses abonnements.</summary>
internal sealed record CardContentsData(
    string? ProfileCode, DateOnly? ProfileLastServiceDay, DateOnly? CardLastServiceDay,
    IReadOnlyList<CardContractView> Contracts, SubscriptionCardImage Image);

/// <summary>
/// Contenu d'une carte reconstitué des ventes signées : pour chaque emplacement, la dernière vente qui l'a écrit. La carte n'est
/// pas lue ; ce qui n'est pas encore arrivé au serveur n'y figure pas. <c>soldUntil</c> rend le contenu tel qu'il était à une heure
/// passée.
/// </summary>
internal static class CardContents
{
    public static async Task<CardContentsData> ReadAsync(
        JanusDbContext db, int organizationId, string cardUid, CancellationToken cancellationToken, DateTimeOffset? soldUntil = null)
    {
        var sales = await db.Sales.AsNoTracking()
            .Where(s => s.OrganizationId == organizationId && s.CardUid == cardUid && s.Type != SaleTypes.NewCardFee && (soldUntil == null || s.SoldAt <= soldUntil))
            .OrderBy(s => s.Id)
            .Select(s => new
            {
                s.Type, s.ProfileCode, s.ProfileLastServiceDay, s.CardLastServiceDay, s.ProductCode, s.ContractIndex,
                s.FirstServiceDay, s.LastServiceDay, s.CounterCode, s.SaleNumber
            })
            .ToListAsync(cancellationToken);
        var latest = sales.Where(s => SaleTypes.WritesContract(s.Type)).GroupBy(s => (int)s.ContractIndex!.Value).Select(g => g.Last()).OrderBy(s => s.ContractIndex).ToList();
        var codes = latest.Select(s => s.ProductCode).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Include(p => p.Sections)
            .Where(p => p.OrganizationId == organizationId && codes.Contains(p.Code))
            .ToDictionaryAsync(p => p.Code, StringComparer.Ordinal, cancellationToken);
        var known = latest.Where(s => products.ContainsKey(s.ProductCode!)).ToList();

        var profile = sales.LastOrDefault(s => SaleTypes.AttributesProfile(s.Type));
        var cardLastDay = sales.LastOrDefault(s => s.CardLastServiceDay is not null)?.CardLastServiceDay;
        var views = known.Select(s =>
        {
            var product = products[s.ProductCode!];
            return new CardContractView(s.ContractIndex!.Value, product.Code, product.Name, product.Variant, product.WholeNetwork,
                [.. product.Sections.Select(x => x.LineCode).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], s.FirstServiceDay!.Value, s.LastServiceDay!.Value);
        }).ToList();
        var contracts = known.Select(s =>
        {
            var product = products[s.ProductCode!];
            return new SubscriptionContract(s.ContractIndex!.Value, product.Code, s.FirstServiceDay!.Value, s.LastServiceDay!.Value,
                product.ToPerimeter(), ProductVariants.ToSubscriptionVariant(product.Variant), new SaleReference(s.CounterCode, s.SaleNumber));
        });
        var image = new SubscriptionCardImage(cardUid, cardLastDay ?? DateOnly.MaxValue, new CardProfile(profile?.ProfileCode ?? ProfileNatures.Civil, profile?.ProfileLastServiceDay), contracts, []);
        return new CardContentsData(profile?.ProfileCode, profile?.ProfileLastServiceDay, cardLastDay, views, image);
    }
}
