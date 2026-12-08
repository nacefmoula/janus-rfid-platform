namespace Janus.Domain.Wallet;

/// <summary>
/// Types de mouvements du journal comptable (WalletLedgerEntries). Toute valeur ajoutée ici doit l'être aussi
/// dans la contrainte CHECK CK_WalletLedgerEntries_EntryType (nouvelle migration).
/// </summary>
public static class LedgerEntryTypes
{
    /// <summary>Solde initial d'une carte (création ou reprise des soldes existants lors de la migration).</summary>
    public const string OpeningBalance = "OPENING_BALANCE";
    /// <summary>Débit d'une validation acceptée par un terminal (montant négatif).</summary>
    public const string FareDebit = "FARE_DEBIT";
    /// <summary>Crédit administratif idempotent (recharge, montant positif).</summary>
    public const string AdminCredit = "ADMIN_CREDIT";
    /// <summary>Correction administrative exceptionnelle du solde (delta signé, motif obligatoire côté audit).</summary>
    public const string AdminAdjustment = "ADMIN_ADJUSTMENT";
    /// <summary>
    /// Crédit inscrit sur la carte par une borne (actions de recharge appliquées, ADR-009 §2.4), réglé sur le
    /// compte miroir au lot 6A.2 : un seul crédit par écriture carte, du montant garanti par le sceau.
    /// </summary>
    public const string ActionCredit = "ACTION_CREDIT";
    /// <summary>
    /// Ajustement du compte miroir sur le contenu de la carte (ADR-009 §3.1) : écart avec le miroir, trou de
    /// compteur comblé, ou passage arrivé après le comblement. Delta signé, motif obligatoire.
    /// </summary>
    public const string ReconciliationAdjustment = "RECONCILIATION_ADJUSTMENT";

    /// <summary>Toutes les valeurs, dans l'ordre de la contrainte <c>CK_WalletLedgerEntries_EntryType</c>.</summary>
    public static IReadOnlyList<string> All { get; } =
        [OpeningBalance, FareDebit, AdminCredit, AdminAdjustment, ActionCredit, ReconciliationAdjustment];
}
