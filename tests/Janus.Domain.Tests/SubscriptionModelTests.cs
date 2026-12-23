using Janus.Domain.Subscriptions;

namespace Janus.Domain.Tests;

/// <summary>Journée de service, calendrier, modèle des abonnements et durée vendue (ADR-010 §2, lot 7.0a).</summary>
public class SubscriptionModelTests
{
    private static readonly TimeSpan TunisOffset = TimeSpan.FromHours(1);

    private static DateTimeOffset Tunis(int year, int month, int day, int hour, int minute, int second = 0) =>
        new(year, month, day, hour, minute, second, TunisOffset);

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    /// <summary>
    /// Fuseau de test avec heure d'été (+1 h, +2 h l'été) : passage à l'heure d'été le dernier dimanche de mars
    /// à 2 h (2 h → 3 h, heure sautée), retour le dernier dimanche d'octobre à 3 h (3 h → 2 h, heure répétée).
    /// </summary>
    private static TimeZoneInfo DaylightSavingZone()
    {
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));
        return TimeZoneInfo.CreateCustomTimeZone("Test/DST", TimeSpan.FromHours(1), "Test DST", "Test standard", "Test daylight", [rule]);
    }

    // ---- Journée de service ----

    [Fact]
    public void ServiceDay_DefaultClock_IsTunisWithAnEndAt3()
    {
        var clock = ServiceDayClock.Default();

        Assert.Equal(TimeSpan.FromHours(3), clock.EndTime);
        Assert.Equal(TunisOffset, clock.TimeZone.GetUtcOffset(new DateTime(2027, 7, 1)));
    }

    [Theory]
    [InlineData(2, 59, 59, 9)]
    [InlineData(3, 0, 0, 10)]
    [InlineData(0, 30, 0, 9)]
    [InlineData(23, 59, 0, 10)]
    public void ServiceDay_EndsAt3_ABusAt0h30CountsForThePreviousDay(int hour, int minute, int second, int expectedDay)
    {
        var clock = ServiceDayClock.Default();

        Assert.Equal(Day(2027, 1, expectedDay), clock.ServiceDayOf(Tunis(2027, 1, 10, hour, minute, second)));
    }

    [Fact]
    public void ServiceDay_DependsOnTheTimeZoneNotOnTheInstantOffset()
    {
        var clock = ServiceDayClock.Default();

        // 01:59 UTC = 02:59 à Tunis : encore la veille.
        Assert.Equal(Day(2027, 1, 9), clock.ServiceDayOf(new DateTimeOffset(2027, 1, 10, 1, 59, 0, TimeSpan.Zero)));
        Assert.Equal(Day(2027, 1, 10), clock.ServiceDayOf(new DateTimeOffset(2027, 1, 10, 2, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void ServiceDay_EndTimeIsSetPerCompany()
    {
        var clock = ServiceDayClock.Create(ServiceDayClock.DefaultTimeZoneId, TimeSpan.FromHours(4));

        Assert.Equal(Day(2027, 1, 9), clock.ServiceDayOf(Tunis(2027, 1, 10, 3, 59)));
        Assert.Equal(Day(2027, 1, 10), clock.ServiceDayOf(Tunis(2027, 1, 10, 4, 0)));
        Assert.Equal(Tunis(2027, 1, 10, 4, 0), clock.StartOf(Day(2027, 1, 10)));
    }

    [Fact]
    public void ServiceDay_StartOf_IsTheEndTimeOfThatDate()
    {
        Assert.Equal(Tunis(2027, 1, 10, 3, 0), ServiceDayClock.Default().StartOf(Day(2027, 1, 10)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(360)]
    public void ServiceDay_AcceptsEndTimesFrom0To6(int minutes)
    {
        var clock = new ServiceDayClock(TimeZoneInfo.Utc, TimeSpan.FromMinutes(minutes));

        Assert.Equal(TimeSpan.FromMinutes(minutes), clock.EndTime);
    }

    [Theory]
    [InlineData(-60)]
    [InlineData(361 * 60)]
    [InlineData(3 * 3600 + 30)]
    public void ServiceDay_RejectsEndTimesOutside0To6OrNotAWholeMinute(int seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ServiceDayClock(TimeZoneInfo.Utc, TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void ServiceDay_UnknownTimeZone_Throws()
    {
        Assert.Throws<TimeZoneNotFoundException>(() => ServiceDayClock.Create("Nowhere/Unknown", ServiceDayClock.DefaultEndTime));
    }

    [Fact]
    public void ServiceDay_EndTimeInASkippedHour_StartsAtTheFirstValidInstant()
    {
        // 28 mars 2027 : 2 h → 3 h. Une fin de journée à 2 h 30 n'existe pas ce jour-là.
        var clock = new ServiceDayClock(DaylightSavingZone(), TimeSpan.FromMinutes(150));
        var start = clock.StartOf(Day(2027, 3, 28));

        Assert.Equal(new DateTimeOffset(2027, 3, 28, 1, 0, 0, TimeSpan.Zero), start.ToUniversalTime());
        Assert.Equal(Day(2027, 3, 28), clock.ServiceDayOf(start));
        Assert.Equal(Day(2027, 3, 27), clock.ServiceDayOf(start.AddTicks(-1)));
    }

    [Fact]
    public void ServiceDay_EndTimeInARepeatedHour_UsesItsFirstOccurrenceAndNeverGoesBack()
    {
        // 31 octobre 2027 : 3 h → 2 h. Une fin de journée à 2 h 30 existe deux fois ; la seconde ne revient pas à la veille.
        var clock = new ServiceDayClock(DaylightSavingZone(), TimeSpan.FromMinutes(150));
        var start = clock.StartOf(Day(2027, 10, 31));

        Assert.Equal(new DateTimeOffset(2027, 10, 31, 0, 30, 0, TimeSpan.Zero), start.ToUniversalTime());
        Assert.Equal(Day(2027, 10, 30), clock.ServiceDayOf(start.AddTicks(-1)));
        // 01:00 UTC = 2 h 00 locale de la seconde occurrence, avant l'heure de fin : reste le 31.
        Assert.Equal(Day(2027, 10, 31), clock.ServiceDayOf(new DateTimeOffset(2027, 10, 31, 1, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void ServiceDay_SameTimeOnAnotherDay_IsTheSameElapsedTime_EvenAfterAClockChange()
    {
        var clock = ServiceDayClock.Default();
        Assert.Equal(Tunis(2027, 1, 3, 10, 18), clock.SameTimeOn(Day(2027, 1, 3), Tunis(2027, 1, 10, 10, 18)));
        // 1 h du matin appartient à la journée de la veille.
        Assert.Equal(Tunis(2027, 1, 3, 1, 0), clock.SameTimeOn(Day(2027, 1, 2), Tunis(2027, 1, 10, 1, 0)));

        // Changement d'heure le 28 mars 2027 : la durée écoulée compte, pas l'écart de sept fois 24 heures.
        var moving = new ServiceDayClock(DaylightSavingZone(), TimeSpan.FromMinutes(210));
        var now = moving.StartOf(Day(2027, 3, 28)).AddHours(4);
        Assert.Equal(moving.StartOf(Day(2027, 3, 21)).AddHours(4), moving.SameTimeOn(Day(2027, 3, 21), now));
    }

    [Fact]
    public void ServiceDay_IsMonotonicMinuteByMinuteAcrossClockChanges()
    {
        foreach (var endMinutes in new[] { 0, 90, 120, 150, 180, 360 })
        {
            var clock = new ServiceDayClock(DaylightSavingZone(), TimeSpan.FromMinutes(endMinutes));
            foreach (var from in new[] { new DateTimeOffset(2027, 3, 27, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 10, 30, 12, 0, 0, TimeSpan.Zero) })
            {
                var previous = clock.ServiceDayOf(from);
                for (var t = from; t < from.AddHours(48); t = t.AddMinutes(1))
                {
                    var day = clock.ServiceDayOf(t);
                    Assert.True(day == previous || day == previous.AddDays(1), $"end {endMinutes} min, {t:O}: {previous} → {day}");
                    Assert.True(clock.StartOf(day) <= t && t < clock.StartOf(day.AddDays(1)), $"end {endMinutes} min, {t:O} outside {day}");
                    previous = day;
                }
            }
        }
    }

    [Fact]
    public void ServiceDay_StartOfAndServiceDayOf_AreConsistentOnRandomDays()
    {
        var zones = new[] { ServiceDayClock.Default(), new ServiceDayClock(DaylightSavingZone(), TimeSpan.FromMinutes(150)) };
#pragma warning disable CA5394 // Tirage de test reproductible (graine fixe), sans usage cryptographique.
        var random = new Random(20261209);
        foreach (var clock in zones)
        {
            for (var i = 0; i < 2000; i++)
            {
                var day = new DateOnly(2026, 1, 1).AddDays(random.Next(0, 3650));
                var start = clock.StartOf(day);
                Assert.Equal(day, clock.ServiceDayOf(start));
                Assert.Equal(day.AddDays(-1), clock.ServiceDayOf(start.AddTicks(-1)));
                Assert.Equal(day, clock.ServiceDayOf(start.AddMinutes(random.Next(0, 23 * 60))));
            }
        }
#pragma warning restore CA5394
    }

    // ---- Calendrier ----

    [Fact]
    public void Holidays_SundayOrHoliday_UsesTheServiceDay()
    {
        var calendar = new HolidayCalendar([Day(2027, 4, 9)]);

        Assert.True(calendar.IsSundayOrHoliday(Day(2027, 1, 10)));   // dimanche
        Assert.False(calendar.IsSundayOrHoliday(Day(2027, 1, 11)));  // lundi
        Assert.True(calendar.IsSundayOrHoliday(Day(2027, 4, 9)));    // vendredi férié
        Assert.False(calendar.IsSundayOrHoliday(Day(2027, 4, 10)));  // samedi
        Assert.True(calendar.IsHoliday(Day(2027, 4, 9)));
        Assert.False(HolidayCalendar.Empty.IsHoliday(Day(2027, 4, 9)));
        Assert.Equal([Day(2027, 4, 9)], calendar.Holidays);
    }

    // ---- Modèle ----

    [Fact]
    public void Perimeter_Network_CoversEverything()
    {
        Assert.True(SubscriptionPerimeter.Network.WholeNetwork);
        Assert.True(SubscriptionPerimeter.Network.Covers("ANY", "ANY"));
    }

    [Fact]
    public void Perimeter_Lines_CoversOnlyTheirSectionsAndMergesDuplicates()
    {
        var perimeter = SubscriptionPerimeter.ForLines([new LineSections("L2", ["S1"]), new LineSections("L1", ["S2", "S1"]), new LineSections("L2", ["S3", "S1"])]);

        Assert.False(perimeter.WholeNetwork);
        Assert.Equal(["L1", "L2"], perimeter.Lines.Select(l => l.LineId));
        Assert.Equal(["S1", "S3"], perimeter.Lines[1].SectionIds);
        Assert.True(perimeter.Covers("L1", "S2"));
        Assert.True(perimeter.Covers("L2", "S3"));
        Assert.False(perimeter.Covers("L2", "S2"));
        Assert.False(perimeter.Covers("L3", "S1"));
    }

    [Fact]
    public void Perimeter_RejectsNoLineOrALineWithoutSection()
    {
        Assert.Throws<ArgumentException>(() => SubscriptionPerimeter.ForLines([]));
        Assert.Throws<ArgumentException>(() => new LineSections("L1", []));
        Assert.Throws<ArgumentException>(() => new LineSections("L1", [" "]));
    }

    [Fact]
    public void Contract_RejectsInvalidShapes()
    {
        var sale = new SaleReference("GUICHET-01", 1);
        var day = Day(2027, 1, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => new SubscriptionContract(-1, "P", day, day, SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, sale));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SubscriptionContract(4, "P", day, day, SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, sale));
        Assert.Throws<ArgumentException>(() => new SubscriptionContract(0, "P", day, day.AddDays(-1), SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, sale));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SubscriptionContract(0, "P", day, day, SubscriptionPerimeter.Network, (SubscriptionVariant)9, sale));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SaleReference("GUICHET-01", 0));
        Assert.Throws<ArgumentException>(() => new SaleReference(" ", 1));
    }

    [Fact]
    public void Contract_PeriodIsInclusiveAndTheVariantReadsTheCalendar()
    {
        var contract = new SubscriptionContract(0, "P", Day(2027, 1, 10), Day(2027, 1, 16), SubscriptionPerimeter.Network,
            SubscriptionVariant.SundaysAndHolidays, new SaleReference("GUICHET-01", 1));

        Assert.False(contract.IsInPeriod(Day(2027, 1, 9)));
        Assert.True(contract.IsInPeriod(Day(2027, 1, 10)));
        Assert.True(contract.IsInPeriod(Day(2027, 1, 16)));
        Assert.False(contract.IsInPeriod(Day(2027, 1, 17)));
        Assert.True(contract.CoversDay(Day(2027, 1, 10), HolidayCalendar.Empty));
        Assert.False(contract.CoversDay(Day(2027, 1, 11), HolidayCalendar.Empty));
        Assert.True(contract.CoversDay(Day(2027, 1, 11), new HolidayCalendar([Day(2027, 1, 11)])));
    }

    [Fact]
    public void Profile_IsValidThroughItsLastServiceDay_CivilNeverExpires()
    {
        var school = new CardProfile("SCOLAIRE", Day(2026, 6, 30));

        Assert.True(school.IsValidOn(Day(2026, 6, 30)));
        Assert.False(school.IsValidOn(Day(2026, 7, 1)));
        Assert.True(new CardProfile("CIVIL", null).IsValidOn(Day(2099, 1, 1)));
    }

    [Fact]
    public void CardImage_RejectsTooManyContractsDuplicateSlotsOrTooManyPassages()
    {
        var profile = new CardProfile("CIVIL", null);
        var day = Day(2027, 1, 10);
        SubscriptionContract Contract(int index) => new(index, "P", day, day, SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, new SaleReference("G", index + 1));
        var record = new SubscriptionPassageRecord(Tunis(2027, 1, 10, 8, 0), "L1", "S1", 0);

        Assert.Throws<ArgumentException>(() => new SubscriptionCardImage("04A1B2C3D4E5F6", day, profile, [Contract(0), Contract(0)], []));
        Assert.Throws<ArgumentException>(() => new SubscriptionCardImage("04A1B2C3D4E5F6", day, profile, [], [record, record, record, record]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SubscriptionPassageRecord(Tunis(2027, 1, 10, 8, 0), "L1", "S1", 4));
        var image = new SubscriptionCardImage("04a1b2c3d4e5f6", day, profile, [Contract(3), Contract(1)], [record]);
        Assert.Equal("04A1B2C3D4E5F6", image.CardUid);
        Assert.Equal([1, 3], image.Contracts.Select(c => c.Index));
    }

    // ---- Durée vendue et fin de profil ----

    [Fact]
    public void Durations_AreExactly7_30_182_365()
    {
        Assert.Equal([7, 30, 182, 365], SubscriptionDurations.All);
    }

    [Theory]
    [InlineData(7, 2027, 1, 16)]
    [InlineData(30, 2027, 2, 8)]
    [InlineData(182, 2027, 7, 10)]
    [InlineData(365, 2028, 1, 9)]
    public void Term_CoversNServiceDaysFromTheFirst(int duration, int year, int month, int day)
    {
        var term = SubscriptionTerm.Compute(Day(2027, 1, 10), Day(2027, 1, 10), duration, new CardProfile("CIVIL", null));

        Assert.True(term.IsAllowed);
        Assert.Equal(Day(2027, 1, 10), term.FirstServiceDay);
        Assert.Equal(Day(year, month, day), term.LastServiceDay);
        Assert.False(term.TruncatedByProfile);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(366)]
    public void Term_RefusesOtherDurations(int duration)
    {
        var term = SubscriptionTerm.Compute(Day(2027, 1, 10), Day(2027, 1, 10), duration, new CardProfile("CIVIL", null));

        Assert.False(term.IsAllowed);
        Assert.Equal(SubscriptionTermRefusals.DurationNotAllowed, term.Refusal);
        Assert.Null(term.LastServiceDay);
    }

    [Fact]
    public void Term_StartsOnTheSaleDayOrLaterNeverBefore()
    {
        var civil = new CardProfile("CIVIL", null);

        Assert.Equal(SubscriptionTermRefusals.StartBeforeSaleDay, SubscriptionTerm.Compute(Day(2027, 1, 10), Day(2027, 1, 9), 7, civil).Refusal);
        Assert.Equal(Day(2027, 2, 6), SubscriptionTerm.Compute(Day(2027, 1, 10), Day(2027, 1, 31), 7, civil).LastServiceDay);
    }

    [Fact]
    public void Term_NeverEndsAfterTheProfile_FullPriceWithTheRealEndShown()
    {
        // 30 jours achetés le 20 juin par un scolaire dont le profil finit le 30 juin.
        var school = new CardProfile("SCOLAIRE", Day(2026, 6, 30));

        var term = SubscriptionTerm.Compute(Day(2026, 6, 20), Day(2026, 6, 20), 30, school);

        Assert.True(term.IsAllowed);
        Assert.Equal(Day(2026, 6, 30), term.LastServiceDay);
        Assert.True(term.TruncatedByProfile);
    }

    [Fact]
    public void Term_EndingExactlyWithTheProfile_IsNotTruncated()
    {
        var school = new CardProfile("SCOLAIRE", Day(2026, 6, 30));

        var term = SubscriptionTerm.Compute(Day(2026, 6, 24), Day(2026, 6, 24), 7, school);

        Assert.Equal(Day(2026, 6, 30), term.LastServiceDay);
        Assert.False(term.TruncatedByProfile);
    }

    [Fact]
    public void Term_RefusesASaleWhenTheProfileHasExpiredAtTheStart()
    {
        var school = new CardProfile("SCOLAIRE", Day(2026, 6, 30));

        Assert.Equal(SubscriptionTermRefusals.ProfileExpiredAtStart, SubscriptionTerm.Compute(Day(2026, 7, 1), Day(2026, 7, 1), 7, school).Refusal);
        Assert.Equal(SubscriptionTermRefusals.ProfileExpiredAtStart, SubscriptionTerm.Compute(Day(2026, 6, 20), Day(2026, 7, 1), 7, school).Refusal);
        Assert.Equal(Day(2026, 6, 30), SubscriptionTerm.Compute(Day(2026, 6, 30), Day(2026, 6, 30), 7, school).LastServiceDay);
    }

    [Fact]
    public void Term_RefusalCodesAreFrozen()
    {
        Assert.Equal("DURATION_NOT_ALLOWED", SubscriptionTermRefusals.DurationNotAllowed);
        Assert.Equal("START_BEFORE_SALE_DAY", SubscriptionTermRefusals.StartBeforeSaleDay);
        Assert.Equal("PROFILE_EXPIRED_AT_START", SubscriptionTermRefusals.ProfileExpiredAtStart);
    }
}
