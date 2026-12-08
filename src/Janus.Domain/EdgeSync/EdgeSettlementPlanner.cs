using System.Globalization;
using Janus.Domain.Wallet;

namespace Janus.Domain.EdgeSync;

/// <summary>Origine probable d'un écart entre la carte et le miroir : mouvements du miroir depuis le dernier règlement.</summary>
public enum MirrorDriftOrigin
{
    /// <summary>Aucun mouvement en ligne depuis le dernier règlement.</summary>
    None = 0,
    /// <summary>Au moins un crédit en ligne, jamais inscrit sur la carte.</summary>
    OnlineCredit = 1,
    /// <summary>D'autres mouvements en ligne (débit en ligne, correction administrative).</summary>
    OnlineOperation = 2
}

/// <summary>
/// Écriture carte à régler : passage confirmé, au sceau valide, d'une carte connue. Les soldes avant et après
/// et le compteur sont garantis par le sceau ; le débit est déclaré par la borne.
/// </summary>
public sealed record SettlementCandidate
{
    /// <summary>Passage remonté.</summary>
    public required long EdgePassageId { get; init; }
    /// <summary>Borne qui a écrit la carte.</summary>
    public required string TerminalId { get; init; }
    /// <summary>Identifiant d'idempotence du passage.</summary>
    public required Guid EventId { get; init; }
    /// <summary>Compteur de la carte après l'écriture.</summary>
    public required long Counter { get; init; }
    /// <summary>Solde de la carte avant l'écriture.</summary>
    public required int WalletBeforeMillimes { get; init; }
    /// <summary>Solde de la carte après l'écriture.</summary>
    public required int WalletAfterMillimes { get; init; }
    /// <summary>Débit déclaré par la borne.</summary>
    public required int DebitMillimes { get; init; }
    /// <summary>Des actions de recharge ont été appliquées par cette écriture.</summary>
    public required bool HasAppliedActions { get; init; }
    /// <summary>Réception par la plateforme.</summary>
    public required DateTimeOffset ReceivedAt { get; init; }
}

/// <summary>État de la suite des compteurs d'une carte, lu sous le verrou de la carte.</summary>
/// <param name="HeadCounter">Dernier compteur réglé (passage réglé ou trou comblé) ; 0 si aucun.</param>
/// <param name="MirrorMillimes">Compte miroir (<c>Cards.BalanceMillimes</c>).</param>
/// <param name="OccupiedCounters">Compteurs déjà portés par un passage réglé ou arrivé après le comblement, parmi ceux des candidats.</param>
/// <param name="DriftOrigin">Mouvements du miroir depuis le dernier règlement.</param>
public sealed record SettlementChainState(long HeadCounter, int MirrorMillimes, IReadOnlySet<long> OccupiedCounters, MirrorDriftOrigin DriftOrigin);

/// <summary>Écriture au journal produite par un règlement.</summary>
/// <param name="EntryType">Type (<see cref="LedgerEntryTypes"/>).</param>
/// <param name="AmountMillimes">Montant signé, jamais nul.</param>
/// <param name="IdempotencyKey">Clé contractuelle (<see cref="LedgerIdempotencyKeys"/>).</param>
/// <param name="Reason">Motif d'un ajustement (<see cref="EdgeAdjustmentReasons"/>).</param>
public sealed record SettlementMovement(string EntryType, int AmountMillimes, string IdempotencyKey, string? Reason);

/// <summary>Une étape du règlement d'une carte, à écrire telle quelle dans une même transaction.</summary>
public sealed record SettlementStep
{
    /// <summary>Résultat (<see cref="EdgeSettlementOutcomes"/>).</summary>
    public required string Outcome { get; init; }
    /// <summary>Compteur réglé ; pour un trou, dernier compteur manquant.</summary>
    public required long Counter { get; init; }
    /// <summary>Premier compteur manquant d'un trou comblé.</summary>
    public long? GapFromCounter { get; init; }
    /// <summary>Passage réglé ; pour un trou, le passage qui l'a révélé.</summary>
    public required SettlementCandidate Passage { get; init; }
    /// <summary>Écritures au journal, dans l'ordre (le solde après chacune reste positif ou nul).</summary>
    public required IReadOnlyList<SettlementMovement> Movements { get; init; }
    /// <summary>Anomalie levée (<see cref="EdgeAnomalyTypes"/>), ou null.</summary>
    public string? AnomalyType { get; init; }
    /// <summary>Détail lisible de l'anomalie.</summary>
    public string? AnomalyDetail { get; init; }
    /// <summary>Motif de l'ajustement, ou null.</summary>
    public string? AdjustmentReason { get; init; }
    /// <summary>Débit écrit.</summary>
    public int DebitMillimes { get; init; }
    /// <summary>Crédit écrit.</summary>
    public int CreditMillimes { get; init; }
    /// <summary>Ajustement signé écrit.</summary>
    public int AdjustmentMillimes { get; init; }
    /// <summary>Miroir avant l'étape.</summary>
    public required int MirrorBeforeMillimes { get; init; }
    /// <summary>Miroir après l'étape.</summary>
    public required int MirrorAfterMillimes { get; init; }
}

/// <summary>Plan de règlement d'une carte.</summary>
/// <param name="Steps">Étapes, dans l'ordre d'écriture.</param>
/// <param name="HeadCounter">Dernier compteur réglé après le plan.</param>
/// <param name="MirrorMillimes">Miroir après le plan.</param>
/// <param name="WaitingForCounter">Premier compteur manquant encore attendu, ou null.</param>
/// <param name="WaitingSince">Réception du premier passage arrivé au-delà du trou, ou null.</param>
public sealed record SettlementPlan(IReadOnlyList<SettlementStep> Steps, long HeadCounter, int MirrorMillimes, long? WaitingForCounter, DateTimeOffset? WaitingSince);

/// <summary>
/// Règlement des passages remontés sur le compte miroir (lot 6A.2, ADR-009 §3.1, décisions D5 et S1 à S9 du
/// 8 décembre 2026). Fonction pure : l'API charge l'état sous le verrou de la carte et écrit le plan.
/// <list type="bullet">
/// <item>Les écritures se règlent dans l'ordre du compteur de la carte, à partir de 0 (la première porte le compteur 1).</item>
/// <item>Un passage refusé avec une action appliquée (K12) avance le compteur : il se règle avec son crédit, sans débit.</item>
/// <item>Un solde avant différent du miroir est aligné par un ajustement (<c>MIRROR_MISMATCH</c>), avec son motif.</item>
/// <item>Un trou attend le délai (7 jours depuis la réception du premier passage au-delà), puis est comblé (<c>CARD_COUNTER_GAP</c>).</item>
/// <item>Un passage arrivé après le comblement est écrit avec un ajustement inverse : le miroir ne change pas (S8).</item>
/// <item>Un compteur déjà réglé n'est pas réglé une seconde fois (<c>CARD_COUNTER_REWIND</c>).</item>
/// </list>
/// Le miroir n'est jamais négatif : il suit les soldes de la carte, scellés et positifs.
/// </summary>
public static class EdgeSettlementPlanner
{
    /// <summary>Calcule le plan de règlement d'une carte.</summary>
    /// <param name="cardId">Carte (clés du journal).</param>
    /// <param name="chain">État de la suite, lu sous le verrou de la carte.</param>
    /// <param name="candidates">Écritures carte pas encore réglées.</param>
    /// <param name="now">Heure de la plateforme.</param>
    /// <param name="gapDeadline">Attente d'un compteur manquant avant de combler le trou.</param>
    public static SettlementPlan Plan(int cardId, SettlementChainState chain, IEnumerable<SettlementCandidate> candidates, DateTimeOffset now, TimeSpan gapDeadline)
    {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(candidates);
        if (chain.HeadCounter < 0 || chain.MirrorMillimes < 0)
            throw new ArgumentOutOfRangeException(nameof(chain), "The chain head and the mirror are never negative.");

        // Ordre du compteur ; à compteur égal, le premier reçu est réglé, l'autre est un doublon (S9).
        var ordered = candidates.OrderBy(c => c.Counter).ThenBy(c => c.ReceivedAt).ThenBy(c => c.EdgePassageId).ToList();
        var head = chain.HeadCounter;
        var mirror = chain.MirrorMillimes;
        var occupied = new HashSet<long>(chain.OccupiedCounters);
        var drift = chain.DriftOrigin;
        var steps = new List<SettlementStep>();

        for (var i = 0; i < ordered.Count; i++)
        {
            var candidate = ordered[i];
            if (candidate.Counter <= head)
            {
                // Sous la tête : soit le compteur est déjà porté par un passage (doublon), soit il était dans un trou comblé.
                steps.Add(candidate.Counter < 1 || !occupied.Add(candidate.Counter)
                    ? Rewind(candidate, mirror)
                    : Late(cardId, candidate, mirror));
                continue;
            }

            if (candidate.Counter > head + 1)
            {
                var waitingSince = ordered.Skip(i).Min(c => c.ReceivedAt);
                if (now - waitingSince < gapDeadline)
                    return new SettlementPlan(steps, head, mirror, head + 1, waitingSince);
                var gap = Gap(cardId, head + 1, candidate.Counter - 1, candidate, mirror);
                steps.Add(gap);
                mirror = gap.MirrorAfterMillimes;
                head = candidate.Counter - 1;
                drift = MirrorDriftOrigin.None;
            }

            var posted = Post(cardId, candidate, mirror, drift);
            steps.Add(posted);
            mirror = posted.MirrorAfterMillimes;
            head = candidate.Counter;
            occupied.Add(candidate.Counter);
            drift = MirrorDriftOrigin.None;
        }

        return new SettlementPlan(steps, head, mirror, null, null);
    }

    private static SettlementStep Post(int cardId, SettlementCandidate passage, int mirror, MirrorDriftOrigin drift)
    {
        var movements = new List<SettlementMovement>();
        if (Split(passage) is not { } split)
        {
            // Débit et crédit incohérents avec les soldes scellés : seul le montant net, garanti par la carte, est écrit.
            var net = passage.WalletAfterMillimes - mirror;
            if (net != 0)
                movements.Add(new SettlementMovement(LedgerEntryTypes.ReconciliationAdjustment, net,
                    LedgerIdempotencyKeys.EdgeAdjust(cardId, passage.Counter), EdgeAdjustmentReasons.IncoherentAmounts));
            return new SettlementStep
            {
                Outcome = EdgeSettlementOutcomes.Posted,
                Counter = passage.Counter,
                Passage = passage,
                Movements = movements,
                AnomalyType = EdgeAnomalyTypes.MirrorMismatch,
                AnomalyDetail = MismatchDetail(EdgeAdjustmentReasons.IncoherentAmounts, passage, mirror, net),
                AdjustmentReason = EdgeAdjustmentReasons.IncoherentAmounts,
                AdjustmentMillimes = net,
                MirrorBeforeMillimes = mirror,
                MirrorAfterMillimes = passage.WalletAfterMillimes,
            };
        }

        string? anomaly = null, detail = null, reason = null;
        var adjustment = passage.WalletBeforeMillimes - mirror;
        if (adjustment != 0)
        {
            reason = drift switch
            {
                MirrorDriftOrigin.OnlineCredit => EdgeAdjustmentReasons.OnlineCreditNotOnCard,
                MirrorDriftOrigin.OnlineOperation => EdgeAdjustmentReasons.OnlineOperationNotOnCard,
                _ => EdgeAdjustmentReasons.CardMirrorDrift,
            };
            anomaly = EdgeAnomalyTypes.MirrorMismatch;
            detail = MismatchDetail(reason, passage, mirror, adjustment);
            movements.Add(new SettlementMovement(LedgerEntryTypes.ReconciliationAdjustment, adjustment,
                LedgerIdempotencyKeys.EdgeAdjust(cardId, passage.Counter), reason));
        }
        // Ordre de la carte : les actions (étape 5) avant le débit ; le solde après chaque écriture reste positif.
        AddFareMovements(cardId, passage, split, movements, inverse: false);

        return new SettlementStep
        {
            Outcome = EdgeSettlementOutcomes.Posted,
            Counter = passage.Counter,
            Passage = passage,
            Movements = movements,
            AnomalyType = anomaly,
            AnomalyDetail = detail,
            AdjustmentReason = reason,
            DebitMillimes = split.Debit,
            CreditMillimes = split.Credit,
            AdjustmentMillimes = adjustment,
            MirrorBeforeMillimes = mirror,
            MirrorAfterMillimes = passage.WalletAfterMillimes,
        };
    }

    private static SettlementStep Gap(int cardId, long from, long to, SettlementCandidate revealedBy, int mirror)
    {
        var adjustment = revealedBy.WalletBeforeMillimes - mirror;
        var movements = adjustment == 0
            ? []
            : new[] { new SettlementMovement(LedgerEntryTypes.ReconciliationAdjustment, adjustment,
                LedgerIdempotencyKeys.EdgeGap(cardId, from, to), EdgeAdjustmentReasons.CounterGap) };
        return new SettlementStep
        {
            Outcome = EdgeSettlementOutcomes.GapClosed,
            Counter = to,
            GapFromCounter = from,
            Passage = revealedBy,
            Movements = movements,
            AnomalyType = EdgeAnomalyTypes.CardCounterGap,
            AnomalyDetail = Invariant($"counters={from}-{to}, mirror={mirror}, cardBefore={revealedBy.WalletBeforeMillimes}, adjustment={adjustment}"),
            AdjustmentReason = adjustment == 0 ? null : EdgeAdjustmentReasons.CounterGap,
            AdjustmentMillimes = adjustment,
            MirrorBeforeMillimes = mirror,
            MirrorAfterMillimes = revealedBy.WalletBeforeMillimes,
        };
    }

    // S8 : l'effet du passage est déjà dans le comblement du trou. Il est écrit pour rattacher la recette au vrai
    // passage, avec un ajustement inverse dans la même transaction : le miroir ne change pas.
    private static SettlementStep Late(int cardId, SettlementCandidate passage, int mirror)
    {
        if (Split(passage) is not { } split)
        {
            return new SettlementStep
            {
                Outcome = EdgeSettlementOutcomes.LateAfterGap,
                Counter = passage.Counter,
                Passage = passage,
                Movements = [],
                AnomalyType = EdgeAnomalyTypes.MirrorMismatch,
                AnomalyDetail = MismatchDetail(EdgeAdjustmentReasons.IncoherentAmounts, passage, mirror, 0),
                MirrorBeforeMillimes = mirror,
                MirrorAfterMillimes = mirror,
            };
        }

        var inverse = split.Debit - split.Credit;
        var movements = new List<SettlementMovement>();
        AddFareMovements(cardId, passage, split, movements, inverse: true);
        return new SettlementStep
        {
            Outcome = EdgeSettlementOutcomes.LateAfterGap,
            Counter = passage.Counter,
            Passage = passage,
            Movements = movements,
            AdjustmentReason = inverse == 0 ? null : EdgeAdjustmentReasons.LateAfterGap,
            DebitMillimes = split.Debit,
            CreditMillimes = split.Credit,
            AdjustmentMillimes = inverse,
            MirrorBeforeMillimes = mirror,
            MirrorAfterMillimes = mirror,
        };
    }

    private static SettlementStep Rewind(SettlementCandidate passage, int mirror) => new()
    {
        Outcome = EdgeSettlementOutcomes.RewindNotPosted,
        Counter = passage.Counter,
        Passage = passage,
        Movements = [],
        AnomalyType = EdgeAnomalyTypes.CardCounterRewind,
        AnomalyDetail = Invariant($"detectedBy=platform, counter={passage.Counter}"),
        MirrorBeforeMillimes = mirror,
        MirrorAfterMillimes = mirror,
    };

    // Crédit, puis ajustement inverse éventuel, puis débit : le solde après chaque écriture reste positif ou nul.
    private static void AddFareMovements(int cardId, SettlementCandidate passage, (int Debit, int Credit) split, List<SettlementMovement> movements, bool inverse)
    {
        if (split.Credit > 0)
            movements.Add(new SettlementMovement(LedgerEntryTypes.ActionCredit, split.Credit, LedgerIdempotencyKeys.EdgeCredit(cardId, passage.Counter), null));
        if (inverse && split.Debit != split.Credit)
            movements.Add(new SettlementMovement(LedgerEntryTypes.ReconciliationAdjustment, split.Debit - split.Credit,
                LedgerIdempotencyKeys.EdgeLate(cardId, passage.Counter), EdgeAdjustmentReasons.LateAfterGap));
        if (split.Debit > 0)
            movements.Add(new SettlementMovement(LedgerEntryTypes.FareDebit, -split.Debit, LedgerIdempotencyKeys.FareDebit(passage.TerminalId, passage.EventId), null));
    }

    /// <summary>
    /// Ventilation du passage : débit déclaré, crédit = net scellé + débit. Null si elle est incohérente
    /// (montant négatif, crédit sans action appliquée, ou hors capacité).
    /// </summary>
    private static (int Debit, int Credit)? Split(SettlementCandidate passage)
    {
        if (passage.DebitMillimes < 0 || passage.WalletBeforeMillimes < 0 || passage.WalletAfterMillimes < 0)
            return null;
        var credit = (long)passage.WalletAfterMillimes - passage.WalletBeforeMillimes + passage.DebitMillimes;
        if (credit < 0 || credit > int.MaxValue || (credit > 0 && !passage.HasAppliedActions))
            return null;
        return (passage.DebitMillimes, (int)credit);
    }

    private static string MismatchDetail(string reason, SettlementCandidate passage, int mirror, int adjustment) =>
        Invariant($"reason={reason}, counter={passage.Counter}, mirror={mirror}, cardBefore={passage.WalletBeforeMillimes}, cardAfter={passage.WalletAfterMillimes}, adjustment={adjustment}");

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
