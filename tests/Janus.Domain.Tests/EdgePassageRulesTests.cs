using Janus.Domain.EdgeSync;
using Janus.Domain.Offline;
using Janus.Domain.Validations;

namespace Janus.Domain.Tests;

/// <summary>Lot 6A.1 : forme, contrôle a posteriori et empreinte de décision d'un passage remonté (ADR-009 §4.1 et §5).</summary>
public class EdgePassageRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid EventId = Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301");

    private static EdgePassageReport Accepted() => new()
    {
        EventId = EventId,
        CardUid = "04A1B2C3D4E5F6",
        OccurredAt = T0,
        Sequence = 12,
        Kind = EdgeEventKind.Validation,
        Status = EdgeEventStatus.Confirmed,
        Decision = ValidationDecision.Accepted,
        Reason = OfflineValidationReasons.WalletDebited,
        Usage = PassageUsage.Wallet,
        FareMillimes = 1500,
        FareGridVersion = "G1",
        DebitMillimes = 1500,
        CardCounterRead = 4,
        LastKnownCardCounter = 3,
        WalletBeforeMillimes = 10_000,
        WalletAfterMillimes = 8_500,
        AppliedActionNumber = 0,
        ListVersion = 7,
        LineId = "L1",
        ZoneId = "Z1",
        ZoneSource = ZoneSource.Gps,
        Proof = new EdgeCardProof(5, "0123456789ABCDEF", 1),
    };

    private static EdgePassageReport RefusedWithoutWrite() => Accepted() with
    {
        Status = EdgeEventStatus.Final,
        Decision = ValidationDecision.Rejected,
        Reason = OfflineValidationReasons.InsufficientFunds,
        Usage = PassageUsage.None,
        DebitMillimes = 0,
        WalletAfterMillimes = 10_000,
        Proof = null,
    };

    private static EdgePassageReport RefusedWithAction() => Accepted() with
    {
        Kind = EdgeEventKind.ActionApplied,
        Decision = ValidationDecision.Rejected,
        Reason = OfflineValidationReasons.InsufficientFunds,
        Usage = PassageUsage.None,
        DebitMillimes = 0,
        WalletAfterMillimes = 11_000,
        AppliedActionNumbers = [3],
        AppliedActionNumber = 3,
    };

    private static EdgeInspectionContext Context(
        EdgeMacStatus mac = EdgeMacStatus.Valid, bool cardKnown = true, long? previousSequence = 11,
        DateTimeOffset? receivedAt = null, long? clockOffsetMs = null) =>
        new(receivedAt ?? T0.AddMinutes(5), clockOffsetMs, mac, cardKnown, previousSequence);

    private static IReadOnlyList<string> Anomalies(EdgePassageReport report, EdgeInspectionContext context) =>
        EdgePassageRules.Inspect(report, context, EdgeSyncSettings.Default).Anomalies;

    // --- Forme ---

    [Fact]
    public void Validate_AcceptsTheThreeShapesAnEdgeJournalProduces()
    {
        Assert.Null(EdgePassageRules.Validate(Accepted()));
        Assert.Null(EdgePassageRules.Validate(RefusedWithoutWrite()));
        Assert.Null(EdgePassageRules.Validate(RefusedWithAction()));
        Assert.Null(EdgePassageRules.Validate(Accepted() with
        {
            Kind = EdgeEventKind.CardWriteAborted,
            Status = EdgeEventStatus.Aborted,
            Proof = null,
            AbortReason = "CARD_WRITE_ABORTED",
        }));
    }

    public static TheoryData<string, string> Malformed => new()
    {
        { "empty event id", EdgeInvalidReasons.EventId },
        { "uid not hex", EdgeInvalidReasons.CardUid },
        { "uid too short", EdgeInvalidReasons.CardUid },
        { "uid odd length", EdgeInvalidReasons.CardUid },
        { "sequence zero", EdgeInvalidReasons.Sequence },
        { "empty reason", EdgeInvalidReasons.Text },
        { "line too long", EdgeInvalidReasons.Text },
        { "negative debit", EdgeInvalidReasons.Number },
        { "negative wallet", EdgeInvalidReasons.Number },
        { "action number zero", EdgeInvalidReasons.Number },
        { "accepted without write", EdgeInvalidReasons.Inconsistent },
        { "refusal with write", EdgeInvalidReasons.Inconsistent },
        { "refusal listing actions", EdgeInvalidReasons.Inconsistent },
        { "action applied without action", EdgeInvalidReasons.Inconsistent },
        { "action applied and accepted", EdgeInvalidReasons.Inconsistent },
        { "aborted kind confirmed", EdgeInvalidReasons.Inconsistent },
        { "write without proof", EdgeInvalidReasons.Proof },
        { "write without wallet after", EdgeInvalidReasons.Proof },
        { "proof counter zero", EdgeInvalidReasons.Proof },
        { "mac not hex", EdgeInvalidReasons.Proof },
        { "mac too short", EdgeInvalidReasons.Proof },
        { "proof without write", EdgeInvalidReasons.Proof },
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Validate_NamesTheFirstProblem(string variant, string expected)
    {
        var report = variant switch
        {
            "empty event id" => Accepted() with { EventId = Guid.Empty },
            "uid not hex" => Accepted() with { CardUid = "04A1B2C3D4E5GG" },
            "uid too short" => Accepted() with { CardUid = "04A1B2" },
            "uid odd length" => Accepted() with { CardUid = "04A1B2C3D" },
            "sequence zero" => Accepted() with { Sequence = 0 },
            "empty reason" => Accepted() with { Reason = " " },
            "line too long" => Accepted() with { LineId = new string('L', 81) },
            "negative debit" => Accepted() with { DebitMillimes = -1 },
            "negative wallet" => Accepted() with { WalletBeforeMillimes = -1 },
            "action number zero" => RefusedWithAction() with { AppliedActionNumbers = [0] },
            "accepted without write" => Accepted() with { Status = EdgeEventStatus.Final, Proof = null },
            "refusal with write" => RefusedWithoutWrite() with { Status = EdgeEventStatus.Confirmed },
            "refusal listing actions" => RefusedWithoutWrite() with { AppliedActionNumbers = [3] },
            "action applied without action" => RefusedWithAction() with { AppliedActionNumbers = [] },
            "action applied and accepted" => RefusedWithAction() with { Decision = ValidationDecision.Accepted },
            "aborted kind confirmed" => Accepted() with { Kind = EdgeEventKind.CardWriteAborted },
            "write without proof" => Accepted() with { Proof = null },
            "write without wallet after" => Accepted() with { WalletAfterMillimes = null },
            "proof counter zero" => Accepted() with { Proof = new EdgeCardProof(0, "0123456789ABCDEF", 1) },
            "mac not hex" => Accepted() with { Proof = new EdgeCardProof(5, "0123456789ABCDEZ", 1) },
            "mac too short" => Accepted() with { Proof = new EdgeCardProof(5, "0123456789ABCDE", 1) },
            "proof without write" => RefusedWithoutWrite() with { Proof = new EdgeCardProof(5, "0123456789ABCDEF", 1) },
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };

        Assert.Equal(expected, EdgePassageRules.Validate(report));
    }

    [Theory]
    [InlineData("04A1B2C3", true)]
    [InlineData("04A1B2C3D4E5F60708A9", true)]
    [InlineData("04A1B2C3D4E5F60708A9BB", false)]
    [InlineData("04a1b2c3", true)]
    [InlineData(null, false)]
    public void SealableUid_IsHexOfFourToTenBytes(string? uid, bool expected) =>
        Assert.Equal(expected, EdgePassageRules.IsSealableCardUid(uid));

    // --- Contrôle a posteriori ---

    [Fact]
    public void Inspect_ACleanPassageHasNoAnomaly()
    {
        var inspection = EdgePassageRules.Inspect(Accepted(), Context(), EdgeSyncSettings.Default);

        Assert.Empty(inspection.Anomalies);
        Assert.Null(inspection.CorrectedOccurredAt);
    }

    [Fact]
    public void Inspect_InvalidMac_IsFlagged() =>
        Assert.Equal([EdgeAnomalyTypes.CardMacInvalid], Anomalies(Accepted(), Context(mac: EdgeMacStatus.Invalid)));

    [Fact]
    public void Inspect_MarkersBecomeAnomalies_InTheFrozenOrder()
    {
        var report = RefusedWithoutWrite() with
        {
            Markers = OfflinePassageMarkers.FareNotFound | OfflinePassageMarkers.ZoneDefaulted
                | OfflinePassageMarkers.ListsStale | OfflinePassageMarkers.CounterRewind | OfflinePassageMarkers.ActionDeferredByCap,
        };

        Assert.Equal(
            [EdgeAnomalyTypes.CardCounterRewind, EdgeAnomalyTypes.ListsStale, EdgeAnomalyTypes.ZoneDefaulted, EdgeAnomalyTypes.FareNotFound],
            Anomalies(report, Context(mac: EdgeMacStatus.Absent)));
    }

    [Fact]
    public void Inspect_UnknownCard_IsFlaggedOnlyForAnAcceptedWrite()
    {
        Assert.Equal([EdgeAnomalyTypes.UnknownCardAccepted], Anomalies(Accepted(), Context(cardKnown: false)));
        Assert.Empty(Anomalies(RefusedWithoutWrite(), Context(mac: EdgeMacStatus.Absent, cardKnown: false)));
        Assert.Empty(Anomalies(RefusedWithAction(), Context(cardKnown: false)));
        Assert.Empty(Anomalies(Accepted() with { Kind = EdgeEventKind.CardWriteAborted, Status = EdgeEventStatus.Aborted, Proof = null },
            Context(mac: EdgeMacStatus.Absent, cardKnown: false)));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(11L, false)]
    [InlineData(10L, true)]
    [InlineData(12L, false)]
    [InlineData(20L, false)]
    public void Inspect_TerminalSequenceGap_OnlyWhenTheSequenceJumpsAhead(long? previous, bool expected) =>
        Assert.Equal(expected, Anomalies(Accepted(), Context(previousSequence: previous)).Contains(EdgeAnomalyTypes.TerminalSequenceGap));

    [Fact]
    public void Inspect_PassageDatedInTheFuture_IsSkewedAndBroughtBackToReception()
    {
        var received = T0.AddMinutes(-3);

        var inspection = EdgePassageRules.Inspect(Accepted(), Context(receivedAt: received), EdgeSyncSettings.Default);

        Assert.Equal([EdgeAnomalyTypes.ClockSkew], inspection.Anomalies);
        Assert.Equal(received, inspection.CorrectedOccurredAt);
    }

    [Fact]
    public void Inspect_FutureWithinTolerance_IsNotSkewed() =>
        Assert.Empty(Anomalies(Accepted(), Context(receivedAt: T0.AddSeconds(-119))));

    [Fact]
    public void Inspect_DeclaredOffsetBeyondTolerance_CorrectsTheTime()
    {
        // Véhicule en retard de 10 min : son passage de 8 h 00 a eu lieu à 8 h 10, heure plateforme.
        var inspection = EdgePassageRules.Inspect(Accepted(), Context(receivedAt: T0.AddHours(1), clockOffsetMs: -600_000), EdgeSyncSettings.Default);

        Assert.Equal([EdgeAnomalyTypes.ClockSkew], inspection.Anomalies);
        Assert.Equal(T0.AddMinutes(10), inspection.CorrectedOccurredAt);
    }

    [Fact]
    public void Inspect_CorrectedTime_IsNeverAfterReception()
    {
        var received = T0.AddMinutes(5);

        var inspection = EdgePassageRules.Inspect(Accepted(), Context(receivedAt: received, clockOffsetMs: -3_600_000), EdgeSyncSettings.Default);

        Assert.Equal(received, inspection.CorrectedOccurredAt);
    }

    [Fact]
    public void Inspect_DeclaredOffsetWithinTolerance_IsIgnored() =>
        Assert.Empty(Anomalies(Accepted(), Context(clockOffsetMs: 120_000)));

    [Fact]
    public void Inspect_PassageOlderThanSevenDays_IsStale()
    {
        Assert.Equal([EdgeAnomalyTypes.StaleEvent], Anomalies(Accepted(), Context(receivedAt: T0.AddDays(7).AddSeconds(1))));
        Assert.Empty(Anomalies(Accepted(), Context(receivedAt: T0.AddDays(7))));
    }

    [Fact]
    public void Settings_DefaultsMatchAnnexB_AndRejectNonPositiveValues()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), EdgeSyncSettings.Default.ClockSkewTolerance);
        Assert.Equal(TimeSpan.FromDays(7), EdgeSyncSettings.Default.StaleEventAge);
        Assert.Equal(TimeSpan.FromDays(7), EdgeSyncSettings.Default.CounterGapDeadline);
        var one = TimeSpan.FromSeconds(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => new EdgeSyncSettings(TimeSpan.Zero, one, one));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EdgeSyncSettings(one, TimeSpan.Zero, one));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EdgeSyncSettings(one, one, TimeSpan.Zero));
    }

    // --- Empreinte de décision ---

    [Fact]
    public void DecisionFingerprint_IsStableAcrossReleases_GoldenValue()
    {
        // Valeur de référence figée : si ce test échoue, l'empreinte a changé et les rejeux deviendraient des conflits.
        // SHA-256 de {"v":1,"kind":"VALIDATION","status":"CONFIRMED","sequence":12,"decision":"ACCEPTED","reason":"WALLET_DEBITED",
        // "usage":"WALLET","contractIndex":null,"fareMillimes":1500,"fareGridVersion":"G1","debitMillimes":1500,"cardCounterRead":4,
        // "lastKnownCardCounter":3,"walletBeforeMillimes":10000,"walletAfterMillimes":8500,"appliedActionNumbers":[],"appliedActionNumber":0,
        // "markers":[],"listVersion":7,"lineId":"L1","zoneId":"Z1","zoneSource":"GPS","cardTransactionCounter":5,
        // "cardTransactionMac":"0123456789ABCDEF","keyVersion":1,"abortReason":null}
        Assert.Equal(GoldenDecisionHash, EdgeDecisionFingerprint.Compute(Accepted()));
    }

    private const string GoldenDecisionHash = "85B5DC3048395088A20954C8C44130621F615322EAA06C0E9F102332E8E5AF10";

    [Fact]
    public void DecisionFingerprint_ChangesWithAnyDecisionField_ButNotWithTheMacCase()
    {
        var reference = EdgeDecisionFingerprint.Compute(Accepted());

        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { DebitMillimes = 1400 }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { WalletAfterMillimes = 8_400 }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { Proof = new EdgeCardProof(6, "0123456789ABCDEF", 1) }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { Markers = OfflinePassageMarkers.ZoneDefaulted }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { Sequence = 13 }));
        Assert.Equal(reference, EdgeDecisionFingerprint.Compute(Accepted() with { Proof = new EdgeCardProof(5, "0123456789abcdef", 1) }));
        // L'identité du passage relève de ValidationPayloadFingerprint, pas de l'empreinte de décision.
        Assert.Equal(reference, EdgeDecisionFingerprint.Compute(Accepted() with { OccurredAt = T0.AddSeconds(1) }));
    }

    // --- Codes contractuels ---

    [Fact]
    public void ContractCodes_AreFrozen()
    {
        Assert.Equal(
            ["CARD_COUNTER_GAP", "CARD_COUNTER_REWIND", "CARD_MAC_INVALID", "MIRROR_MISMATCH", "CLOCK_SKEW", "STALE_EVENT",
             "OPPOSED_AT_EVENT_TIME", "UNKNOWN_CARD_ACCEPTED", "LISTS_STALE", "TERMINAL_SEQUENCE_GAP", "ZONE_DEFAULTED", "FARE_NOT_FOUND"],
            EdgeAnomalyTypes.All);
        Assert.Equal(["RECORDED", "DUPLICATE", "CONFLICT", "ANOMALY", "INVALID"],
            [EdgeEventResults.Recorded, EdgeEventResults.Duplicate, EdgeEventResults.Conflict, EdgeEventResults.Anomaly, EdgeEventResults.Invalid]);
        Assert.Equal("TRANSPORT_VALIDATION", EdgeContractCodes.EventType);
        Assert.Equal("CARD", EdgeContractCodes.DecisionSourceCard);
        Assert.Equal("IN_PROGRESS", EdgeContractCodes.StatusInProgress);
        Assert.All(EdgeAnomalyTypes.All, t => Assert.True(t.Length <= JanusSchemaLimits.EdgeCodeMaxLength));
    }

    [Theory]
    [InlineData("VALIDATION", EdgeEventKind.Validation)]
    [InlineData("ACTION_APPLIED", EdgeEventKind.ActionApplied)]
    [InlineData("CARD_WRITE_ABORTED", EdgeEventKind.CardWriteAborted)]
    public void ContractCodes_KindsRoundTrip(string code, EdgeEventKind kind)
    {
        Assert.True(EdgeContractCodes.TryParseKind(code, out var parsed));
        Assert.Equal(kind, parsed);
        Assert.Equal(code, EdgeContractCodes.Format(kind));
    }

    [Fact]
    public void ContractCodes_OtherEnumsRoundTrip_AndRejectUnknownOrMiscasedCodes()
    {
        foreach (var (code, status) in new[] { ("FINAL", EdgeEventStatus.Final), ("CONFIRMED", EdgeEventStatus.Confirmed), ("ABORTED", EdgeEventStatus.Aborted) })
        {
            Assert.True(EdgeContractCodes.TryParseStatus(code, out var parsed));
            Assert.Equal(status, parsed);
            Assert.Equal(code, EdgeContractCodes.Format(status));
        }
        foreach (var usage in Enum.GetValues<PassageUsage>())
            Assert.True(EdgeContractCodes.TryParseUsage(EdgeContractCodes.Format(usage), out var parsed) && parsed == usage);
        foreach (var source in Enum.GetValues<ZoneSource>())
            Assert.True(EdgeContractCodes.TryParseZoneSource(EdgeContractCodes.Format(source), out var parsed) && parsed == source);
        foreach (var decision in Enum.GetValues<ValidationDecision>())
            Assert.True(EdgeContractCodes.TryParseDecision(EdgeContractCodes.Format(decision), out var parsed) && parsed == decision);

        Assert.Equal(["NONE", "CONTRACT", "TRANSFER", "WALLET"], Enum.GetValues<PassageUsage>().Select(EdgeContractCodes.Format));
        Assert.Equal(["GPS", "DRIVER", "LINE_DEFAULT"], Enum.GetValues<ZoneSource>().Select(EdgeContractCodes.Format));
        Assert.False(EdgeContractCodes.TryParseStatus(EdgeContractCodes.StatusInProgress, out _));
        Assert.False(EdgeContractCodes.TryParseStatus("confirmed", out _));
        Assert.False(EdgeContractCodes.TryParseKind(null, out _));
        Assert.False(EdgeContractCodes.TryParseDecision("MAYBE", out _));
    }

    [Fact]
    public void ContractCodes_MarkersCombine_AndRejectAnUnknownMarker()
    {
        Assert.True(EdgeContractCodes.TryParseMarkers(["ZONE_DEFAULTED", "LISTS_STALE", "COUNTER_REWIND"], out var markers));
        Assert.Equal(OfflinePassageMarkers.ZoneDefaulted | OfflinePassageMarkers.ListsStale | OfflinePassageMarkers.CounterRewind, markers);
        Assert.Equal(["LISTS_STALE", "ZONE_DEFAULTED", "COUNTER_REWIND"], EdgeContractCodes.Format(markers));
        Assert.Equal(["LISTS_STALE", "ZONE_DEFAULTED", "ACTION_DEFERRED_BY_CAP", "FARE_NOT_FOUND", "COUNTER_REWIND"],
            EdgeContractCodes.Format((OfflinePassageMarkers)31));
        Assert.True(EdgeContractCodes.TryParseMarkers(null, out var none) && none == OfflinePassageMarkers.None);
        Assert.False(EdgeContractCodes.TryParseMarkers(["ZONE_DEFAULTED", "SOMETHING_ELSE"], out _));
    }
}
