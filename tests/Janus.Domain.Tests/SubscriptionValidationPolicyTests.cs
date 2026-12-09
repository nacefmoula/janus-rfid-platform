using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;

namespace Janus.Domain.Tests;

/// <summary>Règle de validation en 6 étapes du modèle sans porte-monnaie (ADR-010 §5, lot 7.0a).</summary>
public class SubscriptionValidationPolicyTests
{
    private const string Uid = "04A1B2C3D4E5F6";
    private static readonly TimeSpan TunisOffset = TimeSpan.FromHours(1);
    private static readonly SaleReference Sale = new("GUICHET-01", 41);

    /// <summary>Lundi 11 janvier 2027, 8 h à Tunis.</summary>
    private static readonly DateTimeOffset Monday = Tunis(2027, 1, 11, 8, 0);

    private static DateTimeOffset Tunis(int year, int month, int day, int hour, int minute, int second = 0) =>
        new(year, month, day, hour, minute, second, TunisOffset);

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    private static SubscriptionContract Contract(
        int index = 0,
        DateOnly? first = null,
        DateOnly? last = null,
        SubscriptionPerimeter? perimeter = null,
        SubscriptionVariant variant = SubscriptionVariant.AllDays,
        SaleReference? sale = null) =>
        new(index, "MONTH-NETWORK", first ?? Day(2027, 1, 1), last ?? Day(2027, 1, 30), perimeter ?? SubscriptionPerimeter.Network, variant, sale ?? Sale);

    private static SubscriptionCardImage Card(
        IEnumerable<SubscriptionContract>? contracts = null,
        CardProfile? profile = null,
        DateOnly? cardLastDay = null,
        IEnumerable<SubscriptionPassageRecord>? passages = null) =>
        new(Uid, cardLastDay ?? Day(2030, 12, 31), profile ?? new CardProfile("CIVIL", null), contracts ?? [Contract()], passages ?? []);

    private static SubscriptionPassageContext Passage(
        DateTimeOffset? at = null,
        string line = "L1",
        string section = "S1",
        string equipment = "BUS-001",
        SectionSource source = SectionSource.Gps) =>
        new(at ?? Monday, equipment, line, section, source);

    private static SubscriptionLists Lists(
        DateTimeOffset? issuedAt = null,
        IEnumerable<string>? opposedCards = null,
        IEnumerable<string>? opposedEquipments = null,
        HolidayCalendar? holidays = null) =>
        new(7, issuedAt ?? Monday.AddHours(-1), opposedCards ?? [], opposedEquipments ?? [], holidays ?? HolidayCalendar.Empty);

    private static SubscriptionValidationResult Decide(
        SubscriptionCardImage card,
        SubscriptionPassageContext? passage = null,
        SubscriptionLists? lists = null,
        long counter = 5,
        long? lastKnownCounter = null,
        SubscriptionRuleSettings? settings = null) =>
        SubscriptionValidationPolicy.Decide(SubscriptionCardRead.Authenticated(card, counter), passage ?? Passage(), lists ?? Lists(),
            settings ?? SubscriptionRuleSettings.Default(), lastKnownCounter);

    private static void AssertRefused(SubscriptionValidationResult result, string reason)
    {
        Assert.Equal(ValidationDecision.Rejected, result.Decision);
        Assert.Equal(reason, result.Reason);
        Assert.Null(result.ContractIndex);
        Assert.Null(result.Sale);
        Assert.Null(result.NewPassageRecord);
        Assert.False(result.RequiresCardWrite);
    }

    // ---- Acceptation ----

    [Fact]
    public void ValidSubscription_IsAcceptedWithoutAnyAmountAndWritesThePassage()
    {
        var result = Decide(Card());

        Assert.Equal(ValidationDecision.Accepted, result.Decision);
        Assert.Equal(SubscriptionValidationReasons.SubscriptionValid, result.Reason);
        Assert.Equal(0, result.ContractIndex);
        Assert.Equal(Sale, result.Sale);
        Assert.Equal(Day(2027, 1, 11), result.ServiceDay);
        Assert.Equal(new SubscriptionPassageRecord(Monday, "L1", "S1", 0), result.NewPassageRecord);
        Assert.True(result.RequiresCardWrite);
        Assert.Equal(SubscriptionPassageMarkers.None, result.Markers);
    }

    [Fact]
    public void UnlimitedSubscription_HasNoDailyLimit()
    {
        var card = Card();
        for (var i = 0; i < 20; i++)
            Assert.True(Decide(card, Passage(at: Monday.AddMinutes(5 * i))).IsAccepted);
    }

    [Fact]
    public void SeveralValidSubscriptions_TheLowestSlotIsUsed()
    {
        var card = Card([Contract(index: 2, sale: new SaleReference("GUICHET-02", 9)), Contract(index: 1)]);

        var result = Decide(card);

        Assert.Equal(1, result.ContractIndex);
        Assert.Equal(Sale, result.Sale);
    }

    [Fact]
    public void AnInvalidSlotIsSkipped_TheNextValidOneIsUsed()
    {
        var lineOnly = SubscriptionPerimeter.ForLines([new LineSections("L9", ["S1"])]);
        var card = Card([Contract(index: 0, perimeter: lineOnly), Contract(index: 3, sale: new SaleReference("GUICHET-02", 9))]);

        var result = Decide(card);

        Assert.Equal(3, result.ContractIndex);
        Assert.Equal(new SaleReference("GUICHET-02", 9), result.Sale);
    }

    // ---- Étape 1 : authentification et sceaux ----

    [Fact]
    public void Step1_SecureModuleUnavailable()
    {
        var result = SubscriptionValidationPolicy.Decide(SubscriptionCardRead.SecureModuleUnavailable(), Passage(), Lists(), SubscriptionRuleSettings.Default(), null);

        AssertRefused(result, SubscriptionValidationReasons.SamUnavailable);
    }

    [Fact]
    public void Step1_AuthenticationFailed()
    {
        var result = SubscriptionValidationPolicy.Decide(SubscriptionCardRead.AuthenticationFailed(), Passage(), Lists(), SubscriptionRuleSettings.Default(), null);

        AssertRefused(result, SubscriptionValidationReasons.CardNotAuthenticated);
    }

    [Fact]
    public void Step1_InvalidDataSeal_IsRefusedAndMarked_EvenOnAnOpposedCard()
    {
        var read = SubscriptionCardRead.DataInvalid(Uid, 5);

        var result = SubscriptionValidationPolicy.Decide(read, Passage(), Lists(opposedCards: [Uid]), SubscriptionRuleSettings.Default(), null);

        AssertRefused(result, SubscriptionValidationReasons.CardDataInvalid);
        Assert.Equal(SubscriptionPassageMarkers.CardDataInvalid, result.Markers);
    }

    [Fact]
    public void Step1_InvalidDataSeal_StillMarksACounterRewind()
    {
        var result = SubscriptionValidationPolicy.Decide(SubscriptionCardRead.DataInvalid(Uid, 3), Passage(), Lists(), SubscriptionRuleSettings.Default(), 8);

        Assert.Equal(SubscriptionPassageMarkers.CardDataInvalid | SubscriptionPassageMarkers.CounterRewind, result.Markers);
    }

    // ---- Étape 2 : opposition ----

    [Fact]
    public void Step2_OpposedCard()
    {
        AssertRefused(Decide(Card(), lists: Lists(opposedCards: ["04a1b2c3d4e5f6"])), SubscriptionValidationReasons.CardOpposed);
    }

    [Fact]
    public void Step2_OpposedEquipment()
    {
        AssertRefused(Decide(Card(), lists: Lists(opposedEquipments: ["BUS-001"])), SubscriptionValidationReasons.EquipmentOpposed);
    }

    [Fact]
    public void Step2_OppositionComesBeforeTheCounterRewind_WhichIsStillMarked()
    {
        var result = Decide(Card(), lists: Lists(opposedCards: [Uid]), counter: 3, lastKnownCounter: 8);

        AssertRefused(result, SubscriptionValidationReasons.CardOpposed);
        Assert.Equal(SubscriptionPassageMarkers.CounterRewind, result.Markers);
    }

    // ---- Étape 3 : compteur qui recule ----

    [Fact]
    public void Step3_CounterRewind_IsRefusedWithoutWriting()
    {
        var result = Decide(Card(), counter: 3, lastKnownCounter: 8);

        AssertRefused(result, SubscriptionValidationReasons.CardCounterRewind);
        Assert.Equal(SubscriptionPassageMarkers.CounterRewind, result.Markers);
    }

    [Theory]
    [InlineData(8L)]
    [InlineData(7L)]
    [InlineData(null)]
    public void Step3_SameOrLowerKnownCounterOrFirstSeen_IsNotARewind(long? lastKnown)
    {
        Assert.True(Decide(Card(), counter: 8, lastKnownCounter: lastKnown).IsAccepted);
    }

    // ---- Étape 4 : carte expirée ----

    [Fact]
    public void Step4_CardExpiry_FollowsTheServiceDay()
    {
        var card = Card(cardLastDay: Day(2027, 1, 10), contracts: [Contract(last: Day(2027, 1, 31))]);

        Assert.True(Decide(card, Passage(at: Tunis(2027, 1, 11, 2, 59))).IsAccepted);
        AssertRefused(Decide(card, Passage(at: Tunis(2027, 1, 11, 3, 0))), SubscriptionValidationReasons.CardExpired);
    }

    [Fact]
    public void Step4_ExpiredCardComesBeforeAnExpiredProfile()
    {
        var card = Card(cardLastDay: Day(2027, 1, 1), profile: new CardProfile("SCOLAIRE", Day(2027, 1, 1)));

        AssertRefused(Decide(card), SubscriptionValidationReasons.CardExpired);
    }

    // ---- Étape 5 : anti-retour ----

    [Theory]
    [InlineData(-59, true)]
    [InlineData(59, true)]
    [InlineData(-60, false)]
    [InlineData(60, false)]
    public void Step5_AntiPassbackOf60s_InBothDirections(int secondsFromLastPassage, bool refused)
    {
        var record = new SubscriptionPassageRecord(Monday, "L2", "S4", 0);
        var result = Decide(Card(passages: [record]), Passage(at: Monday.AddSeconds(secondsFromLastPassage)));

        if (refused)
            AssertRefused(result, SubscriptionValidationReasons.AlreadyValidated);
        else
            Assert.True(result.IsAccepted);
    }

    [Fact]
    public void Step5_AntiPassbackComesBeforeTheSubscriptionCheck()
    {
        var record = new SubscriptionPassageRecord(Monday, "L1", "S1", 0);

        AssertRefused(Decide(Card(contracts: [], passages: [record]), Passage(at: Monday.AddSeconds(10))), SubscriptionValidationReasons.AlreadyValidated);
    }

    // ---- Étape 6 : motif le plus précis ----

    [Fact]
    public void Step6_NoSubscriptionOnTheCard()
    {
        AssertRefused(Decide(Card(contracts: [])), SubscriptionValidationReasons.NoSubscription);
    }

    [Fact]
    public void Step6_ExpiredProfile_ComesBeforeThePeriod()
    {
        var card = Card(profile: new CardProfile("SCOLAIRE", Day(2027, 1, 10)), contracts: [Contract(first: Day(2027, 2, 1), last: Day(2027, 2, 7))]);

        AssertRefused(Decide(card), SubscriptionValidationReasons.ProfileExpired);
    }

    [Theory]
    [InlineData(2027, 1, 12, 2027, 1, 18)]
    [InlineData(2026, 12, 1, 2027, 1, 10)]
    public void Step6_SubscriptionNotStartedOrEnded(int fy, int fm, int fd, int ly, int lm, int ld)
    {
        var card = Card(contracts: [Contract(first: Day(fy, fm, fd), last: Day(ly, lm, ld))]);

        AssertRefused(Decide(card), SubscriptionValidationReasons.SubscriptionNotInPeriod);
    }

    [Theory]
    [InlineData("L2", "S1")]
    [InlineData("L1", "S3")]
    public void Step6_OutsideThePerimeter(string line, string section)
    {
        var perimeter = SubscriptionPerimeter.ForLines([new LineSections("L1", ["S1", "S2"])]);
        var card = Card(contracts: [Contract(perimeter: perimeter)]);

        AssertRefused(Decide(card, Passage(line: line, section: section)), SubscriptionValidationReasons.OutsidePerimeter);
        Assert.True(Decide(card, Passage(line: "L1", section: "S2")).IsAccepted);
    }

    [Fact]
    public void Step6_DayNotCovered_IsReportedOnlyWhenPeriodAndPerimeterMatch()
    {
        var card = Card(contracts: [Contract(variant: SubscriptionVariant.SundaysAndHolidays)]);

        AssertRefused(Decide(card), SubscriptionValidationReasons.DayNotCovered);
    }

    [Fact]
    public void Step6_ThePeriodIsCheckedBeforeThePerimeterAcrossAllSlots()
    {
        // Emplacement 0 : en cours mais hors périmètre ; emplacement 1 : bon périmètre mais terminé.
        var otherLine = SubscriptionPerimeter.ForLines([new LineSections("L9", ["S1"])]);
        var card = Card(contracts: [Contract(index: 0, perimeter: otherLine), Contract(index: 1, first: Day(2026, 12, 1), last: Day(2026, 12, 31))]);

        AssertRefused(Decide(card), SubscriptionValidationReasons.OutsidePerimeter);
    }

    // ---- Point 1 du relecteur : journée de service à 3 h ----

    [Theory]
    [InlineData(10, 2, 59, false)] // dimanche 2 h 59 : journée du samedi
    [InlineData(10, 3, 0, true)]   // dimanche 3 h 00
    [InlineData(11, 2, 59, true)]  // lundi 2 h 59 : encore la journée du dimanche
    [InlineData(11, 3, 0, false)]  // lundi 3 h 00
    public void ServiceDay_SundayVariant_AroundThe3amLimit(int day, int hour, int minute, bool accepted)
    {
        var card = Card(contracts: [Contract(variant: SubscriptionVariant.SundaysAndHolidays)]);

        var result = Decide(card, Passage(at: Tunis(2027, 1, day, hour, minute)));

        if (accepted)
            Assert.True(result.IsAccepted);
        else
            AssertRefused(result, SubscriptionValidationReasons.DayNotCovered);
    }

    [Theory]
    [InlineData(9, 2, 59, false)]  // vendredi férié 2 h 59 : journée du jeudi
    [InlineData(9, 3, 0, true)]    // vendredi férié 3 h 00
    [InlineData(10, 2, 59, true)]  // samedi 2 h 59 : encore la journée fériée
    [InlineData(10, 3, 0, false)]  // samedi 3 h 00
    public void ServiceDay_HolidayVariant_AroundThe3amLimit(int day, int hour, int minute, bool accepted)
    {
        var card = Card(contracts: [Contract(first: Day(2027, 4, 1), last: Day(2027, 4, 30), variant: SubscriptionVariant.SundaysAndHolidays)]);
        var lists = Lists(issuedAt: Tunis(2027, 4, 8, 12, 0), holidays: new HolidayCalendar([Day(2027, 4, 9)]));

        var result = Decide(card, Passage(at: Tunis(2027, 4, day, hour, minute)), lists);

        if (accepted)
            Assert.True(result.IsAccepted);
        else
            AssertRefused(result, SubscriptionValidationReasons.DayNotCovered);
    }

    [Fact]
    public void ServiceDay_AHolidayAddedAfterTheSaleApplies()
    {
        var card = Card(contracts: [Contract(variant: SubscriptionVariant.SundaysAndHolidays)]);

        AssertRefused(Decide(card), SubscriptionValidationReasons.DayNotCovered);
        Assert.True(Decide(card, lists: Lists(holidays: new HolidayCalendar([Day(2027, 1, 11)]))).IsAccepted);
    }

    [Fact]
    public void ServiceDay_ASubscriptionDoesNotStopInTheMiddleOfANightService()
    {
        var card = Card(contracts: [Contract(last: Day(2027, 1, 10))]);

        Assert.True(Decide(card, Passage(at: Tunis(2027, 1, 11, 0, 30))).IsAccepted);
        Assert.True(Decide(card, Passage(at: Tunis(2027, 1, 11, 2, 59))).IsAccepted);
        AssertRefused(Decide(card, Passage(at: Tunis(2027, 1, 11, 3, 0))), SubscriptionValidationReasons.SubscriptionNotInPeriod);
    }

    [Fact]
    public void ServiceDay_ASubscriptionStartsAt3amOnItsFirstDay()
    {
        var card = Card(contracts: [Contract(first: Day(2027, 1, 11), last: Day(2027, 1, 17))]);

        AssertRefused(Decide(card, Passage(at: Tunis(2027, 1, 11, 2, 59))), SubscriptionValidationReasons.SubscriptionNotInPeriod);
        Assert.True(Decide(card, Passage(at: Tunis(2027, 1, 11, 3, 0))).IsAccepted);
    }

    [Fact]
    public void ServiceDay_ACompanyEndTimeOf4amMovesTheLimit()
    {
        var settings = new SubscriptionRuleSettings(TimeSpan.FromSeconds(60), TimeSpan.FromHours(24),
            ServiceDayClock.Create(ServiceDayClock.DefaultTimeZoneId, TimeSpan.FromHours(4)));
        var card = Card(contracts: [Contract(variant: SubscriptionVariant.SundaysAndHolidays)]);

        Assert.True(Decide(card, Passage(at: Tunis(2027, 1, 11, 3, 59)), settings: settings).IsAccepted);
        AssertRefused(Decide(card, Passage(at: Tunis(2027, 1, 11, 4, 0)), settings: settings), SubscriptionValidationReasons.DayNotCovered);
    }

    // ---- Point 2 du relecteur : fin du profil ----

    [Fact]
    public void ProfileEnd_TheSubscriptionStopsWithTheProfile_AndTheCardIsNotBlocked()
    {
        // 30 jours achetés le samedi 20 juin 2026 par un scolaire dont le profil finit le 30 juin.
        var school = new CardProfile("SCOLAIRE", Day(2026, 6, 30));
        var term = SubscriptionTerm.Compute(Day(2026, 6, 20), Day(2026, 6, 20), 30, school);
        var contract = Contract(first: term.FirstServiceDay, last: term.LastServiceDay);
        var card = Card(profile: school, contracts: [contract]);
        var lists = Lists(issuedAt: Tunis(2026, 6, 30, 12, 0));

        Assert.True(term.TruncatedByProfile);
        Assert.True(Decide(card, Passage(at: Tunis(2026, 7, 1, 2, 59)), lists).IsAccepted);
        var afterProfile = Decide(card, Passage(at: Tunis(2026, 7, 1, 3, 0)), lists);
        AssertRefused(afterProfile, SubscriptionValidationReasons.ProfileExpired);
        Assert.NotEqual(SubscriptionValidationReasons.CardExpired, afterProfile.Reason);
    }

    [Fact]
    public void ProfileEnd_AnExpiredProfileOnlyInvalidatesSubscriptions_RenewalAndANewSaleMakeTheSameCardValidAgain()
    {
        var expired = Card(profile: new CardProfile("SCOLAIRE", Day(2026, 6, 30)),
            contracts: [Contract(first: Day(2026, 6, 1), last: Day(2026, 6, 30))]);
        var at = Tunis(2026, 9, 15, 7, 30);
        var lists = Lists(issuedAt: at.AddHours(-1));

        AssertRefused(Decide(expired, Passage(at: at), lists, counter: 12), SubscriptionValidationReasons.ProfileExpired);

        // Même carte (même UID, compteur plus haut) : profil renouvelé au guichet, nouvel abonnement.
        var renewedProfile = new CardProfile("SCOLAIRE", Day(2027, 6, 30));
        var term = SubscriptionTerm.Compute(Day(2026, 9, 15), Day(2026, 9, 15), 30, renewedProfile);
        var renewed = Card(profile: renewedProfile, contracts: [Contract(index: 1, first: term.FirstServiceDay, last: term.LastServiceDay, sale: new SaleReference("GUICHET-01", 77))]);

        var result = Decide(renewed, Passage(at: at), lists, counter: 14, lastKnownCounter: 12);

        Assert.True(result.IsAccepted);
        Assert.Equal(new SaleReference("GUICHET-01", 77), result.Sale);
    }

    // ---- Marqueurs et contrat ----

    [Fact]
    public void Markers_StaleListsAndDefaultedSection_AreRaisedOnAcceptance()
    {
        var result = Decide(Card(), Passage(source: SectionSource.LineDefault), Lists(issuedAt: Monday.AddHours(-25)));

        Assert.True(result.IsAccepted);
        Assert.Equal(SubscriptionPassageMarkers.ListsStale | SubscriptionPassageMarkers.SectionDefaulted, result.Markers);
    }

    [Fact]
    public void Markers_ListsExactly24hOld_AreNotStale()
    {
        Assert.Equal(SubscriptionPassageMarkers.None, Decide(Card(), lists: Lists(issuedAt: Monday.AddHours(-24))).Markers);
    }

    [Fact]
    public void Reasons_AreFrozen()
    {
        Assert.Equal(
            ["SAM_UNAVAILABLE", "CARD_NOT_AUTHENTICATED", "CARD_DATA_INVALID", "CARD_OPPOSED", "EQUIPMENT_OPPOSED", "CARD_COUNTER_REWIND",
             "CARD_EXPIRED", "ALREADY_VALIDATED", "SUBSCRIPTION_VALID", "NO_SUBSCRIPTION", "PROFILE_EXPIRED", "SUBSCRIPTION_NOT_IN_PERIOD",
             "OUTSIDE_PERIMETER", "DAY_NOT_COVERED"],
            new[]
            {
                SubscriptionValidationReasons.SamUnavailable, SubscriptionValidationReasons.CardNotAuthenticated, SubscriptionValidationReasons.CardDataInvalid,
                SubscriptionValidationReasons.CardOpposed, SubscriptionValidationReasons.EquipmentOpposed, SubscriptionValidationReasons.CardCounterRewind,
                SubscriptionValidationReasons.CardExpired, SubscriptionValidationReasons.AlreadyValidated, SubscriptionValidationReasons.SubscriptionValid,
                SubscriptionValidationReasons.NoSubscription, SubscriptionValidationReasons.ProfileExpired, SubscriptionValidationReasons.SubscriptionNotInPeriod,
                SubscriptionValidationReasons.OutsidePerimeter, SubscriptionValidationReasons.DayNotCovered,
            });
    }

    [Fact]
    public void Inputs_AreValidated()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SubscriptionPassageContext(Monday, "BUS-001", "L1", "S1", (SectionSource)7));
        Assert.Throws<ArgumentException>(() => new SubscriptionPassageContext(Monday, "BUS-001", "L1", " ", SectionSource.Gps));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SubscriptionRuleSettings(TimeSpan.Zero, TimeSpan.FromHours(24), ServiceDayClock.Default()));
        Assert.Throws<ArgumentOutOfRangeException>(() => SubscriptionCardRead.Authenticated(Card(), -1));
    }
}
