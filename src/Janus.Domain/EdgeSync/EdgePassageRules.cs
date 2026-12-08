using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Janus.Domain.Offline;
using Janus.Domain.Validations;

namespace Janus.Domain.EdgeSync;

/// <summary>
/// Paramètres des contrôles a posteriori de la plateforme (ADR-009 §3.2 et §3.1).
/// Valeurs par défaut de l'annexe B : tolérance d'horloge 2 min, autonomie 7 jours.
/// </summary>
public sealed record EdgeSyncSettings
{
    /// <summary>Valeurs de l'annexe B.</summary>
    public static EdgeSyncSettings Default { get; } = new(TimeSpan.FromMinutes(2), TimeSpan.FromDays(7), TimeSpan.FromDays(7));

    /// <summary>Crée un jeu de paramètres ; toutes les durées doivent être strictement positives.</summary>
    /// <param name="clockSkewTolerance">Écart toléré entre l'horloge d'un véhicule et celle de la plateforme.</param>
    /// <param name="staleEventAge">Âge au-delà duquel un passage est marqué <see cref="EdgeAnomalyTypes.StaleEvent"/>.</param>
    /// <param name="counterGapDeadline">Attente d'un passage manquant avant l'ajustement (règlement, lot 6A.2).</param>
    public EdgeSyncSettings(TimeSpan clockSkewTolerance, TimeSpan staleEventAge, TimeSpan counterGapDeadline)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(clockSkewTolerance, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(staleEventAge, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(counterGapDeadline, TimeSpan.Zero);
        ClockSkewTolerance = clockSkewTolerance;
        StaleEventAge = staleEventAge;
        CounterGapDeadline = counterGapDeadline;
    }

    /// <summary>Tolérance d'horloge (annexe B : 2 min).</summary>
    public TimeSpan ClockSkewTolerance { get; }
    /// <summary>Âge maximal d'un passage avant <see cref="EdgeAnomalyTypes.StaleEvent"/> (F-VAL-06 : 7 jours).</summary>
    public TimeSpan StaleEventAge { get; }
    /// <summary>Attente d'un passage manquant avant l'ajustement (ADR-009 §3.1 : 7 jours).</summary>
    public TimeSpan CounterGapDeadline { get; }
}

/// <summary>Contexte du contrôle d'un passage remonté, établi par la plateforme.</summary>
/// <param name="ReceivedAt">Heure de réception par la plateforme.</param>
/// <param name="ClockOffsetMs">Décalage de l'horloge du véhicule déclaré par le lot (positif : véhicule en avance).</param>
/// <param name="MacStatus">Résultat du contrôle du sceau par le SAM central.</param>
/// <param name="CardKnown">La carte existe dans l'organisation de la borne.</param>
/// <param name="PreviousTerminalSequence">Plus grande séquence déjà enregistrée pour la borne, ou null.</param>
public sealed record EdgeInspectionContext(
    DateTimeOffset ReceivedAt,
    long? ClockOffsetMs,
    EdgeMacStatus MacStatus,
    bool CardKnown,
    long? PreviousTerminalSequence);

/// <summary>Résultat du contrôle : anomalies dans l'ordre de <see cref="EdgeAnomalyTypes.All"/>, et heure corrigée.</summary>
/// <param name="Anomalies">Types d'anomalie, sans doublon.</param>
/// <param name="CorrectedOccurredAt">Heure corrigée en cas de <see cref="EdgeAnomalyTypes.ClockSkew"/>, sinon null.</param>
public sealed record EdgeInspection(IReadOnlyList<string> Anomalies, DateTimeOffset? CorrectedOccurredAt);

/// <summary>Raisons d'un résultat <see cref="EdgeEventResults.Invalid"/>. Valeurs contractuelles.</summary>
public static class EdgeInvalidReasons
{
    /// <summary>eventId absent.</summary>
    public const string EventId = "invalid_event_id";
    /// <summary>UID absent, non hexadécimal, ou hors de 4 à 10 octets.</summary>
    public const string CardUid = "invalid_card_uid";
    /// <summary>Heure absente.</summary>
    public const string OccurredAt = "invalid_occurred_at";
    /// <summary>Type d'événement autre que TRANSPORT_VALIDATION.</summary>
    public const string EventType = "invalid_event_type";
    /// <summary>Source de décision autre que CARD.</summary>
    public const string DecisionSource = "invalid_decision_source";
    /// <summary>Code inconnu (nature, état, décision, usage, origine de zone, marqueur).</summary>
    public const string UnknownCode = "unknown_code";
    /// <summary>Événement encore « en cours » : la borne le garde jusqu'à sa résolution.</summary>
    public const string InProgress = "event_in_progress";
    /// <summary>Séquence absente ou nulle.</summary>
    public const string Sequence = "invalid_sequence";
    /// <summary>Texte absent ou trop long (raison, ligne, zone, version de grille, raison d'abandon).</summary>
    public const string Text = "invalid_text";
    /// <summary>Montant, compteur ou numéro négatif.</summary>
    public const string Number = "invalid_number";
    /// <summary>Nature, état et décision incompatibles.</summary>
    public const string Inconsistent = "inconsistent_event";
    /// <summary>Écriture confirmée sans preuve complète, ou preuve sans écriture.</summary>
    public const string Proof = "invalid_proof";
}

/// <summary>
/// Règles de la plateforme sur un passage remonté (ADR-009 §2.2, §3 et §5). La plateforme ne rejoue
/// pas la règle de décision de la borne (elle n'a pas l'image de la carte) : elle vérifie la forme de
/// l'événement, puis le contrôle a posteriori. Un passage n'est jamais refusé : il est enregistré et marqué.
/// </summary>
public static class EdgePassageRules
{
    /// <summary>Vrai si l'UID normalisé est hexadécimal, de 4 à 10 octets (seuls UID scellables).</summary>
    public static bool IsSealableCardUid(string? normalizedUid) =>
        normalizedUid is { Length: >= 8 and <= 20 } && normalizedUid.Length % 2 == 0 && normalizedUid.All(Uri.IsHexDigit);

    /// <summary>Contrôle de forme ; retourne la raison du refus, ou null si l'événement est enregistrable.</summary>
    public static string? Validate(EdgePassageReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.EventId == Guid.Empty)
            return EdgeInvalidReasons.EventId;
        if (!IsSealableCardUid(report.CardUid))
            return EdgeInvalidReasons.CardUid;
        if (report.Sequence < 1)
            return EdgeInvalidReasons.Sequence;
        if (!IsCode(report.Reason) || !IsCode(report.LineId) || !IsCode(report.ZoneId)
            || !IsOptionalCode(report.FareGridVersion) || !IsOptionalCode(report.AbortReason))
            return EdgeInvalidReasons.Text;
        if (report.DebitMillimes < 0 || report.FareMillimes < 0 || report.WalletBeforeMillimes < 0 || report.WalletAfterMillimes < 0
            || report.ContractIndex < 0 || report.CardCounterRead < 0 || report.LastKnownCardCounter < 0 || report.ListVersion < 0
            || report.AppliedActionNumber < 0 || report.AppliedActionNumbers.Any(n => n < 1))
            return EdgeInvalidReasons.Number;
        if (!IsConsistent(report))
            return EdgeInvalidReasons.Inconsistent;
        return HasValidProof(report) ? null : EdgeInvalidReasons.Proof;
    }

    /// <summary>Contrôle a posteriori : anomalies et heure corrigée.</summary>
    public static EdgeInspection Inspect(EdgePassageReport report, EdgeInspectionContext context, EdgeSyncSettings settings)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(settings);
        var found = new HashSet<string>(StringComparer.Ordinal);

        if (context.MacStatus == EdgeMacStatus.Invalid)
            found.Add(EdgeAnomalyTypes.CardMacInvalid);
        if (report.Markers.HasFlag(OfflinePassageMarkers.CounterRewind))
            found.Add(EdgeAnomalyTypes.CardCounterRewind);

        var corrected = CorrectClock(report.OccurredAt, context, settings);
        if (corrected is not null)
            found.Add(EdgeAnomalyTypes.ClockSkew);
        if (context.ReceivedAt - (corrected ?? report.OccurredAt) > settings.StaleEventAge)
            found.Add(EdgeAnomalyTypes.StaleEvent);

        if (report.Decision == ValidationDecision.Accepted && report.WroteCard && !context.CardKnown)
            found.Add(EdgeAnomalyTypes.UnknownCardAccepted);
        if (report.Markers.HasFlag(OfflinePassageMarkers.ListsStale))
            found.Add(EdgeAnomalyTypes.ListsStale);
        if (context.PreviousTerminalSequence is { } previous && report.Sequence > previous + 1)
            found.Add(EdgeAnomalyTypes.TerminalSequenceGap);
        if (report.Markers.HasFlag(OfflinePassageMarkers.ZoneDefaulted))
            found.Add(EdgeAnomalyTypes.ZoneDefaulted);
        if (report.Markers.HasFlag(OfflinePassageMarkers.FareNotFound))
            found.Add(EdgeAnomalyTypes.FareNotFound);

        return new EdgeInspection([.. EdgeAnomalyTypes.All.Where(found.Contains)], corrected);
    }

    // Tolérance dépassée : décalage déclaré par la borne (corrigé de ce décalage), ou passage daté dans
    // le futur de la réception (ramené à l'heure de réception). Une heure corrigée n'est jamais dans le futur.
    private static DateTimeOffset? CorrectClock(DateTimeOffset occurredAt, EdgeInspectionContext context, EdgeSyncSettings settings)
    {
        DateTimeOffset? corrected = null;
        if (context.ClockOffsetMs is { } offsetMs && Math.Abs((double)offsetMs) > settings.ClockSkewTolerance.TotalMilliseconds)
            corrected = occurredAt - TimeSpan.FromMilliseconds(offsetMs);
        else if (occurredAt - context.ReceivedAt > settings.ClockSkewTolerance)
            corrected = context.ReceivedAt;
        return corrected > context.ReceivedAt ? context.ReceivedAt : corrected;
    }

    private static bool IsConsistent(EdgePassageReport report) => report.Kind switch
    {
        // Un passage accepté écrit toujours la carte ; un refus sans action ne l'écrit jamais.
        EdgeEventKind.Validation => report.Decision == ValidationDecision.Accepted
            ? report.Status == EdgeEventStatus.Confirmed
            : report.Status == EdgeEventStatus.Final && report.AppliedActionNumbers.Count == 0,
        // Refus avec actions écrites sur la carte (correction 1 du propriétaire, cas K12).
        EdgeEventKind.ActionApplied => report.Status == EdgeEventStatus.Confirmed
            && report.Decision == ValidationDecision.Rejected && report.AppliedActionNumbers.Count > 0,
        // La décision reste celle que la borne voulait appliquer ; la carte n'a pas changé.
        EdgeEventKind.CardWriteAborted => report.Status == EdgeEventStatus.Aborted,
        _ => false,
    };

    private static bool HasValidProof(EdgePassageReport report)
    {
        if (!report.WroteCard)
            return report.Proof is null;
        return report.Proof is { TransactionCounter: >= 1, TransactionMac: { Length: 16 } mac }
            && mac.All(Uri.IsHexDigit)
            && report.WalletBeforeMillimes is not null
            && report.WalletAfterMillimes is not null
            && report.AppliedActionNumber is not null;
    }

    private static bool IsCode(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= JanusSchemaLimits.EdgeCodeMaxLength;

    private static bool IsOptionalCode(string? value) => value is null || IsCode(value);
}

/// <summary>
/// Empreinte de la décision de la borne, à côté de <see cref="ValidationPayloadFingerprint"/> (qui ne
/// couvre que l'identité du passage). Un même eventId remonté avec une décision différente est un conflit.
/// ATTENTION : le format est contractuel et figé par test ; le modifier ferait passer pour des conflits
/// les rejeux d'événements déjà enregistrés.
/// </summary>
public static class EdgeDecisionFingerprint
{
    /// <summary>Calcule l'empreinte hexadécimale (majuscules, 64 caractères).</summary>
    public static string Compute(EdgePassageReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var canonical = JsonSerializer.Serialize(new
        {
            v = 1,
            kind = EdgeContractCodes.Format(report.Kind),
            status = EdgeContractCodes.Format(report.Status),
            sequence = report.Sequence,
            decision = EdgeContractCodes.Format(report.Decision),
            reason = report.Reason,
            usage = EdgeContractCodes.Format(report.Usage),
            contractIndex = report.ContractIndex,
            fareMillimes = report.FareMillimes,
            fareGridVersion = report.FareGridVersion,
            debitMillimes = report.DebitMillimes,
            cardCounterRead = report.CardCounterRead,
            lastKnownCardCounter = report.LastKnownCardCounter,
            walletBeforeMillimes = report.WalletBeforeMillimes,
            walletAfterMillimes = report.WalletAfterMillimes,
            appliedActionNumbers = report.AppliedActionNumbers,
            appliedActionNumber = report.AppliedActionNumber,
            markers = EdgeContractCodes.Format(report.Markers),
            listVersion = report.ListVersion,
            lineId = report.LineId,
            zoneId = report.ZoneId,
            zoneSource = EdgeContractCodes.Format(report.ZoneSource),
            cardTransactionCounter = report.Proof?.TransactionCounter,
            cardTransactionMac = report.Proof?.TransactionMac.ToUpperInvariant(),
            keyVersion = report.Proof?.KeyVersion,
            abortReason = report.AbortReason,
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
