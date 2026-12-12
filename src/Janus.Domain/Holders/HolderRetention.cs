namespace Janus.Domain.Holders;

/// <summary>
/// Vente reçue qui cite le porteur ou l'une de ses cartes liées, vue par la conservation (lot 7.2c). Seules les ventes
/// enregistrées comptent (<c>RECORDED</c> ou <c>ANOMALY</c>) : une vente refusée n'est jamais stockée.
/// </summary>
/// <param name="ServiceDay">Journée de service de la vente.</param>
/// <param name="ContractLastDay">Dernière journée du contrat écrit (abonnement ou reconstitution), sinon null.</param>
/// <param name="ProfileLastDay">Fin du profil inscrite par une attribution (émission, renouvellement), sinon null.</param>
public sealed record HolderSaleFact(DateOnly ServiceDay, DateOnly? ContractLastDay, DateOnly? ProfileLastDay);

/// <summary>Justificatif du porteur, vu par la conservation.</summary>
/// <param name="LastValidDay">Dernière journée justifiée.</param>
/// <param name="WithdrawnOn">Journée du retrait, ou null.</param>
public sealed record HolderProofRetentionFact(DateOnly LastValidDay, DateOnly? WithdrawnOn);

/// <summary>Contrat écrit sur une carte liée au porteur (G9).</summary>
/// <param name="CardDeclared">La carte a-t-elle été déclarée perdue ou volée ? Ses contrats passent alors sur la carte de remplacement.</param>
/// <param name="LastServiceDay">Dernière journée du contrat.</param>
public sealed record HolderContractFact(bool CardDeclared, DateOnly LastServiceDay);

/// <summary>Contrats en cours d'un porteur (G9).</summary>
/// <param name="Count">Nombre de contrats dont la dernière journée est aujourd'hui ou plus tard.</param>
/// <param name="LastServiceDay">La plus tardive de leurs dernières journées, ou null s'il n'y en a aucun.</param>
public sealed record HolderRunningContracts(int Count, DateOnly? LastServiceDay)
{
    /// <summary>Aucun contrat en cours.</summary>
    public static HolderRunningContracts None { get; } = new(0, null);
}

/// <summary>
/// Conservation des données d'un porteur (lot 7.2c, ADR-010 §2.5, décisions G9 et G10 ; plan P1 à P8 validé par le
/// propriétaire). Fonctions pures : la plateforme charge les faits, ces règles décident.
/// <list type="bullet">
/// <item><b>Fin du but</b> (P1) : la plus tardive des journées suivantes : création du porteur ; journée de chaque vente
/// qui cite le porteur ou une carte liée ; dernière journée de chaque contrat de ces ventes ; fin de profil de chaque
/// attribution ; fin de chaque justificatif, ou sa journée de retrait si elle est plus tôt. La fin de vie d'une carte
/// (5 ans) n'en fait pas partie : elle garderait les données sans raison.</item>
/// <item><b>Échéance</b> (P2) : le porteur est gardé exactement <c>RetentionDays</c> journées après la fin du but, et
/// purgé le lendemain.</item>
/// <item><b>Contrats en cours</b> (P5, G9) : un contrat d'une carte liée non déclarée perdue ou volée dont la dernière
/// journée est aujourd'hui ou plus tard. Tant qu'il en existe un, l'effacement manuel est refusé, quel que soit le motif.</item>
/// </list>
/// </summary>
public static class HolderRetention
{
    /// <summary>Durée de conservation par défaut après la fin du but, en journées (G10).</summary>
    public const int DefaultRetentionDays = 365;
    /// <summary>Durée minimale acceptée.</summary>
    public const int MinRetentionDays = 30;
    /// <summary>Durée maximale acceptée (10 ans).</summary>
    public const int MaxRetentionDays = 3650;
    /// <summary>Nombre maximal de porteurs purgés par passage de la tâche (P6).</summary>
    public const int MaxPurgesPerPass = 200;
    /// <summary>Acteur des purges automatiques (G10).</summary>
    public const string SystemActor = "SYSTEM";

    /// <summary>La durée de conservation est-elle dans les bornes ?</summary>
    public static bool IsValidRetentionDays(int days) => days is >= MinRetentionDays and <= MaxRetentionDays;

    /// <summary>Dernière journée justifiée par un justificatif : sa fin, ou sa journée de retrait si elle est plus tôt.</summary>
    public static DateOnly ProofEnd(HolderProofRetentionFact proof)
    {
        ArgumentNullException.ThrowIfNull(proof);
        return proof.WithdrawnOn is { } withdrawn && withdrawn < proof.LastValidDay ? withdrawn : proof.LastValidDay;
    }

    /// <summary>Fin du but du porteur (P1).</summary>
    /// <param name="createdOn">Journée de service de la création du porteur.</param>
    /// <param name="sales">Ventes reçues qui citent le porteur ou une de ses cartes liées.</param>
    /// <param name="proofs">Justificatifs du porteur.</param>
    public static DateOnly EndOfPurpose(DateOnly createdOn, IEnumerable<HolderSaleFact> sales, IEnumerable<HolderProofRetentionFact> proofs)
    {
        ArgumentNullException.ThrowIfNull(sales);
        ArgumentNullException.ThrowIfNull(proofs);
        var end = createdOn;
        foreach (var sale in sales)
        {
            end = Later(end, sale.ServiceDay);
            if (sale.ContractLastDay is { } contractEnd)
                end = Later(end, contractEnd);
            if (sale.ProfileLastDay is { } profileEnd)
                end = Later(end, profileEnd);
        }
        foreach (var proof in proofs)
            end = Later(end, ProofEnd(proof));
        return end;
    }

    /// <summary>Dernière journée de conservation : la fin du but plus la durée de conservation.</summary>
    public static DateOnly RetentionEndsOn(DateOnly endOfPurpose, int retentionDays)
    {
        EnsureValid(retentionDays);
        return endOfPurpose.AddDays(retentionDays);
    }

    /// <summary>Le porteur doit-il être purgé la journée <paramref name="today"/> (P2) ? Seulement après la dernière journée de conservation.</summary>
    public static bool IsDue(DateOnly endOfPurpose, DateOnly today, int retentionDays) => today > RetentionEndsOn(endOfPurpose, retentionDays);

    /// <summary>
    /// Journée limite de la purge : un porteur est dû si et seulement si sa fin du but est strictement avant cette journée
    /// (forme utilisée par la présélection SQL, équivalente à <see cref="IsDue"/>).
    /// </summary>
    public static DateOnly PurgeCutoff(DateOnly today, int retentionDays)
    {
        EnsureValid(retentionDays);
        return today.AddDays(-retentionDays);
    }

    /// <summary>Contrats en cours la journée <paramref name="today"/> (P5, G9), hors cartes déclarées perdues ou volées.</summary>
    public static HolderRunningContracts RunningContracts(IEnumerable<HolderContractFact> contracts, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(contracts);
        var running = contracts.Where(c => !c.CardDeclared && c.LastServiceDay >= today).ToList();
        return running.Count == 0 ? HolderRunningContracts.None : new HolderRunningContracts(running.Count, running.Max(c => c.LastServiceDay));
    }

    private static DateOnly Later(DateOnly a, DateOnly b) => b > a ? b : a;

    private static void EnsureValid(int retentionDays)
    {
        if (!IsValidRetentionDays(retentionDays))
            throw new ArgumentOutOfRangeException(nameof(retentionDays), retentionDays, $"Retention must be {MinRetentionDays} to {MaxRetentionDays} days.");
    }
}
