using Janus.Domain.Cards;
using Janus.Domain.Organizations;
using Janus.Domain.Wallet;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Infrastructure.Persistence;

/// <summary>
/// Seed de démonstration (Development uniquement, REV-07). Chaque solde initial est inscrit au journal comptable
/// afin que l'invariant SUM(WalletLedgerEntries.AmountMillimes) == Cards.BalanceMillimes tienne aussi pour les cartes de démo.
/// Ces cartes servent uniquement aux parcours en ligne (simulateur, demo_scenario.py, crédit en ligne) : jusqu'au lot 6B,
/// un passage hors ligne réglé sur une carte créditée en ligne retirerait ce crédit du miroir (motif
/// ONLINE_CREDIT_NOT_ON_CARD, README §16 risque n° 13). Les passages hors ligne utilisent des cartes émises pour l'occasion.
/// </summary>
public static class DemoDataSeeder
{
    /// <summary>Crée les cartes de démonstration si la table Cards est vide.</summary>
    public static async Task SeedDemoCardsIfEmptyAsync(JanusDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (await db.Cards.AnyAsync())
        {
            return;
        }

        var demoCards = new[]
        {
            new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = "04A1B2C3D4E5F6", Status = CardStatus.Active, Label = "Carte démo active", BalanceMillimes = 10000 },
            new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = "04DEAD00000001", Status = CardStatus.Revoked, Label = "Carte démo révoquée", BalanceMillimes = 5000 }
        };

        db.Cards.AddRange(demoCards);
        foreach (var card in demoCards)
        {
            db.WalletLedgerEntries.Add(new WalletLedgerEntry
            {
                OrganizationId = card.OrganizationId,
                Card = card,
                CardUid = card.Uid,
                EntryType = LedgerEntryTypes.OpeningBalance,
                AmountMillimes = card.BalanceMillimes,
                BalanceAfterMillimes = card.BalanceMillimes,
                IdempotencyKey = LedgerIdempotencyKeys.SeedOpening(card.Uid),
                Actor = "SEED",
                Reason = "Carte de démonstration (Development)",
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        await db.SaveChangesAsync();
    }
}
