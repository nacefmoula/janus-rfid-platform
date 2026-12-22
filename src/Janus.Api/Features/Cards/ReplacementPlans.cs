using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Cards;

/// <summary>Profil à attribuer à la carte de remplacement (identifiants seulement, aucune identité).</summary>
public sealed record ReplacementProfileDto(
    string ProfileCode,
    DateOnly? ProfileLastServiceDay,
    DateOnly? CardLastServiceDay,
    long? HolderId,
    long? ProofId,
    DateOnly? ProofLastValidDay);

/// <summary>Abonnement à reconstituer.</summary>
public sealed record ReplacementContractDto(
    string OriginalSaleCounterCode,
    long OriginalSaleNumber,
    string ProductCode,
    int ContractIndex,
    DateOnly OriginalFirstServiceDay,
    DateOnly FirstServiceDay,
    DateOnly LastServiceDay);

/// <summary>
/// Plan de reconstitution d'une carte déclarée perdue ou volée (lot 7.2b-2, H10 et H11), calculé à la demande et jamais
/// stocké. Aucune donnée de porteur : le porteur et le justificatif ne sont cités que par leur identifiant, comme dans les
/// lignes de vente (G9).
/// </summary>
/// <param name="CardUid">Carte perdue ou volée.</param>
/// <param name="Reason">Motif de la déclaration.</param>
/// <param name="DeclaredAt">Heure de la déclaration.</param>
/// <param name="ServiceDay">Journée de service du plan.</param>
/// <param name="Profile">Profil à attribuer, ou null si aucune attribution n'a été reçue.</param>
/// <param name="Contracts">Abonnements à reconstituer, à 0.</param>
/// <param name="NewCardFeeMillimes">Frais de nouvelle carte de la grille en vigueur, ou null sans grille.</param>
/// <param name="GridVersion">Version de cette grille.</param>
/// <param name="NewCardFeeCharged">Les frais ont-ils déjà été encaissés pour cette carte ?</param>
/// <param name="ReplacementCardUid">Carte de remplacement déjà émise (vente reçue), ou null.</param>
/// <param name="EndedContracts">Contrats terminés : rien à reconstituer.</param>
/// <param name="AlreadyReconstituted">Contrats déjà reconstitués.</param>
/// <param name="UnreceivedContracts">
/// Contrats vus dans des passages de la carte, dont la vente n'est pas encore reçue : pas reconstituables pour l'instant
/// (ADR-010 §6.4).
/// </param>
public sealed record ReplacementPlanDto(
    string CardUid,
    string Reason,
    DateTimeOffset DeclaredAt,
    DateOnly ServiceDay,
    ReplacementProfileDto? Profile,
    IReadOnlyList<ReplacementContractDto> Contracts,
    int? NewCardFeeMillimes,
    int? GridVersion,
    bool NewCardFeeCharged,
    string? ReplacementCardUid,
    int EndedContracts,
    int AlreadyReconstituted,
    int UnreceivedContracts);

/// <summary>Remplacement à terminer (guichet guidé 1b-2) ; aucune donnée de porteur.</summary>
/// <param name="LostCardUid">Carte perdue ou volée.</param>
/// <param name="Reason">Motif de la déclaration.</param>
/// <param name="DeclaredAt">Heure de la déclaration.</param>
/// <param name="ReplacementCardUid">Carte de remplacement émise.</param>
/// <param name="State">État (<see cref="ReplacementProgress"/>).</param>
/// <param name="ContractsLeft">Abonnements à reconstituer.</param>
/// <param name="NewCardFeeCharged">Frais de nouvelle carte encaissés.</param>
/// <param name="UnreceivedContracts">Contrats dont la vente n'est pas encore reçue.</param>
public sealed record IncompleteReplacementDto(
    string LostCardUid, string Reason, DateTimeOffset DeclaredAt, string ReplacementCardUid, string State, int ContractsLeft, bool NewCardFeeCharged, int UnreceivedContracts);

/// <summary>Page de la liste : elle peut être vide et avoir une suite.</summary>
/// <param name="Items">Remplacements à terminer parmi les déclarations parcourues.</param>
/// <param name="NextAfter">Valeur de <c>after</c> pour la page suivante, ou null après la dernière déclaration.</param>
public sealed record IncompleteReplacementsDto(IReadOnlyList<IncompleteReplacementDto> Items, long? NextAfter);

/// <summary>Chargement des faits et calcul du plan de reconstitution (règle <see cref="ReplacementPlanner"/> du domaine).</summary>
public static class ReplacementPlans
{
    /// <summary>Déclarations parcourues par page de la liste des remplacements à terminer.</summary>
    public const int PageSize = 200;

    /// <summary>Ce que la plateforme a reçu du remplacement d'une carte perdue.</summary>
    /// <param name="CardUid">Carte de remplacement émise, ou null (frais reçus sans émission).</param>
    /// <param name="FeeCharged">Frais de nouvelle carte encaissés.</param>
    internal sealed record IssuedReplacement(string? CardUid, bool FeeCharged);

    /// <summary>
    /// Plan de la carte déclarée <paramref name="cardId"/> de l'organisation <paramref name="organizationId"/> ; null si la
    /// carte n'est pas déclarée perdue ou volée.
    /// </summary>
    public static async Task<ReplacementPlanDto?> LoadAsync(JanusDbContext db, int organizationId, int cardId, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var declaration = await db.CardLossDeclarations.AsNoTracking()
            .Where(d => d.CardId == cardId && d.OrganizationId == organizationId)
            .Select(d => new { d.Reason, d.DeclaredAt })
            .SingleOrDefaultAsync(cancellationToken);
        if (declaration is null)
            return null;
        var uid = await db.Cards.AsNoTracking().Where(c => c.Id == cardId).Select(c => c.Uid).SingleAsync(cancellationToken);

        var sales = await SalesAsync(db, organizationId, [cardId], cancellationToken);
        var reconstituted = await ReconstitutedAsync(db, organizationId, sales, cancellationToken);
        var linkedHolder = await db.CardHolders.AsNoTracking().Where(l => l.CardId == cardId).Select(l => (long?)l.HolderId).SingleOrDefaultAsync(cancellationToken);
        var proof = await ProofFactAsync(db, organizationId, sales, today, cancellationToken);
        var plan = ReplacementPlanner.Plan(today, sales, reconstituted, linkedHolder, proof);

        var grids = await db.PriceGrids.AsNoTracking().Where(g => g.OrganizationId == organizationId && g.EffectiveFrom <= today).ToListAsync(cancellationToken);
        var grid = VersionSchedule.InEffect(grids, today);
        var issued = (await IssuedAsync(db, organizationId, [uid], cancellationToken)).GetValueOrDefault(uid);
        var unreceived = (await UnreceivedAsync(db, organizationId, [cardId], cancellationToken)).GetValueOrDefault(cardId);

        var profile = plan.Profile is not { } p ? null
            : new ReplacementProfileDto(p.ProfileCode, p.ProfileLastServiceDay, p.CardLastServiceDay, p.HolderId, p.ProofId, p.ProofLastValidDay);
        return new ReplacementPlanDto(uid, declaration.Reason, declaration.DeclaredAt, today, profile,
            [.. plan.Contracts.Select(c => new ReplacementContractDto(c.OriginalSaleCounterCode, c.OriginalSaleNumber, c.ProductCode,
                c.ContractIndex, c.OriginalFirstServiceDay, c.FirstServiceDay, c.LastServiceDay))],
            grid?.NewCardFeeMillimes, grid?.Version, issued?.FeeCharged ?? false, issued?.CardUid, plan.EndedContracts, plan.AlreadyReconstituted, unreceived);
    }

    /// <summary>
    /// Remplacements à terminer de l'organisation (guichet guidé 1b-2), dans l'ordre des déclarations. Une page parcourt au
    /// plus <see cref="PageSize"/> déclarations en un nombre fixe de requêtes, sans charger de plan complet : ni profil, ni
    /// justificatif, ni grille. La règle est celle du plan (<see cref="ReplacementPlanner"/>), sur les mêmes faits.
    /// </summary>
    public static async Task<IncompleteReplacementsDto> IncompleteAsync(JanusDbContext db, int organizationId, long after, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var page = await db.CardLossDeclarations.AsNoTracking()
            .Where(d => d.OrganizationId == organizationId && d.Id > after)
            .OrderBy(d => d.Id)
            .Take(PageSize + 1)
            .Join(db.Cards, d => d.CardId, c => c.Id, (d, c) => new { d.Id, d.CardId, c.Uid, d.Reason, d.DeclaredAt })
            .OrderBy(d => d.Id)
            .ToListAsync(cancellationToken);
        var nextAfter = page.Count > PageSize ? page[PageSize - 1].Id : (long?)null;
        var declared = page.Take(PageSize).ToList();

        // Une carte perdue sans carte de remplacement n'est pas « à terminer » : son client est à recevoir (fiche du client).
        var issued = await IssuedAsync(db, organizationId, [.. declared.Select(d => d.Uid)], cancellationToken);
        var replaced = declared.Where(d => issued.GetValueOrDefault(d.Uid)?.CardUid is not null).ToList();
        int[] cardIds = [.. replaced.Select(d => d.CardId)];
        var sales = await SalesAsync(db, organizationId, cardIds, cancellationToken);
        var reconstituted = await ReconstitutedAsync(db, organizationId, sales, cancellationToken);
        var unreceived = await UnreceivedAsync(db, organizationId, cardIds, cancellationToken);
        var byCard = sales.ToLookup(s => s.CardId);

        var items = new List<IncompleteReplacementDto>();
        foreach (var d in replaced)
        {
            var (newUid, feeCharged) = issued[d.Uid];
            var contracts = ReplacementPlanner.Plan(today, byCard[d.CardId], reconstituted, linkedHolderId: null, proof: null).Contracts.Count;
            var missing = unreceived.GetValueOrDefault(d.CardId);
            if (ReplacementProgress.Of(contracts, feeCharged, missing) is { } state)
                items.Add(new IncompleteReplacementDto(d.Uid, d.Reason, d.DeclaredAt, newUid!, state, contracts, feeCharged, missing));
        }
        return new IncompleteReplacementsDto(items, nextAfter);
    }

    /// <summary>Carte de remplacement déjà émise pour chaque carte perdue (vente reçue), et frais déjà encaissés.</summary>
    internal static async Task<Dictionary<string, IssuedReplacement>> IssuedAsync(JanusDbContext db, int organizationId, IReadOnlyList<string> lostUids, CancellationToken cancellationToken)
    {
        var sales = await db.Sales.AsNoTracking()
            .Where(s => s.OrganizationId == organizationId && s.ReplacedCardUid != null && lostUids.Contains(s.ReplacedCardUid)
                && (s.Type == SaleTypes.CardIssue || s.Type == SaleTypes.NewCardFee))
            .OrderBy(s => s.Id)
            .Select(s => new { Lost = s.ReplacedCardUid!, s.Type, s.CardUid })
            .ToListAsync(cancellationToken);
        return sales.GroupBy(s => s.Lost).ToDictionary(g => g.Key, g => new IssuedReplacement(
            g.FirstOrDefault(s => s.Type == SaleTypes.CardIssue)?.CardUid, g.Any(s => s.Type == SaleTypes.NewCardFee)));
    }

    // Seules les ventes enregistrées comptent : une vente refusée (signature, chaîne, format) n'est jamais stockée.
    private static Task<List<LostCardSale>> SalesAsync(JanusDbContext db, int organizationId, int[] cardIds, CancellationToken cancellationToken) =>
        db.Sales.AsNoTracking()
            .Where(s => s.OrganizationId == organizationId && s.CardId != null && cardIds.Contains(s.CardId.Value))
            .Select(s => new LostCardSale
            {
                SaleId = s.Id,
                CardId = s.CardId,
                CounterCode = s.CounterCode,
                SaleNumber = s.SaleNumber,
                Type = s.Type,
                Result = s.Result,
                SoldAt = s.SoldAt,
                ProofId = s.ProofId,
                ProfileCode = s.ProfileCode,
                ProfileLastServiceDay = s.ProfileLastServiceDay,
                CardLastServiceDay = s.CardLastServiceDay,
                ProductCode = s.ProductCode,
                ContractIndex = s.ContractIndex,
                FirstServiceDay = s.FirstServiceDay,
                LastServiceDay = s.LastServiceDay,
            })
            .ToListAsync(cancellationToken);

    private static async Task<HashSet<long>> ReconstitutedAsync(JanusDbContext db, int organizationId, IEnumerable<LostCardSale> sales, CancellationToken cancellationToken)
    {
        var saleIds = sales.Select(s => s.SaleId).ToList();
        return (await db.Sales.AsNoTracking()
                .Where(r => r.OrganizationId == organizationId && r.OriginalSaleId != null && saleIds.Contains(r.OriginalSaleId.Value))
                .Select(r => r.OriginalSaleId!.Value)
                .ToListAsync(cancellationToken))
            .ToHashSet();
    }

    // Contrats vus dans des passages de chaque carte, dont la vente n'est pas encore reçue (ADR-010 §6.4).
    private static async Task<Dictionary<int, int>> UnreceivedAsync(JanusDbContext db, int organizationId, int[] cardIds, CancellationToken cancellationToken)
    {
        var contracts = await db.EdgePassages.AsNoTracking()
            .Where(p => p.OrganizationId == organizationId && p.CardId != null && cardIds.Contains(p.CardId.Value) && p.FormatVersion == 2
                && p.ContractSaleEquipmentId != null && p.ContractSaleNumber != null
                && !db.Sales.Any(s => s.OrganizationId == organizationId && s.CounterCode == p.ContractSaleEquipmentId && s.SaleNumber == p.ContractSaleNumber))
            .Select(p => new { CardId = p.CardId!.Value, p.ContractSaleEquipmentId, p.ContractSaleNumber })
            .Distinct()
            .ToListAsync(cancellationToken);
        return contracts.GroupBy(c => c.CardId).ToDictionary(g => g.Key, g => g.Count());
    }

    // Justificatif de la dernière attribution, vu aujourd'hui (HolderProofRules.Justifies) : retiré, expiré, porteur effacé
    // ou autre profil, il n'est pas repris par le plan.
    private static async Task<ReplacementProofFact?> ProofFactAsync(
        JanusDbContext db, int organizationId, IReadOnlyList<LostCardSale> sales, DateOnly today, CancellationToken cancellationToken)
    {
        var attribution = sales
            .Where(s => s.Result is SaleResults.Recorded or SaleResults.Anomaly && SaleTypes.AttributesProfile(s.Type) && s.ProfileCode is not null)
            .OrderBy(s => s.SoldAt).ThenBy(s => s.SaleId)
            .LastOrDefault();
        if (attribution?.ProofId is not { } proofId)
            return null;
        var proof = await db.HolderProofs.AsNoTracking().SingleOrDefaultAsync(p => p.Id == proofId && p.OrganizationId == organizationId, cancellationToken);
        if (proof is null)
            return null;
        var profileId = await db.Profiles.AsNoTracking()
            .Where(p => p.OrganizationId == organizationId && p.Code == attribution.ProfileCode)
            .Select(p => (int?)p.Id).SingleOrDefaultAsync(cancellationToken);
        var withdrawal = await db.HolderProofWithdrawals.AsNoTracking().SingleOrDefaultAsync(w => w.ProofId == proof.Id, cancellationToken);
        var erased = await db.Holders.AsNoTracking().Where(h => h.Id == proof.HolderId).Select(h => h.ErasedAt != null).SingleAsync(cancellationToken);
        var justifies = profileId is { } id && HolderProofRules.Justifies(proof, id, withdrawal, erased, today);
        return new ReplacementProofFact(proof.Id, justifies, proof.LastValidDay);
    }
}
