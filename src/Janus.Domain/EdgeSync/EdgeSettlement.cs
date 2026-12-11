namespace Janus.Domain.EdgeSync;

/// <summary>
/// Règlement d'une écriture carte (lot 6A.2, ADR-009 §3.1 et §4.3 D5). Une ligne par résultat : passage réglé,
/// passage non réglé (compteur déjà utilisé), trou de compteurs comblé, ou passage arrivé après le comblement de
/// son trou. Append-only. Depuis le lot 7.0b (ADR-010 §10.1), le règlement ne suit que les compteurs : montants et
/// ajustement à 0, miroir avant et après égaux au solde de la carte, qu'il ne change pas ; les lignes antérieures
/// gardent les montants du compte miroir.
/// </summary>
public sealed class EdgeSettlement
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation de la carte.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Carte réglée.</summary>
    public int CardId { get; set; }
    /// <summary>UID de la carte.</summary>
    public required string CardUid { get; set; }
    /// <summary>Résultat (<see cref="EdgeSettlementOutcomes"/>).</summary>
    public required string Outcome { get; set; }
    /// <summary>Compteur de la carte après l'écriture ; pour un trou comblé, dernier compteur manquant.</summary>
    public long Counter { get; set; }
    /// <summary>Premier compteur manquant d'un trou comblé ; null sinon.</summary>
    public long? GapFromCounter { get; set; }
    /// <summary>Passage réglé ; null pour un trou comblé ou une vente.</summary>
    public long? EdgePassageId { get; set; }
    /// <summary>Vente au guichet réglée (écriture carte, lot 7.2a) ; null pour un trou comblé ou un passage.</summary>
    public long? SaleId { get; set; }
    /// <summary>Débit écrit au journal.</summary>
    public int DebitMillimes { get; set; }
    /// <summary>Crédit écrit au journal.</summary>
    public int CreditMillimes { get; set; }
    /// <summary>Ajustement signé écrit au journal.</summary>
    public int AdjustmentMillimes { get; set; }
    /// <summary>Motif de l'ajustement (<see cref="EdgeAdjustmentReasons"/>) ; null sans ajustement.</summary>
    public string? AdjustmentReason { get; set; }
    /// <summary>Compte miroir avant ce règlement.</summary>
    public int MirrorBeforeMillimes { get; set; }
    /// <summary>Compte miroir après ce règlement.</summary>
    public int MirrorAfterMillimes { get; set; }
    /// <summary>
    /// Lignes du lot 6A.2 : plus grand identifiant du journal de la carte après ce règlement. 0 depuis le lot 7.0b
    /// (le règlement n'écrit plus au journal).
    /// </summary>
    public long LedgerWatermark { get; set; }
    /// <summary>Règlement.</summary>
    public DateTimeOffset SettledAt { get; set; }
}

/// <summary>Résultats d'un règlement (table <c>EdgeSettlements</c>, label de métrique borné). Valeurs contractuelles.</summary>
public static class EdgeSettlementOutcomes
{
    /// <summary>Passage réglé dans la suite des compteurs.</summary>
    public const string Posted = "POSTED";
    /// <summary>Second passage au même compteur : non comptabilisé, anomalie <see cref="EdgeAnomalyTypes.CardCounterRewind"/>.</summary>
    public const string RewindNotPosted = "REWIND_NOT_POSTED";
    /// <summary>Trou de compteurs comblé après le délai d'attente, anomalie <see cref="EdgeAnomalyTypes.CardCounterGap"/>.</summary>
    public const string GapClosed = "GAP_CLOSED";
    /// <summary>Passage arrivé après le comblement de son trou : rattaché à sa place dans la suite.</summary>
    public const string LateAfterGap = "LATE_AFTER_GAP";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Posted, RewindNotPosted, GapClosed, LateAfterGap];
}

/// <summary>
/// Motifs d'un ajustement du compte miroir (colonne <c>Reason</c> du journal, <c>EdgeSettlements</c> et détail de
/// l'anomalie). Valeurs contractuelles de l'historique du lot 6A.2 : plus écrites depuis le lot 7.0b.
/// </summary>
public static class EdgeAdjustmentReasons
{
    /// <summary>
    /// Le miroir a reçu un crédit en ligne (<c>POST /api/cards/{uid}/credits</c>) jamais inscrit sur la carte :
    /// l'ajustement le retire du miroir. Risque connu jusqu'au lot 6B, qui transforme le crédit en ligne en action.
    /// </summary>
    public const string OnlineCreditNotOnCard = "ONLINE_CREDIT_NOT_ON_CARD";
    /// <summary>Le miroir a bougé en ligne (débit en ligne, correction administrative) sans écriture sur la carte.</summary>
    public const string OnlineOperationNotOnCard = "ONLINE_OPERATION_NOT_ON_CARD";
    /// <summary>Écart inexpliqué entre la carte et le miroir.</summary>
    public const string CardMirrorDrift = "CARD_MIRROR_DRIFT";
    /// <summary>Débit et crédit du passage incohérents avec les soldes scellés : seul le montant net est écrit.</summary>
    public const string IncoherentAmounts = "INCOHERENT_AMOUNTS";
    /// <summary>Trou de compteurs comblé après le délai d'attente.</summary>
    public const string CounterGap = "COUNTER_GAP";
    /// <summary>Inverse d'un passage déjà compris dans le comblement de son trou.</summary>
    public const string LateAfterGap = "LATE_AFTER_GAP";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } =
        [OnlineCreditNotOnCard, OnlineOperationNotOnCard, CardMirrorDrift, IncoherentAmounts, CounterGap, LateAfterGap];
}
