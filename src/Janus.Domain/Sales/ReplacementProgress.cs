namespace Janus.Domain.Sales;

/// <summary>Avancement d'un remplacement dont la carte est déjà émise (guichet guidé 1b-2).</summary>
public static class ReplacementProgress
{
    /// <summary>Il reste un abonnement à reconstituer ou les frais à encaisser : l'agent peut terminer.</summary>
    public const string Ready = "READY";
    /// <summary>
    /// Il ne manque que des ventes pas encore reçues par la plateforme. Rien à faire au guichet, et rien n'est bloqué : une
    /// vente perdue peut ne jamais arriver.
    /// </summary>
    public const string Waiting = "WAITING";

    /// <summary>État du remplacement, ou null s'il est terminé.</summary>
    /// <param name="contractsLeft">Abonnements du plan pas encore reconstitués.</param>
    /// <param name="feeCharged">Frais de nouvelle carte encaissés.</param>
    /// <param name="unreceivedContracts">Contrats vus dans des passages, dont la vente n'est pas reçue.</param>
    public static string? Of(int contractsLeft, bool feeCharged, int unreceivedContracts) =>
        contractsLeft > 0 || !feeCharged ? Ready
        : unreceivedContracts > 0 ? Waiting
        : null;
}
