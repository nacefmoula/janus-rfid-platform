using Janus.Domain.EdgeSync;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;

namespace Janus.Domain.Tests;

/// <summary>
/// Lots 6A.1 et 7.0b : forme, contrôle a posteriori et empreinte de décision d'un passage remonté, contrat v2
/// (ADR-009 §4.1 et §5, ADR-010 §7.1).
/// </summary>
public class EdgePassageRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid EventId = Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301");

    /// <summary>Mardi 8 décembre 2026, 9 h à Tunis : journée de service du 8.</summary>
    private static readonly DateOnly ServiceDay = new(2026, 12, 8);

    private static EdgePassageReport Accepted() => new()
    {
        EventId = EventId,
        CardUid = "04A1B2C3D4E5F6",
        OccurredAt = T0,
        Sequence = 12,
        Kind = EdgeEventKind.Validation,
        Status = EdgeEventStatus.Confirmed,
        Decision = ValidationDecision.Accepted,
        Reason = SubscriptionValidationReasons.SubscriptionValid,
        Usage = PassageUsage.Contract,
        ContractIndex = 0,
        ContractSaleEquipmentId = "GUICHET-01",
        ContractSaleNumber = 41,
        ServiceDay = ServiceDay,
        CardCounterRead = 4,
        LastKnownCardCounter = 3,
        ListVersion = 7,
        LineId = "L1",
        SectionId = "S1",
        SectionSource = SectionSource.Gps,
        Proof = new EdgeCardProof(5, "0123456789ABCDEF", 1),
    };

    private static EdgePassageReport Refused() => Accepted() with
    {
        Status = EdgeEventStatus.Final,
        Decision = ValidationDecision.Rejected,
        Reason = SubscriptionValidationReasons.NoSubscription,
        Usage = PassageUsage.None,
        ContractIndex = null,
        ContractSaleEquipmentId = null,
        ContractSaleNumber = null,
        Proof = null,
    };

    private static EdgeInspectionContext Context(
        EdgeMacStatus mac = EdgeMacStatus.Valid, bool cardKnown = true, long? previousSequence = 11,
        DateTimeOffset? receivedAt = null, long? clockOffsetMs = null, DateTimeOffset? declaredAt = null) =>
        new(receivedAt ?? T0.AddMinutes(5), clockOffsetMs, mac, cardKnown, previousSequence, declaredAt);

    private static IReadOnlyList<string> Anomalies(EdgePassageReport report, EdgeInspectionContext context) =>
        EdgePassageRules.Inspect(report, context, EdgeSyncSettings.Default).Anomalies;

    // --- Opposition à l'heure du passage (lot 7.2b-2, H13) ---

    [Fact]
    public void OpposedAtEventTime_IsRaised_ForAnAcceptedPassage_AtOrAfterTheDeclaration_ComparedWithThePassageTime()
    {
        Assert.Contains(EdgeAnomalyTypes.OpposedAtEventTime, Anomalies(Accepted(), Context(declaredAt: T0)));            // égalité comprise
        Assert.Contains(EdgeAnomalyTypes.OpposedAtEventTime, Anomalies(Accepted(), Context(declaredAt: T0.AddSeconds(-1))));
        // Déclarée après le passage mais avant la réception : le passage était légitime.
        Assert.DoesNotContain(EdgeAnomalyTypes.OpposedAtEventTime, Anomalies(Accepted(), Context(declaredAt: T0.AddSeconds(1))));
        Assert.DoesNotContain(EdgeAnomalyTypes.OpposedAtEventTime, Anomalies(Accepted(), Context()));
        // Un refus ne fait courir aucun risque.
        Assert.DoesNotContain(EdgeAnomalyTypes.OpposedAtEventTime, Anomalies(Refused(), Context(declaredAt: T0.AddHours(-1))));
    }

    [Fact]
    public void OpposedAtEventTime_UsesTheCorrectedPassageTime_WhenTheVehicleClockIsSkewed()
    {
        // Horloge du véhicule en avance de 10 min : le passage a eu lieu à T0 − 10 min, avant la déclaration à T0 − 5 min.
        var skewed = Context(declaredAt: T0.AddMinutes(-5), clockOffsetMs: 600_000);
        Assert.DoesNotContain(EdgeAnomalyTypes.OpposedAtEventTime, Anomalies(Accepted(), skewed));
        Assert.Contains(EdgeAnomalyTypes.OpposedAtEventTime, Anomalies(Accepted(), Context(declaredAt: T0.AddMinutes(-15), clockOffsetMs: 600_000)));
    }

    // --- Forme ---

    [Fact]
    public void Validate_AcceptsTheShapesAnEdgeJournalProduces()
    {
        Assert.Null(EdgePassageRules.Validate(Accepted()));
        Assert.Null(EdgePassageRules.Validate(Refused()));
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
        { "section too long", EdgeInvalidReasons.Text },
        { "empty section", EdgeInvalidReasons.Text },
        { "blank sale equipment", EdgeInvalidReasons.Text },
        { "negative counter read", EdgeInvalidReasons.Number },
        { "contract slot outside the card", EdgeInvalidReasons.Number },
        { "negative contract slot", EdgeInvalidReasons.Number },
        { "sale number zero", EdgeInvalidReasons.Number },
        { "accepted without write", EdgeInvalidReasons.Inconsistent },
        { "refusal with write", EdgeInvalidReasons.Inconsistent },
        { "accepted without contract", EdgeInvalidReasons.Inconsistent },
        { "accepted without sale number", EdgeInvalidReasons.Inconsistent },
        { "accepted with usage none", EdgeInvalidReasons.Inconsistent },
        { "refusal naming a contract", EdgeInvalidReasons.Inconsistent },
        { "refusal with usage contract", EdgeInvalidReasons.Inconsistent },
        { "aborted kind confirmed", EdgeInvalidReasons.Inconsistent },
        { "write without proof", EdgeInvalidReasons.Proof },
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
            "section too long" => Accepted() with { SectionId = new string('S', 81) },
            "empty section" => Accepted() with { SectionId = "" },
            "blank sale equipment" => Accepted() with { ContractSaleEquipmentId = " " },
            "negative counter read" => Accepted() with { CardCounterRead = -1 },
            "contract slot outside the card" => Accepted() with { ContractIndex = CardLayout.MaxContracts },
            "negative contract slot" => Accepted() with { ContractIndex = -1 },
            "sale number zero" => Accepted() with { ContractSaleNumber = 0 },
            "accepted without write" => Accepted() with { Status = EdgeEventStatus.Final, Proof = null },
            "refusal with write" => Refused() with { Status = EdgeEventStatus.Confirmed },
            "accepted without contract" => Accepted() with { ContractIndex = null },
            "accepted without sale number" => Accepted() with { ContractSaleNumber = null },
            "accepted with usage none" => Accepted() with { Usage = PassageUsage.None },
            "refusal naming a contract" => Refused() with { ContractIndex = 0 },
            "refusal with usage contract" => Refused() with { Usage = PassageUsage.Contract },
            "aborted kind confirmed" => Accepted() with { Kind = EdgeEventKind.CardWriteAborted },
            "write without proof" => Accepted() with { Proof = null },
            "proof counter zero" => Accepted() with { Proof = new EdgeCardProof(0, "0123456789ABCDEF", 1) },
            "mac not hex" => Accepted() with { Proof = new EdgeCardProof(5, "0123456789ABCDEZ", 1) },
            "mac too short" => Accepted() with { Proof = new EdgeCardProof(5, "0123456789ABCDE", 1) },
            "proof without write" => Refused() with { Proof = new EdgeCardProof(5, "0123456789ABCDEF", 1) },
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
        Assert.Equal(ServiceDay, inspection.ServiceDay);
    }

    [Fact]
    public void Inspect_InvalidMac_IsFlagged() =>
        Assert.Equal([EdgeAnomalyTypes.CardMacInvalid], Anomalies(Accepted(), Context(mac: EdgeMacStatus.Invalid)));

    [Fact]
    public void Inspect_MarkersBecomeAnomalies_InTheFrozenOrder()
    {
        var report = Refused() with
        {
            Markers = SubscriptionPassageMarkers.SectionDefaulted | SubscriptionPassageMarkers.CardDataInvalid
                | SubscriptionPassageMarkers.ListsStale | SubscriptionPassageMarkers.CounterRewind,
        };

        Assert.Equal(
            [EdgeAnomalyTypes.CardCounterRewind, EdgeAnomalyTypes.ListsStale, EdgeAnomalyTypes.CardDataInvalid, EdgeAnomalyTypes.SectionDefaulted],
            Anomalies(report, Context(mac: EdgeMacStatus.Absent)));
    }

    [Theory]
    [InlineData("2026-12-08T08:00:00Z", "2026-12-08", false)]
    [InlineData("2026-12-08T08:00:00Z", "2026-12-07", true)]
    // 2 h 30 UTC = 3 h 30 à Tunis : déjà le 8 à Tunis, encore le 7 en UTC (journée calculée sans le fuseau).
    [InlineData("2026-12-08T02:30:00Z", "2026-12-08", false)]
    [InlineData("2026-12-08T02:30:00Z", "2026-12-07", true)]
    // 1 h 30 UTC = 2 h 30 à Tunis : encore la journée du 7.
    [InlineData("2026-12-08T01:30:00Z", "2026-12-07", false)]
    public void Inspect_ServiceDay_IsRecomputedInTunis_AndAMismatchKeepsThePlatformValue(string occurredAt, string reported, bool mismatch)
    {
        var at = DateTimeOffset.Parse(occurredAt, System.Globalization.CultureInfo.InvariantCulture);
        var report = Accepted() with { OccurredAt = at, ServiceDay = DateOnly.Parse(reported, System.Globalization.CultureInfo.InvariantCulture) };

        var inspection = EdgePassageRules.Inspect(report, Context(receivedAt: at.AddMinutes(5)), EdgeSyncSettings.Default);

        Assert.Equal(mismatch, inspection.Anomalies.Contains(EdgeAnomalyTypes.ServiceDayMismatch));
        Assert.Equal(EdgeSyncSettings.Default.ServiceDay.ServiceDayOf(at), inspection.ServiceDay);
        Assert.Equal(at >= new DateTimeOffset(2026, 12, 8, 2, 0, 0, TimeSpan.Zero) ? ServiceDay : ServiceDay.AddDays(-1), inspection.ServiceDay);
    }

    [Fact]
    public void Inspect_UnknownCard_IsFlaggedOnlyForAnAcceptedWrite()
    {
        Assert.Equal([EdgeAnomalyTypes.UnknownCardAccepted], Anomalies(Accepted(), Context(cardKnown: false)));
        Assert.Empty(Anomalies(Refused(), Context(mac: EdgeMacStatus.Absent, cardKnown: false)));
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
        Assert.Equal("Africa/Tunis", EdgeSyncSettings.Default.ServiceDay.TimeZone.Id);
        Assert.Equal(TimeSpan.FromHours(3), EdgeSyncSettings.Default.ServiceDay.EndTime);
        var one = TimeSpan.FromSeconds(1);
        var clock = ServiceDayClock.Default();
        Assert.Throws<ArgumentOutOfRangeException>(() => new EdgeSyncSettings(TimeSpan.Zero, one, one, clock));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EdgeSyncSettings(one, TimeSpan.Zero, one, clock));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EdgeSyncSettings(one, one, TimeSpan.Zero, clock));
        Assert.Throws<ArgumentNullException>(() => new EdgeSyncSettings(one, one, one, null!));
    }

    // --- Empreinte de décision ---

    [Fact]
    public void DecisionFingerprint_IsStableAcrossReleases_GoldenValue()
    {
        // Valeur de référence figée (contrat v2) : si ce test échoue, l'empreinte a changé et les rejeux deviendraient des conflits.
        // SHA-256 de {"v":2,"kind":"VALIDATION","status":"CONFIRMED","sequence":12,"decision":"ACCEPTED","reason":"SUBSCRIPTION_VALID",
        // "usage":"CONTRACT","contractIndex":0,"contractSaleEquipmentId":"GUICHET-01","contractSaleNumber":41,"serviceDay":"2026-12-08",
        // "cardCounterRead":4,"lastKnownCardCounter":3,"markers":[],"listVersion":7,"lineId":"L1","sectionId":"S1","sectionSource":"GPS",
        // "cardTransactionCounter":5,"cardTransactionMac":"0123456789ABCDEF","keyVersion":1,"abortReason":null}
        Assert.Equal(GoldenDecisionHash, EdgeDecisionFingerprint.Compute(Accepted()));
    }

    private const string GoldenDecisionHash = "BDE73D48C4F1212A0F75631F8C5EB569D65D987FAE52EC047EED0F84A649B6D7";

    [Fact]
    public void DecisionFingerprint_ChangesWithAnyDecisionField_ButNotWithTheMacCase()
    {
        var reference = EdgeDecisionFingerprint.Compute(Accepted());

        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { ContractIndex = 1 }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { ContractSaleNumber = 42 }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { ServiceDay = ServiceDay.AddDays(-1) }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { SectionId = "S2" }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { SectionSource = SectionSource.Driver }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { Proof = new EdgeCardProof(6, "0123456789ABCDEF", 1) }));
        Assert.NotEqual(reference, EdgeDecisionFingerprint.Compute(Accepted() with { Markers = SubscriptionPassageMarkers.SectionDefaulted }));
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
             "OPPOSED_AT_EVENT_TIME", "UNKNOWN_CARD_ACCEPTED", "LISTS_STALE", "TERMINAL_SEQUENCE_GAP", "ZONE_DEFAULTED", "FARE_NOT_FOUND",
             "CARD_DATA_INVALID", "SERVICE_DAY_MISMATCH", "SECTION_DEFAULTED", "CONTRACT_WITHOUT_SALE"],
            EdgeAnomalyTypes.All);
        Assert.Equal(["RECORDED", "DUPLICATE", "CONFLICT", "ANOMALY", "INVALID"],
            [EdgeEventResults.Recorded, EdgeEventResults.Duplicate, EdgeEventResults.Conflict, EdgeEventResults.Anomaly, EdgeEventResults.Invalid]);
        Assert.Equal(["legacy_format", "invalid_service_day"], [EdgeInvalidReasons.LegacyFormat, EdgeInvalidReasons.ServiceDay]);
        Assert.Equal("TRANSPORT_VALIDATION", EdgeContractCodes.EventType);
        Assert.Equal("CARD", EdgeContractCodes.DecisionSourceCard);
        Assert.Equal("IN_PROGRESS", EdgeContractCodes.StatusInProgress);
        Assert.All(EdgeAnomalyTypes.All, t => Assert.True(t.Length <= JanusSchemaLimits.EdgeCodeMaxLength));
    }

    [Theory]
    [InlineData("VALIDATION", EdgeEventKind.Validation)]
    [InlineData("CARD_WRITE_ABORTED", EdgeEventKind.CardWriteAborted)]
    public void ContractCodes_KindsRoundTrip(string code, EdgeEventKind kind)
    {
        Assert.True(EdgeContractCodes.TryParseKind(code, out var parsed));
        Assert.Equal(kind, parsed);
        Assert.Equal(code, EdgeContractCodes.Format(kind));
    }

    [Theory]
    [InlineData("ACTION_APPLIED")]
    [InlineData("TRANSFER")]
    [InlineData("WALLET")]
    public void ContractCodes_V1WalletCodes_AreNoLongerAccepted(string code)
    {
        Assert.False(EdgeContractCodes.TryParseKind(code, out _));
        Assert.False(EdgeContractCodes.TryParseUsage(code, out _));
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
        foreach (var source in Enum.GetValues<SectionSource>())
            Assert.True(EdgeContractCodes.TryParseSectionSource(EdgeContractCodes.Format(source), out var parsed) && parsed == source);
        foreach (var decision in Enum.GetValues<ValidationDecision>())
            Assert.True(EdgeContractCodes.TryParseDecision(EdgeContractCodes.Format(decision), out var parsed) && parsed == decision);

        Assert.Equal(["NONE", "CONTRACT"], Enum.GetValues<PassageUsage>().Select(EdgeContractCodes.Format));
        Assert.Equal(["GPS", "DRIVER", "LINE_DEFAULT"], Enum.GetValues<SectionSource>().Select(EdgeContractCodes.Format));
        Assert.False(EdgeContractCodes.TryParseStatus(EdgeContractCodes.StatusInProgress, out _));
        Assert.False(EdgeContractCodes.TryParseStatus("confirmed", out _));
        Assert.False(EdgeContractCodes.TryParseKind(null, out _));
        Assert.False(EdgeContractCodes.TryParseDecision("MAYBE", out _));
    }

    [Fact]
    public void ContractCodes_MarkersCombine_AndRejectAnUnknownOrV1Marker()
    {
        Assert.True(EdgeContractCodes.TryParseMarkers(["SECTION_DEFAULTED", "LISTS_STALE", "COUNTER_REWIND"], out var markers));
        Assert.Equal(SubscriptionPassageMarkers.SectionDefaulted | SubscriptionPassageMarkers.ListsStale | SubscriptionPassageMarkers.CounterRewind, markers);
        Assert.Equal(["LISTS_STALE", "SECTION_DEFAULTED", "COUNTER_REWIND"], EdgeContractCodes.Format(markers));
        Assert.Equal(["LISTS_STALE", "SECTION_DEFAULTED", "COUNTER_REWIND", "CARD_DATA_INVALID"],
            EdgeContractCodes.Format((SubscriptionPassageMarkers)15));
        Assert.True(EdgeContractCodes.TryParseMarkers(null, out var none) && none == SubscriptionPassageMarkers.None);
        Assert.False(EdgeContractCodes.TryParseMarkers(["SECTION_DEFAULTED", "SOMETHING_ELSE"], out _));
        Assert.False(EdgeContractCodes.TryParseMarkers(["ZONE_DEFAULTED"], out _));
        Assert.False(EdgeContractCodes.TryParseMarkers(["FARE_NOT_FOUND"], out _));
    }

    [Theory]
    [InlineData("2026-12-08", true)]
    [InlineData("2026-12-8", false)]
    [InlineData("08/12/2026", false)]
    [InlineData("2026-12-08T00:00:00", false)]
    [InlineData(" 2026-12-08", false)]
    [InlineData(null, false)]
    public void ContractCodes_ServiceDay_IsAStrictIsoDate(string? text, bool valid)
    {
        Assert.Equal(valid, EdgeContractCodes.TryParseServiceDay(text, out var day));
        if (valid)
            Assert.Equal(text, EdgeContractCodes.Format(day));
    }
}
