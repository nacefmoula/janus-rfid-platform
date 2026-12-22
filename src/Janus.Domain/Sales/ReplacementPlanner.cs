namespace Janus.Domain.Sales;

/// <summary>Vente reçue de la carte perdue ou volée, telle qu'enregistrée par la plateforme (lot 7.2b-2, H10).</summary>
public sealed record LostCardSale
{
    /// <summary>Identifiant de la vente enregistrée.</summary>
    public required long SaleId { get; init; }
    /// <summary>Carte de la vente, pour trier les ventes de plusieurs cartes lues ensemble.</summary>
    public int? CardId { get; init; }
    /// <summary>Guichet de la vente.</summary>
    public required string CounterCode { get; init; }
    /// <summary>Numéro de la vente.</summary>
    public required long SaleNumber { get; init; }
    /// <summary>Type (<see cref="SaleTypes"/>).</summary>
    public required string Type { get; init; }
    /// <summary>Résultat enregistré (<see cref="SaleResults.Recorded"/> ou <see cref="SaleResults.Anomaly"/>).</summary>
    public required string Result { get; init; }
    /// <summary>Heure de la vente selon le guichet.</summary>
    public required DateTimeOffset SoldAt { get; init; }
    /// <summary>Justificatif cité par une attribution de profil.</summary>
    public long? ProofId { get; init; }
    /// <summary>Profil inscrit par une attribution.</summary>
    public string? ProfileCode { get; init; }
    /// <summary>Dernière journée du profil inscrite par une attribution.</summary>
    public DateOnly? ProfileLastServiceDay { get; init; }
    /// <summary>Émission : dernière journée de la carte.</summary>
    public DateOnly? CardLastServiceDay { get; init; }
    /// <summary>Contrat : produit.</summary>
    public string? ProductCode { get; init; }
    /// <summary>Contrat : emplacement.</summary>
    public int? ContractIndex { get; init; }
    /// <summary>Contrat : première journée.</summary>
    public DateOnly? FirstServiceDay { get; init; }
    /// <summary>Contrat : dernière journée.</summary>
    public DateOnly? LastServiceDay { get; init; }
}

/// <summary>Justificatif de la dernière attribution de profil de la carte perdue, vu le jour du plan.</summary>
/// <param name="ProofId">Justificatif.</param>
/// <param name="JustifiesToday">Justifie-t-il encore le profil aujourd'hui (<see cref="Holders.HolderProofRules.Justifies"/>) ?</param>
/// <param name="LastValidDay">Dernière journée justifiée (fin du document pour une gratuité).</param>
public sealed record ReplacementProofFact(long ProofId, bool JustifiesToday, DateOnly LastValidDay);

/// <summary>Profil à attribuer à la carte de remplacement : celui de la dernière attribution de la carte perdue.</summary>
/// <param name="ProfileCode">Profil.</param>
/// <param name="ProfileLastServiceDay">Fin du profil inscrite sur la carte perdue (le guichet la recalcule le jour de l'émission).</param>
/// <param name="CardLastServiceDay">Dernière journée de la carte perdue, reprise pour la carte de remplacement.</param>
/// <param name="HolderId">Porteur lié à la carte perdue (identifiant seulement, hérité par la carte de remplacement, G8).</param>
/// <param name="ProofId">Justificatif à citer, s'il justifie encore le profil aujourd'hui ; sinon null (nouveau justificatif à contrôler).</param>
/// <param name="ProofLastValidDay">Dernière journée justifiée du justificatif cité.</param>
public sealed record ReplacementProfile(
    string ProfileCode,
    DateOnly? ProfileLastServiceDay,
    DateOnly? CardLastServiceDay,
    long? HolderId,
    long? ProofId,
    DateOnly? ProofLastValidDay);

/// <summary>Abonnement à reconstituer sur la carte de remplacement (ADR-010 §2.7).</summary>
/// <param name="OriginalSaleCounterCode">Guichet de la vente qui a écrit ce contrat sur la carte perdue.</param>
/// <param name="OriginalSaleNumber">Numéro de cette vente.</param>
/// <param name="ProductCode">Produit (inchangé).</param>
/// <param name="ContractIndex">Emplacement d'origine ; le guichet prend le premier libre s'il est occupé sur la nouvelle carte.</param>
/// <param name="OriginalFirstServiceDay">Première journée du contrat d'origine.</param>
/// <param name="FirstServiceDay">Première journée reconstituée : la plus tardive entre aujourd'hui et la première journée d'origine.</param>
/// <param name="LastServiceDay">Dernière journée (inchangée).</param>
public sealed record ReplacementContract(
    string OriginalSaleCounterCode,
    long OriginalSaleNumber,
    string ProductCode,
    int ContractIndex,
    DateOnly OriginalFirstServiceDay,
    DateOnly FirstServiceDay,
    DateOnly LastServiceDay);

/// <summary>Plan de reconstitution calculé (jamais stocké).</summary>
/// <param name="Profile">Profil à attribuer, ou null si aucune attribution de la carte perdue n'a été reçue.</param>
/// <param name="Contracts">Abonnements encore en cours ou à venir, par emplacement.</param>
/// <param name="EndedContracts">Contrats terminés avant aujourd'hui : rien à reconstituer.</param>
/// <param name="AlreadyReconstituted">Contrats déjà reconstitués par une autre vente.</param>
public sealed record ReplacementPlanResult(
    ReplacementProfile? Profile,
    IReadOnlyList<ReplacementContract> Contracts,
    int EndedContracts,
    int AlreadyReconstituted);

/// <summary>
/// Plan de reconstitution après perte ou vol (lot 7.2b-2, ADR-010 §2.7, décision H10) : fonction pure, calculée à la
/// demande et jamais stockée. Seules les ventes reçues par la plateforme comptent (une vente refusée n'est jamais
/// enregistrée) : un contrat vu dans des passages mais dont la vente n'est pas encore reçue n'est pas reconstituable
/// (ADR-010 §6.4), la plateforme le signale à part.
/// </summary>
public static class ReplacementPlanner
{
    /// <summary>Calcule le plan.</summary>
    /// <param name="today">Journée de service du plan.</param>
    /// <param name="sales">Ventes reçues de la carte perdue.</param>
    /// <param name="reconstitutedSaleIds">Ventes déjà citées comme vente d'origine par une reconstitution.</param>
    /// <param name="linkedHolderId">Porteur lié à la carte perdue, ou null (carte anonyme).</param>
    /// <param name="proof">Justificatif de la dernière attribution, vu aujourd'hui, ou null.</param>
    public static ReplacementPlanResult Plan(
        DateOnly today,
        IEnumerable<LostCardSale> sales,
        IReadOnlySet<long> reconstitutedSaleIds,
        long? linkedHolderId,
        ReplacementProofFact? proof)
    {
        ArgumentNullException.ThrowIfNull(sales);
        ArgumentNullException.ThrowIfNull(reconstitutedSaleIds);
        var received = sales
            .Where(s => s.Result is SaleResults.Recorded or SaleResults.Anomaly)
            .OrderBy(s => s.SoldAt)
            .ThenBy(s => s.SaleId)
            .ToList();

        // Un emplacement peut avoir été réutilisé après la fin de son contrat (G7) : seul le dernier contrat écrit compte.
        var contracts = new List<ReplacementContract>();
        var ended = 0;
        var reconstituted = 0;
        var current = received
            .Where(s => SaleTypes.WritesContract(s.Type) && s.ContractIndex is not null && s.ProductCode is not null
                && s.FirstServiceDay is not null && s.LastServiceDay is not null)
            .GroupBy(s => s.ContractIndex!.Value)
            .Select(g => g.Last())
            .OrderBy(s => s.ContractIndex);
        foreach (var sale in current)
        {
            if (sale.LastServiceDay!.Value < today)
            {
                ended++;
                continue;
            }
            if (reconstitutedSaleIds.Contains(sale.SaleId))
            {
                reconstituted++;
                continue;
            }
            contracts.Add(new ReplacementContract(sale.CounterCode, sale.SaleNumber, sale.ProductCode!, sale.ContractIndex!.Value,
                sale.FirstServiceDay!.Value, SaleRules.ReconstitutionFirstDay(today, sale.FirstServiceDay.Value), sale.LastServiceDay.Value));
        }

        var attribution = received.LastOrDefault(s => SaleTypes.AttributesProfile(s.Type) && s.ProfileCode is not null);
        var issue = received.LastOrDefault(s => s.Type == SaleTypes.CardIssue);
        ReplacementProfile? profile = null;
        if (attribution is not null)
        {
            // Le justificatif n'est repris que s'il justifie encore le profil aujourd'hui ; sinon le guichet en contrôle un nouveau.
            var kept = proof is { JustifiesToday: true } && proof.ProofId == attribution.ProofId ? proof : null;
            profile = new ReplacementProfile(attribution.ProfileCode!, attribution.ProfileLastServiceDay, issue?.CardLastServiceDay,
                linkedHolderId, kept?.ProofId, kept?.LastValidDay);
        }
        return new ReplacementPlanResult(profile, contracts, ended, reconstituted);
    }
}
