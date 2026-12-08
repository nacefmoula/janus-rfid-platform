using Janus.Domain.Offline;
using Janus.Domain.Validations;

namespace Janus.Domain.Tests;

/// <summary>Règle de décision hors ligne à 9 étapes (ADR-009 §2.3).</summary>
public class OfflineValidationPolicyTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
    private const string Uid = "04A1B2C3D4E5F6";
    private const int UrbanStandardFare = 1500;
    private const int UrbanStudentFare = 700;

    private static readonly FareGrid Grid = new("2026-12-v1",
    [
        new FareGridEntry("Z1", "URBAN", "STANDARD", UrbanStandardFare),
        new FareGridEntry("Z1", "URBAN", "STUDENT", UrbanStudentFare),
        new FareGridEntry("Z1", "SUBURBAN", "STANDARD", 2500),
        new FareGridEntry("Z1", "SUBURBAN", "STUDENT", 1200),
        new FareGridEntry("Z2", "URBAN", "STANDARD", 1800),
        new FareGridEntry("Z2", "URBAN", "STUDENT", 900),
        new FareGridEntry("Z2", "SUBURBAN", "STANDARD", 3000),
        new FareGridEntry("Z2", "SUBURBAN", "STUDENT", 1500),
    ]);

    private static CardImage Card(
        int wallet = 10_000,
        IEnumerable<CardPassageRecord>? passages = null,
        IEnumerable<CardContract>? contracts = null,
        long lastAction = 0,
        string profile = "STANDARD",
        DateTimeOffset? cardExpiresAt = null,
        DateTimeOffset? profileExpiresAt = null) =>
        new(Uid, profile, cardExpiresAt ?? T0.AddYears(1), profileExpiresAt, contracts ?? [], wallet, passages ?? [], lastAction);

    private static PassageContext Passage(
        DateTimeOffset? at = null,
        string line = "L1",
        string zone = "Z1",
        string lineType = "URBAN",
        string equipment = "BUS-001",
        ZoneSource source = ZoneSource.Gps) =>
        new(at ?? T0, equipment, line, lineType, zone, source);

    private static EdgeLists Lists(
        DateTimeOffset? issuedAt = null,
        IEnumerable<string>? opposedCards = null,
        IEnumerable<string>? opposedEquipments = null,
        IEnumerable<PendingRechargeAction>? actions = null) =>
        new(42, issuedAt ?? T0.AddHours(-1), opposedCards ?? [], opposedEquipments ?? [], actions ?? []);

    private static PendingRechargeAction Action(long number, int amount) => new(Uid, number, amount);

    private static CardPassageRecord Record(DateTimeOffset at, string line, PassageUsage usage) => new(at, line, usage);

    private static OfflineValidationResult Decide(
        CardImage card,
        PassageContext? passage = null,
        EdgeLists? lists = null,
        long counter = 5,
        long? lastKnownCounter = null) =>
        OfflineValidationPolicy.Decide(CardReadResult.Authenticated(card, counter), passage ?? Passage(), lists ?? Lists(), Grid,
            OfflineRuleSettings.Default, lastKnownCounter);

    // ---- Étape 1 : authentification ----

    [Fact]
    public void Step1_AuthenticationFailed_RejectsWithoutReadingCard()
    {
        var result = OfflineValidationPolicy.Decide(CardReadResult.AuthenticationFailed(), Passage(), Lists(), Grid, OfflineRuleSettings.Default, lastKnownCardCounter: 3);

        Assert.Equal(ValidationDecision.Rejected, result.Decision);
        Assert.Equal(OfflineValidationReasons.CardNotAuthenticated, result.Reason);
        Assert.Equal(PassageUsage.None, result.Usage);
        Assert.Null(result.WalletBeforeMillimes);
        Assert.Null(result.WalletAfterMillimes);
        Assert.Null(result.AppliedActionNumber);
        Assert.False(result.RequiresCardWrite);
        Assert.Equal(OfflineEventKind.Validation, result.EventKind);
    }

    [Fact]
    public void Step1_SecureModuleUnavailable_HasItsOwnReason()
    {
        var result = OfflineValidationPolicy.Decide(CardReadResult.SecureModuleUnavailable(), Passage(), Lists(), Grid, OfflineRuleSettings.Default, lastKnownCardCounter: 3);

        Assert.Equal(OfflineValidationReasons.SamUnavailable, result.Reason);
        Assert.False(result.RequiresCardWrite);
    }

    [Fact]
    public void Step1_UnreadCard_IsNeverMarkedAsRewound()
    {
        var failed = OfflineValidationPolicy.Decide(CardReadResult.AuthenticationFailed(), Passage(), Lists(), Grid, OfflineRuleSettings.Default, lastKnownCardCounter: 3);
        var samDown = OfflineValidationPolicy.Decide(CardReadResult.SecureModuleUnavailable(), Passage(), Lists(), Grid, OfflineRuleSettings.Default, lastKnownCardCounter: 3);

        Assert.False(failed.Markers.HasFlag(OfflinePassageMarkers.CounterRewind));
        Assert.False(samDown.Markers.HasFlag(OfflinePassageMarkers.CounterRewind));
    }

    // ---- Étape 2 : opposition ----

    [Fact]
    public void Step2_OpposedCard_RejectsEvenWithValidContractAndPendingAction()
    {
        var card = Card(contracts: [new CardContract(0, T0.AddDays(-1), T0.AddDays(30), ["Z1"])]);
        var lists = Lists(opposedCards: [Uid], actions: [Action(1, 1000)]);

        var result = Decide(card, lists: lists);

        Assert.Equal(OfflineValidationReasons.CardOpposed, result.Reason);
        Assert.Empty(result.AppliedActions);
        Assert.False(result.RequiresCardWrite);
    }

    [Fact]
    public void Step2_OppositionListMatchesNormalizedUid()
    {
        var result = Decide(Card(), lists: Lists(opposedCards: ["  04a1b2c3d4e5f6 "]));

        Assert.Equal(OfflineValidationReasons.CardOpposed, result.Reason);
    }

    [Fact]
    public void Step2_OpposedEquipment_Rejects()
    {
        var result = Decide(Card(), lists: Lists(opposedEquipments: ["BUS-001"]));

        Assert.Equal(OfflineValidationReasons.EquipmentOpposed, result.Reason);
    }

    // ---- Étape 2 bis : compteur qui recule ----

    [Fact]
    public void Step2bis_CounterBelowLastKnown_RejectsWithoutWritingEvenWithFundsAndPendingAction()
    {
        var card = Card(contracts: [new CardContract(0, T0.AddDays(-1), T0.AddDays(30), ["Z1"])]);

        var result = Decide(card, lists: Lists(actions: [Action(1, 1_000)]), counter: 4, lastKnownCounter: 5);

        Assert.Equal(ValidationDecision.Rejected, result.Decision);
        Assert.Equal(OfflineValidationReasons.CardCounterRewind, result.Reason);
        Assert.Equal(OfflinePassageMarkers.CounterRewind, result.Markers);
        Assert.Empty(result.AppliedActions);
        Assert.False(result.RequiresCardWrite);
        Assert.Equal(OfflineEventKind.Validation, result.EventKind);
        Assert.Equal(10_000, result.WalletBeforeMillimes);
        Assert.Equal(10_000, result.WalletAfterMillimes);
    }

    [Theory]
    [InlineData(5L, 5L)]
    [InlineData(9L, 5L)]
    [InlineData(0L, null)]
    [InlineData(7L, null)]
    public void Step2bis_CounterEqualAboveOrUnknown_DoesNotBlock(long counter, long? lastKnown)
    {
        var result = Decide(Card(), counter: counter, lastKnownCounter: lastKnown);

        Assert.True(result.IsAccepted);
        Assert.False(result.Markers.HasFlag(OfflinePassageMarkers.CounterRewind));
    }

    [Fact]
    public void Step2bis_OppositionKeepsItsReasonButTheRewindAnomalyIsStillMarked()
    {
        var result = Decide(Card(), lists: Lists(opposedCards: [Uid]), counter: 1, lastKnownCounter: 2);

        Assert.Equal(OfflineValidationReasons.CardOpposed, result.Reason);
        Assert.True(result.Markers.HasFlag(OfflinePassageMarkers.CounterRewind));
    }

    [Fact]
    public void Step2bis_RewindComesBeforeExpiryAndAntiPassback()
    {
        var card = Card(cardExpiresAt: T0.AddDays(-1), passages: [Record(T0.AddSeconds(-10), "L1", PassageUsage.Wallet)]);

        var result = Decide(card, counter: 2, lastKnownCounter: 3);

        Assert.Equal(OfflineValidationReasons.CardCounterRewind, result.Reason);
    }

    [Fact]
    public void CardReadResult_RejectsANegativeCounter()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CardReadResult.Authenticated(Card(), -1));
        Assert.Equal(12, CardReadResult.Authenticated(Card(), 12).TransactionCounter);
        Assert.Null(CardReadResult.AuthenticationFailed().TransactionCounter);
    }

    // ---- Étape 3 : expiration ----

    [Fact]
    public void Step3_CardExpiresAtExactInstant()
    {
        Assert.Equal(OfflineValidationReasons.CardExpired, Decide(Card(cardExpiresAt: T0)).Reason);
        Assert.True(Decide(Card(cardExpiresAt: T0.AddTicks(1))).IsAccepted);
    }

    [Fact]
    public void Step3_ExpiredProfile_Rejects()
    {
        var result = Decide(Card(profile: "STUDENT", profileExpiresAt: T0.AddSeconds(-1)));

        Assert.Equal(OfflineValidationReasons.CardExpired, result.Reason);
    }

    [Fact]
    public void Step3_OppositionTakesPrecedenceOverExpiry()
    {
        var result = Decide(Card(cardExpiresAt: T0.AddDays(-1)), lists: Lists(opposedCards: [Uid]));

        Assert.Equal(OfflineValidationReasons.CardOpposed, result.Reason);
    }

    // ---- Étape 4 : anti-retour lu sur la carte ----

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    public void Step4_AntiPassbackWindowBoundary(int secondsSinceLastPassage, bool expectedAccepted)
    {
        var card = Card(passages: [Record(T0.AddSeconds(-secondsSinceLastPassage), "L1", PassageUsage.Wallet)]);

        var result = Decide(card);

        Assert.Equal(expectedAccepted, result.IsAccepted);
        if (!expectedAccepted)
            Assert.Equal(OfflineValidationReasons.AlreadyValidated, result.Reason);
    }

    [Fact]
    public void Step4_AntiPassbackAppliesAcrossLinesAndVehicles()
    {
        var card = Card(passages: [Record(T0.AddSeconds(-20), "L9", PassageUsage.Contract)]);

        var result = Decide(card, Passage(line: "L1", equipment: "BUS-777"));

        Assert.Equal(OfflineValidationReasons.AlreadyValidated, result.Reason);
    }

    [Fact]
    public void Step4_FutureMarginEqualsTheWindow_WellWithinClockTolerance()
    {
        var card = Card(passages: [Record(T0.AddSeconds(60), "L1", PassageUsage.Wallet)]);

        Assert.True(Decide(card).IsAccepted);
    }

    [Fact]
    public void Step4_PassageWrittenByAVehicleWhoseClockIsAhead_StillBlocks()
    {
        var card = Card(passages: [Record(T0.AddSeconds(30), "L2", PassageUsage.Wallet)]);

        var result = Decide(card);

        Assert.Equal(OfflineValidationReasons.AlreadyValidated, result.Reason);
    }

    [Fact]
    public void Step4_ExpiryTakesPrecedenceOverPassback()
    {
        var card = Card(cardExpiresAt: T0, passages: [Record(T0.AddSeconds(-5), "L1", PassageUsage.Wallet)]);

        Assert.Equal(OfflineValidationReasons.CardExpired, Decide(card).Reason);
    }

    [Fact]
    public void Step4_PassbackRefusalDoesNotApplyPendingActions()
    {
        var card = Card(passages: [Record(T0.AddSeconds(-5), "L1", PassageUsage.Wallet)]);

        var result = Decide(card, lists: Lists(actions: [Action(1, 1000)]));

        Assert.Equal(OfflineValidationReasons.AlreadyValidated, result.Reason);
        Assert.Empty(result.AppliedActions);
        Assert.Equal(0, result.AppliedActionNumber);
        Assert.False(result.RequiresCardWrite);
    }

    // ---- Étape 5 : actions de recharge ----

    [Fact]
    public void Step5_PendingActionIsAppliedThenWalletIsDebited()
    {
        var result = Decide(Card(wallet: 2_000), lists: Lists(actions: [Action(1, 5_000)]));

        Assert.True(result.IsAccepted);
        Assert.Equal(OfflineValidationReasons.WalletDebited, result.Reason);
        Assert.Equal([1L], result.AppliedActions.Select(a => a.Number));
        Assert.Equal(1, result.AppliedActionNumber);
        Assert.Equal(2_000, result.WalletBeforeMillimes);
        Assert.Equal(2_000 + 5_000 - UrbanStandardFare, result.WalletAfterMillimes);
        Assert.Equal(OfflineEventKind.Validation, result.EventKind);
    }

    [Fact]
    public void Step5_ActionMakesAnEmptyWalletSufficient()
    {
        var result = Decide(Card(wallet: 0), lists: Lists(actions: [Action(1, 2_000)]));

        Assert.True(result.IsAccepted);
        Assert.Equal(500, result.WalletAfterMillimes);
    }

    [Fact]
    public void Step5_ActionAlreadyAppliedIsNeverAppliedTwice()
    {
        var card = Card(wallet: 3_000, lastAction: 2);

        var result = Decide(card, lists: Lists(actions: [Action(1, 1_000), Action(2, 1_000)]));

        Assert.Empty(result.AppliedActions);
        Assert.Equal(2, result.AppliedActionNumber);
        Assert.Equal(3_000 - UrbanStandardFare, result.WalletAfterMillimes);
    }

    [Fact]
    public void Step5_ActionsAreAppliedInOrderAndStopAtTheFirstGap()
    {
        var card = Card(wallet: 1_000, lastAction: 1);

        var result = Decide(card, lists: Lists(actions: [Action(5, 1_000), Action(3, 1_000), Action(2, 1_000)]));

        Assert.Equal([2L, 3L], result.AppliedActions.Select(a => a.Number));
        Assert.Equal(3, result.AppliedActionNumber);
    }

    [Fact]
    public void Step5_NoActionAppliedWhenTheNextNumberIsMissing()
    {
        var result = Decide(Card(lastAction: 1), lists: Lists(actions: [Action(3, 1_000)]));

        Assert.Empty(result.AppliedActions);
        Assert.Equal(1, result.AppliedActionNumber);
    }

    [Fact]
    public void Step5_ActionExceedingCapStaysPendingAndIsFlagged()
    {
        var result = Decide(Card(wallet: 49_000), lists: Lists(actions: [Action(1, 2_000)]));

        Assert.True(result.IsAccepted);
        Assert.Empty(result.AppliedActions);
        Assert.Equal(0, result.AppliedActionNumber);
        Assert.True(result.Markers.HasFlag(OfflinePassageMarkers.ActionDeferredByCap));
        Assert.Equal(49_000 - UrbanStandardFare, result.WalletAfterMillimes);
    }

    [Fact]
    public void Step5_CapIsReachedExactly_ThenFollowingActionIsDeferred()
    {
        var card = Card(wallet: 48_000);

        var result = Decide(card, lists: Lists(actions: [Action(1, 2_000), Action(2, 100)]));

        Assert.Equal([1L], result.AppliedActions.Select(a => a.Number));
        Assert.True(result.Markers.HasFlag(OfflinePassageMarkers.ActionDeferredByCap));
        Assert.Equal(50_000 - UrbanStandardFare, result.WalletAfterMillimes);
    }

    [Fact]
    public void Step5_ActionsOfOtherCardsAreIgnored()
    {
        var result = Decide(Card(), lists: Lists(actions: [new PendingRechargeAction("FFFF0000", 1, 1_000)]));

        Assert.Empty(result.AppliedActions);
    }

    [Fact]
    public void Step5_RefusedPassageWithAppliedAction_MustBeJournaledAsActionApplied()
    {
        var result = Decide(Card(wallet: 0), lists: Lists(actions: [Action(1, 500)]));

        Assert.Equal(ValidationDecision.Rejected, result.Decision);
        Assert.Equal(OfflineValidationReasons.InsufficientFunds, result.Reason);
        Assert.Equal([1L], result.AppliedActions.Select(a => a.Number));
        Assert.Equal(1, result.AppliedActionNumber);
        Assert.Equal(500, result.WalletAfterMillimes);
        Assert.Null(result.NewPassageRecord);
        Assert.True(result.RequiresCardWrite);
        Assert.Equal(OfflineEventKind.ActionApplied, result.EventKind);
    }

    // ---- Étape 6 : titre ----

    [Fact]
    public void Step6_ContractCoveringBoardingZone_AcceptsWithoutDebit()
    {
        var card = Card(wallet: 0, contracts:
        [
            new CardContract(0, T0.AddDays(-1), T0.AddDays(30), ["Z2"]),
            new CardContract(2, T0.AddDays(-1), T0.AddDays(30), ["Z1", "Z2"]),
        ]);

        var result = Decide(card);

        Assert.True(result.IsAccepted);
        Assert.Equal(OfflineValidationReasons.ContractValid, result.Reason);
        Assert.Equal(PassageUsage.Contract, result.Usage);
        Assert.Equal(2, result.ContractIndex);
        Assert.Equal(0, result.DebitMillimes);
        Assert.Null(result.FareMillimes);
        Assert.Equal(0, result.WalletAfterMillimes);
        Assert.Equal(new CardPassageRecord(T0, "L1", PassageUsage.Contract), result.NewPassageRecord);
    }

    [Theory]
    [InlineData(0, 1, true)]   // début inclus
    [InlineData(-30, 0, false)] // fin exclue
    [InlineData(1, 30, false)] // pas encore valable
    public void Step6_ContractValidityBoundaries(int fromDays, int untilDays, bool expectedContract)
    {
        var card = Card(contracts: [new CardContract(0, T0.AddDays(fromDays), T0.AddDays(untilDays), ["Z1"])]);

        var result = Decide(card);

        Assert.Equal(expectedContract ? PassageUsage.Contract : PassageUsage.Wallet, result.Usage);
    }

    [Fact]
    public void Step6_ContractStillAppliesPendingActions()
    {
        var card = Card(wallet: 0, contracts: [new CardContract(0, T0.AddDays(-1), T0.AddDays(30), ["Z1"])]);

        var result = Decide(card, lists: Lists(actions: [Action(1, 3_000)]));

        Assert.Equal(PassageUsage.Contract, result.Usage);
        Assert.Equal(3_000, result.WalletAfterMillimes);
        Assert.Equal(1, result.AppliedActionNumber);
    }

    [Fact]
    public void Step6_ContractTakesPrecedenceOverTransfer()
    {
        var card = Card(
            contracts: [new CardContract(0, T0.AddDays(-1), T0.AddDays(30), ["Z1"])],
            passages: [Record(T0.AddMinutes(-10), "L2", PassageUsage.Wallet)]);

        Assert.Equal(PassageUsage.Contract, Decide(card).Usage);
    }

    // ---- Étape 7 : correspondance ----

    [Fact]
    public void Step7_TransferWithinWindowOnAnotherLine_IsFree()
    {
        var card = Card(wallet: 0, passages: [Record(T0.AddMinutes(-30), "L2", PassageUsage.Wallet)]);

        var result = Decide(card);

        Assert.True(result.IsAccepted);
        Assert.Equal(OfflineValidationReasons.Transfer, result.Reason);
        Assert.Equal(PassageUsage.Transfer, result.Usage);
        Assert.Equal(0, result.DebitMillimes);
        Assert.Equal(new CardPassageRecord(T0, "L1", PassageUsage.Transfer), result.NewPassageRecord);
    }

    [Fact]
    public void Step7_SameLineIsNotATransfer()
    {
        var card = Card(passages: [Record(T0.AddMinutes(-30), "L1", PassageUsage.Wallet)]);

        Assert.Equal(PassageUsage.Wallet, Decide(card).Usage);
    }

    [Theory]
    [InlineData(59, PassageUsage.Transfer)]
    [InlineData(60, PassageUsage.Wallet)]
    public void Step7_TransferWindowBoundary(int minutesSincePaidPassage, PassageUsage expected)
    {
        var card = Card(passages: [Record(T0.AddMinutes(-minutesSincePaidPassage), "L2", PassageUsage.Wallet)]);

        Assert.Equal(expected, Decide(card).Usage);
    }

    [Fact]
    public void Step7_ContractPassageDoesNotOpenATransferWindow()
    {
        var card = Card(passages: [Record(T0.AddMinutes(-10), "L2", PassageUsage.Contract)]);

        Assert.Equal(PassageUsage.Wallet, Decide(card).Usage);
    }

    [Fact]
    public void Step7_WindowStartsAtThePaidPassage_TransfersDoNotChain()
    {
        var card = Card(passages:
        [
            Record(T0.AddMinutes(-70), "L1", PassageUsage.Wallet),
            Record(T0.AddMinutes(-30), "L2", PassageUsage.Transfer),
        ]);

        Assert.Equal(PassageUsage.Wallet, Decide(card, Passage(line: "L3")).Usage);
    }

    [Fact]
    public void Step7_SeveralTransfersAllowedWithinTheWindowOfThePaidPassage()
    {
        var card = Card(passages:
        [
            Record(T0.AddMinutes(-50), "L1", PassageUsage.Wallet),
            Record(T0.AddMinutes(-20), "L2", PassageUsage.Transfer),
        ]);

        Assert.Equal(PassageUsage.Transfer, Decide(card, Passage(line: "L3")).Usage);
    }

    // ---- Étapes 8 et 9 : porte-monnaie ----

    [Fact]
    public void Step8_ExactFareIsAccepted_OneMillimeShortIsRefused()
    {
        var exact = Decide(Card(wallet: UrbanStandardFare));
        Assert.True(exact.IsAccepted);
        Assert.Equal(0, exact.WalletAfterMillimes);
        Assert.Equal(UrbanStandardFare, exact.DebitMillimes);
        Assert.Equal(UrbanStandardFare, exact.FareMillimes);
        Assert.Equal("2026-12-v1", exact.FareGridVersion);
        Assert.Equal(new CardPassageRecord(T0, "L1", PassageUsage.Wallet), exact.NewPassageRecord);

        var shortByOne = Decide(Card(wallet: UrbanStandardFare - 1));
        Assert.Equal(ValidationDecision.Rejected, shortByOne.Decision);
        Assert.Equal(OfflineValidationReasons.InsufficientFunds, shortByOne.Reason);
        Assert.Equal(UrbanStandardFare, shortByOne.FareMillimes);
        Assert.Equal(UrbanStandardFare - 1, shortByOne.WalletAfterMillimes);
        Assert.False(shortByOne.RequiresCardWrite);
        Assert.Equal(OfflineEventKind.Validation, shortByOne.EventKind);
    }

    [Theory]
    [InlineData("Z1", "URBAN", "STUDENT", UrbanStudentFare)]
    [InlineData("Z2", "SUBURBAN", "STANDARD", 3000)]
    public void Step8_FareDependsOnZoneLineTypeAndProfile(string zone, string lineType, string profile, int expectedFare)
    {
        var result = Decide(Card(profile: profile), Passage(zone: zone, lineType: lineType));

        Assert.Equal(expectedFare, result.DebitMillimes);
    }

    [Fact]
    public void Step8_UnknownProfile_RefusesWithFareNotFound()
    {
        var result = Decide(Card(profile: "UNKNOWN"));

        Assert.Equal(OfflineValidationReasons.FareNotFound, result.Reason);
        Assert.Null(result.FareMillimes);
        Assert.True(result.Markers.HasFlag(OfflinePassageMarkers.FareNotFound));
    }

    [Fact]
    public void Step8_UnknownProfileStillTravelsOnAContract()
    {
        var card = Card(profile: "UNKNOWN", contracts: [new CardContract(0, T0.AddDays(-1), T0.AddDays(30), ["Z1"])]);

        Assert.Equal(PassageUsage.Contract, Decide(card).Usage);
    }

    // ---- Marqueurs ----

    [Theory]
    [InlineData(24 * 60, false)]
    [InlineData(24 * 60 + 1, true)]
    public void Flags_ListsStaleAfterMaxAge_PassageStillDecidedNormally(int listAgeMinutes, bool expectedStale)
    {
        var result = Decide(Card(), lists: Lists(issuedAt: T0.AddMinutes(-listAgeMinutes)));

        Assert.True(result.IsAccepted);
        Assert.Equal(expectedStale, result.Markers.HasFlag(OfflinePassageMarkers.ListsStale));
    }

    [Fact]
    public void Flags_ZoneDefaulted()
    {
        var result = Decide(Card(), Passage(source: ZoneSource.LineDefault));

        Assert.Equal(OfflinePassageMarkers.ZoneDefaulted, result.Markers);
    }

    [Fact]
    public void Flags_NoneForANominalPassage()
    {
        Assert.Equal(OfflinePassageMarkers.None, Decide(Card()).Markers);
    }

    [Fact]
    public void Decide_RejectsNullArguments()
    {
        var read = CardReadResult.Authenticated(Card(), 0);
        Assert.Throws<ArgumentNullException>(() => OfflineValidationPolicy.Decide(null!, Passage(), Lists(), Grid, OfflineRuleSettings.Default, null));
        Assert.Throws<ArgumentNullException>(() => OfflineValidationPolicy.Decide(read, null!, Lists(), Grid, OfflineRuleSettings.Default, null));
        Assert.Throws<ArgumentNullException>(() => OfflineValidationPolicy.Decide(read, Passage(), null!, Grid, OfflineRuleSettings.Default, null));
        Assert.Throws<ArgumentNullException>(() => OfflineValidationPolicy.Decide(read, Passage(), Lists(), null!, OfflineRuleSettings.Default, null));
        Assert.Throws<ArgumentNullException>(() => OfflineValidationPolicy.Decide(read, Passage(), Lists(), Grid, null!, null));
    }
}
