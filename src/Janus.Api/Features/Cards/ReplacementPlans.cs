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

/// <summary>Chargement des faits et calcul du plan de reconstitution (règle <see cref="ReplacementPlanner"/> du domaine).</summary>
public static class ReplacementPlans
{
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

        // Seules les ventes enregistrées comptent : une vente refusée (signature, chaîne, format) n'est jamais stockée.
        var sales = await db.Sales.AsNoTracking()
            .Where(s => s.OrganizationId == organizationId && s.CardId == cardId)
            .Select(s => new LostCardSale
            {
                SaleId = s.Id,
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
        var saleIds = sales.Select(s => s.SaleId).ToList();
        var reconstituted = (await db.Sales.AsNoTracking()
                .Where(r => r.OrganizationId == organizationId && r.OriginalSaleId != null && saleIds.Contains(r.OriginalSaleId.Value))
                .Select(r => r.OriginalSaleId!.Value)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var linkedHolder = await db.CardHolders.AsNoTracking().Where(l => l.CardId == cardId).Select(l => (long?)l.HolderId).SingleOrDefaultAsync(cancellationToken);
        var proof = await ProofFactAsync(db, organizationId, sales, today, cancellationToken);
        var plan = ReplacementPlanner.Plan(today, sales, reconstituted, linkedHolder, proof);

        var grids = await db.PriceGrids.AsNoTracking().Where(g => g.OrganizationId == organizationId && g.EffectiveFrom <= today).ToListAsync(cancellationToken);
        var grid = VersionSchedule.InEffect(grids, today);
        var feeCharged = await db.Sales.AsNoTracking()
            .AnyAsync(s => s.OrganizationId == organizationId && s.Type == SaleTypes.NewCardFee && s.ReplacedCardUid == uid, cancellationToken);
        var replacement = await db.Sales.AsNoTracking()
            .Where(s => s.OrganizationId == organizationId && s.Type == SaleTypes.CardIssue && s.ReplacedCardUid == uid)
            .OrderBy(s => s.Id).Select(s => s.CardUid).FirstOrDefaultAsync(cancellationToken);
        var unreceived = await db.EdgePassages.AsNoTracking()
            .Where(p => p.OrganizationId == organizationId && p.CardId == cardId && p.FormatVersion == 2
                && p.ContractSaleEquipmentId != null && p.ContractSaleNumber != null
                && !db.Sales.Any(s => s.OrganizationId == organizationId && s.CounterCode == p.ContractSaleEquipmentId && s.SaleNumber == p.ContractSaleNumber))
            .Select(p => new { p.ContractSaleEquipmentId, p.ContractSaleNumber })
            .Distinct()
            .CountAsync(cancellationToken);

        var profile = plan.Profile is not { } p ? null
            : new ReplacementProfileDto(p.ProfileCode, p.ProfileLastServiceDay, p.CardLastServiceDay, p.HolderId, p.ProofId, p.ProofLastValidDay);
        return new ReplacementPlanDto(uid, declaration.Reason, declaration.DeclaredAt, today, profile,
            [.. plan.Contracts.Select(c => new ReplacementContractDto(c.OriginalSaleCounterCode, c.OriginalSaleNumber, c.ProductCode,
                c.ContractIndex, c.OriginalFirstServiceDay, c.FirstServiceDay, c.LastServiceDay))],
            grid?.NewCardFeeMillimes, grid?.Version, feeCharged, replacement, plan.EndedContracts, plan.AlreadyReconstituted, unreceived);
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
