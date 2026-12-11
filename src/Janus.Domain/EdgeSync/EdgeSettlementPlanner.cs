using System.Globalization;

namespace Janus.Domain.EdgeSync;

/// <summary>
/// Écriture carte à régler, d'une carte connue, au sceau valide (le compteur est garanti par le sceau) : passage confirmé
/// d'une borne, ou vente au guichet qui a écrit la carte (lot 7.2a, décision G13). Les deux forment une seule suite.
/// </summary>
public sealed record SettlementCandidate
{
    /// <summary>Passage remonté ; null pour une vente.</summary>
    public long? EdgePassageId { get; init; }
    /// <summary>Vente au guichet ; null pour un passage.</summary>
    public long? SaleId { get; init; }
    /// <summary>Équipement qui a écrit la carte (borne ou guichet).</summary>
    public required string TerminalId { get; init; }
    /// <summary>Identifiant d'idempotence du passage ; null pour une vente.</summary>
    public Guid? EventId { get; init; }
    /// <summary>Compteur de la carte après l'écriture.</summary>
    public required long Counter { get; init; }
    /// <summary>Réception par la plateforme.</summary>
    public required DateTimeOffset ReceivedAt { get; init; }
}

/// <summary>État de la suite des compteurs d'une carte, lu sous le verrou de la carte.</summary>
/// <param name="HeadCounter">Dernier compteur réglé (passage réglé ou trou comblé) ; 0 si aucun.</param>
/// <param name="OccupiedCounters">Compteurs déjà portés par un passage réglé ou arrivé après le comblement, parmi ceux des candidats.</param>
public sealed record SettlementChainState(long HeadCounter, IReadOnlySet<long> OccupiedCounters);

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
    /// <summary>Anomalie levée (<see cref="EdgeAnomalyTypes"/>), ou null.</summary>
    public string? AnomalyType { get; init; }
    /// <summary>Détail lisible de l'anomalie.</summary>
    public string? AnomalyDetail { get; init; }
}

/// <summary>Plan de règlement d'une carte.</summary>
/// <param name="Steps">Étapes, dans l'ordre d'écriture.</param>
/// <param name="HeadCounter">Dernier compteur réglé après le plan.</param>
/// <param name="WaitingForCounter">Premier compteur manquant encore attendu, ou null.</param>
/// <param name="WaitingSince">Réception du premier passage arrivé au-delà du trou, ou null.</param>
public sealed record SettlementPlan(IReadOnlyList<SettlementStep> Steps, long HeadCounter, long? WaitingForCounter, DateTimeOffset? WaitingSince);

/// <summary>
/// Règlement des passages remontés : suite des compteurs de chaque carte (lot 6A.2, ADR-009 §3.1, décisions S1 à S9
/// du 8 décembre 2026 ; sans argent depuis le lot 7.0b, ADR-010 §10.1). Fonction pure : l'API charge l'état sous le
/// verrou de la carte et écrit le plan. Aucun montant : le règlement n'écrit jamais au journal comptable.
/// <list type="bullet">
/// <item>Les écritures se règlent dans l'ordre du compteur de la carte, à partir de 0 (la première porte le compteur 1).</item>
/// <item>Un trou attend le délai (7 jours depuis la réception du premier passage au-delà), puis est comblé (<c>CARD_COUNTER_GAP</c>).</item>
/// <item>Un passage arrivé après le comblement de son trou est rattaché (<c>LATE_AFTER_GAP</c>), sans anomalie.</item>
/// <item>Un compteur déjà réglé n'est pas réglé une seconde fois (<c>CARD_COUNTER_REWIND</c>).</item>
/// </list>
/// Une carte émise garde son compteur à 0 (aucune écriture à l'émission, ADR-010 §10.1) : ses passages se suivent
/// à partir de 1, quel que soit l'ordre d'arrivée des lots.
/// </summary>
public static class EdgeSettlementPlanner
{
    /// <summary>Calcule le plan de règlement d'une carte.</summary>
    /// <param name="chain">État de la suite, lu sous le verrou de la carte.</param>
    /// <param name="candidates">Écritures carte pas encore réglées.</param>
    /// <param name="now">Heure de la plateforme.</param>
    /// <param name="gapDeadline">Attente d'un compteur manquant avant de combler le trou.</param>
    public static SettlementPlan Plan(SettlementChainState chain, IEnumerable<SettlementCandidate> candidates, DateTimeOffset now, TimeSpan gapDeadline)
    {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(candidates);
        if (chain.HeadCounter < 0)
            throw new ArgumentOutOfRangeException(nameof(chain), "The chain head is never negative.");

        // Ordre du compteur ; à compteur égal, le premier reçu est réglé, l'autre est un doublon (S9).
        var ordered = candidates.OrderBy(c => c.Counter).ThenBy(c => c.ReceivedAt)
            .ThenBy(c => c.EdgePassageId ?? long.MaxValue).ThenBy(c => c.SaleId ?? long.MaxValue).ToList();
        var head = chain.HeadCounter;
        var occupied = new HashSet<long>(chain.OccupiedCounters);
        var steps = new List<SettlementStep>();

        for (var i = 0; i < ordered.Count; i++)
        {
            var candidate = ordered[i];
            if (candidate.Counter <= head)
            {
                // Sous la tête : soit le compteur est déjà porté par un passage (doublon), soit il était dans un trou comblé.
                steps.Add(candidate.Counter < 1 || !occupied.Add(candidate.Counter) ? Rewind(candidate) : Late(candidate));
                continue;
            }

            if (candidate.Counter > head + 1)
            {
                var waitingSince = ordered.Skip(i).Min(c => c.ReceivedAt);
                if (now - waitingSince < gapDeadline)
                    return new SettlementPlan(steps, head, head + 1, waitingSince);
                steps.Add(Gap(head + 1, candidate.Counter - 1, candidate));
            }

            steps.Add(new SettlementStep { Outcome = EdgeSettlementOutcomes.Posted, Counter = candidate.Counter, Passage = candidate });
            head = candidate.Counter;
            occupied.Add(candidate.Counter);
        }

        return new SettlementPlan(steps, head, null, null);
    }

    private static SettlementStep Gap(long from, long to, SettlementCandidate revealedBy) => new()
    {
        Outcome = EdgeSettlementOutcomes.GapClosed,
        Counter = to,
        GapFromCounter = from,
        Passage = revealedBy,
        AnomalyType = EdgeAnomalyTypes.CardCounterGap,
        AnomalyDetail = Invariant($"counters={from}-{to}"),
    };

    // S8 : le passage était dans un trou déjà comblé ; il est rattaché à sa place dans la suite.
    private static SettlementStep Late(SettlementCandidate passage) => new()
    {
        Outcome = EdgeSettlementOutcomes.LateAfterGap,
        Counter = passage.Counter,
        Passage = passage,
    };

    private static SettlementStep Rewind(SettlementCandidate passage) => new()
    {
        Outcome = EdgeSettlementOutcomes.RewindNotPosted,
        Counter = passage.Counter,
        Passage = passage,
        AnomalyType = EdgeAnomalyTypes.CardCounterRewind,
        AnomalyDetail = Invariant($"detectedBy=platform, counter={passage.Counter}"),
    };

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
