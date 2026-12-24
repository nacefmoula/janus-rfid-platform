using Janus.Domain.Network;

namespace Janus.Domain.Tests;

/// <summary>Référentiel du réseau : codes, versions de ligne datées, section par défaut, calendrier des fériés (lot 7.1a).</summary>
public class NetworkReferentialTests
{
    private static readonly DateOnly Today = new(2027, 3, 1);

    private static DateOnly Day(int month, int day) => new(2027, month, day);

    private static List<SectionDraft> Sections(params string[] codes) => codes.Select(c => new SectionDraft(c, "Arrêt " + c)).ToList();

    private static NetworkLineVersion Version(int number, DateOnly effectiveFrom, params string[] sectionCodes)
    {
        var version = new NetworkLineVersion
        {
            Version = number,
            EffectiveFrom = effectiveFrom,
            Status = sectionCodes.Length == 0 ? LineStatuses.Inactive : LineStatuses.Active,
            Name = "Ligne",
            Reason = "test",
            CreatedBy = "TEST"
        };
        for (var i = 0; i < sectionCodes.Length; i++)
            version.Sections.Add(new NetworkSection { Position = i + 1, Code = sectionCodes[i], Name = sectionCodes[i] });
        return version;
    }

    // ---------------------------------------------------------------- codes et noms

    [Theory]
    [InlineData("3")]
    [InlineData("264")]
    [InlineData("S01")]
    [InlineData("L-12")]
    [InlineData("ABCDEFGHIJKLMNOP")]
    public void Net01_ValidCodes(string code) => Assert.True(NetworkCodes.IsValid(code));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("s01")]
    [InlineData("-A")]
    [InlineData("A_B")]
    [InlineData("A B")]
    [InlineData("ABCDEFGHIJKLMNOPQ")]
    public void Net02_InvalidCodes(string? code) => Assert.False(NetworkCodes.IsValid(code));

    [Fact]
    public void Net03_CodesAreNormalized_AndNamesRefuseControlCharactersAndExcessLength()
    {
        Assert.Equal("S01", NetworkCodes.Normalize("  s01 "));
        Assert.Null(NetworkCodes.Normalize("   "));
        Assert.Equal("Gare Kairouan", NetworkCodes.NormalizeName("  Gare Kairouan "));
        Assert.Null(NetworkCodes.NormalizeName("Gare\nKairouan"));
        Assert.Null(NetworkCodes.NormalizeName(new string('x', JanusSchemaLimits.NetworkNameMaxLength + 1)));
        Assert.NotNull(NetworkCodes.NormalizeName(new string('x', JanusSchemaLimits.NetworkNameMaxLength)));
    }

    // ---------------------------------------------------------------- validation d'une version

    [Fact]
    public void Net04_AnActiveVersion_KeepsTheSectionOrder_AndNormalizesCodes()
    {
        var (version, refusal) = LineVersionRules.Validate(" Kairouan - Monastir ", null, Today.AddDays(1), Sections("s02", "S01", "S03"), Today);

        Assert.Null(refusal);
        Assert.Equal(LineStatuses.Active, version!.Status);
        Assert.Equal("Kairouan - Monastir", version.Name);
        Assert.Equal(["S02", "S01", "S03"], version.Sections.Select(s => s.Code));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-400)]
    public void Net05_AVersionCannotTakeEffectTodayOrInThePast(int offset)
    {
        var (_, refusal) = LineVersionRules.Validate("Ligne", null, Today.AddDays(offset), Sections("S01"), Today);
        Assert.Equal("effective_from_too_early", refusal!.Code);
    }

    [Fact]
    public void Net06_TheEarliestEffectiveDay_IsTheNextServiceDay() =>
        Assert.Null(LineVersionRules.Validate("Ligne", null, Today.AddDays(1), Sections("S01"), Today).Refusal);

    [Theory]
    [InlineData("ACTIVE", 0, "invalid_sections")]
    [InlineData("ACTIVE", LineVersionRules.MaxSectionsPerLine + 1, "invalid_sections")]
    [InlineData("INACTIVE", 1, "invalid_sections")]
    [InlineData("CLOSED", 1, "invalid_status")]
    public void Net07_SectionCountMustMatchTheStatus(string status, int count, string expected)
    {
        var codes = Enumerable.Range(1, count).Select(i => "S" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(expected, LineVersionRules.Validate("Ligne", status, Today.AddDays(1), Sections(codes), Today).Refusal!.Code);
    }

    [Fact]
    public void Net08_AnInactiveVersion_HasNoSection()
    {
        var (version, refusal) = LineVersionRules.Validate("Ligne", "inactive", Today.AddDays(1), null, Today);
        Assert.Null(refusal);
        Assert.Equal(LineStatuses.Inactive, version!.Status);
        Assert.Empty(version.Sections);
    }

    [Theory]
    [InlineData("S01", "s01", "duplicate_section_code")]
    [InlineData("S01", "S_2", "invalid_section_code")]
    [InlineData("S01", "", "invalid_section_code")]
    public void Net09_SectionCodesAreValidAndUniqueInTheLine(string first, string second, string expected) =>
        Assert.Equal(expected, LineVersionRules.Validate("Ligne", null, Today.AddDays(1), Sections(first, second), Today).Refusal!.Code);

    [Fact]
    public void Net10_MissingNameSectionNameOrEffectiveDay_AreRefused()
    {
        Assert.Equal("invalid_name", LineVersionRules.Validate(" ", null, Today.AddDays(1), Sections("S01"), Today).Refusal!.Code);
        Assert.Equal("invalid_effective_from", LineVersionRules.Validate("Ligne", null, null, Sections("S01"), Today).Refusal!.Code);
        Assert.Equal("invalid_section_name",
            LineVersionRules.Validate("Ligne", null, Today.AddDays(1), [new SectionDraft("S01", "\t")], Today).Refusal!.Code);
    }

    // ---------------------------------------------------------------- version en vigueur

    [Fact]
    public void Net11_TheVersionInEffect_IsTheLatestPublishedAmongThoseAlreadyStarted()
    {
        var v1 = Version(1, Day(1, 1), "S01");
        var v2 = Version(2, Day(3, 10), "S01", "S02");
        var versions = new[] { v1, v2 };

        Assert.Null(LineVersionRules.InEffect(versions, Day(12, 31).AddYears(-1)));
        Assert.Same(v1, LineVersionRules.InEffect(versions, Day(3, 9)));
        Assert.Same(v2, LineVersionRules.InEffect(versions, Day(3, 10)));
        Assert.Same(v2, LineVersionRules.InEffect(versions, Day(6, 1)));
    }

    [Fact]
    public void Net12_ALaterPublication_ReplacesAPlannedVersion_FromItsOwnEffectiveDay()
    {
        var v1 = Version(1, Day(1, 1), "S01");
        var v2 = Version(2, Day(3, 10), "S01", "S02");
        var v3 = Version(3, Day(3, 5), "S01", "S03"); // correction publiée avant l'entrée en vigueur de v2
        var versions = new[] { v1, v2, v3 };

        Assert.Same(v1, LineVersionRules.InEffect(versions, Day(3, 4)));
        Assert.Same(v3, LineVersionRules.InEffect(versions, Day(3, 5)));
        Assert.Same(v3, LineVersionRules.InEffect(versions, Day(3, 12)));
    }

    [Fact]
    public void Net13_NoValidPublication_ChangesAServiceDayThatHasStarted()
    {
        var history = new List<NetworkLineVersion> { Version(1, Day(1, 1), "S01"), Version(2, Day(2, 20), "S01", "S02") };
        var past = new[] { Day(1, 1), Day(2, 19), Day(2, 20), Today };
        var before = past.Select(d => LineVersionRules.InEffect(history, d)).ToList();

        // Toute journée d'effet acceptée par la règle de publication est postérieure à aujourd'hui.
        foreach (var offset in new[] { -30, -1, 0, 1, 2 })
        {
            var day = Today.AddDays(offset);
            if (LineVersionRules.Validate("Ligne", null, day, Sections("S09"), Today).Refusal is null)
                history.Add(Version(history.Count + 1, day, "S09"));
        }

        Assert.Equal(before, past.Select(d => LineVersionRules.InEffect(history, d)));
        Assert.Equal(4, history.Count);
    }

    [Fact]
    public void Net14_TheDefaultSection_IsTheFirstOfTheLine()
    {
        var version = Version(1, Day(1, 1), "S07", "S02", "S05");
        Assert.Equal("S07", LineVersionRules.DefaultSection(version)!.Code);
        Assert.Null(LineVersionRules.DefaultSection(Version(2, Day(1, 2))));
    }

    // ---------------------------------------------------------------- jours fériés

    private static long _eventId;

    [Theory]
    [InlineData(" باردو ", "باردو")]
    [InlineData("المروج 4", "المروج 4")]
    [InlineData("Bardo", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("باردو\u202E", null)]
    [InlineData("با\u200Fردو", null)]
    public void AnArabicName_HasArabicLetters_AndNothingInvisible(string? typed, string? kept) =>
        Assert.Equal(kept, ArabicNameRules.Normalize(typed));

    [Fact]
    public void ArabicNames_TheLastOneWins_AndAnEmptyOneRemoves()
    {
        ArabicName Named(long id, string name, string? arabic) => new() { Id = id, Name = name, Arabic = arabic, CreatedBy = "x" };
        var names = ArabicNameRules.Current([Named(3, "Bardo", "باردو"), Named(1, "Bardo", "خطأ"), Named(2, "Le Bac", "الباك"), Named(4, "Le Bac", null)]);
        Assert.Equal([KeyValuePair.Create("Bardo", "باردو")], names);
    }

    private static PublicHolidayEvent Event(DateOnly day, string action, string name = "Fête") => new()
    {
        Id = ++_eventId,
        Day = day,
        Action = action,
        Name = name,
        Reason = "test",
        CreatedBy = "TEST"
    };

    [Fact]
    public void Hol01_TheCalendar_IsTheLastEventOfEachDay()
    {
        var events = new[]
        {
            Event(Day(3, 20), HolidayActions.Added, "Fête de l'Indépendance"),
            Event(Day(3, 9), HolidayActions.Added, "Aïd el-Fitr (annoncé)"),
            Event(Day(3, 9), HolidayActions.Removed, "Aïd el-Fitr (annoncé)"),
            Event(Day(3, 10), HolidayActions.Added, "Aïd el-Fitr"),
            Event(Day(5, 1), HolidayActions.Added),
            Event(Day(5, 1), HolidayActions.Removed),
            Event(Day(5, 1), HolidayActions.Added, "Fête du Travail")
        };

        var current = HolidaySchedule.Current(events);
        Assert.Equal([Day(3, 10), Day(3, 20), Day(5, 1)], current.Keys.Order());
        Assert.Equal("Fête du Travail", current[Day(5, 1)]);

        var calendar = HolidaySchedule.ToCalendar(events);
        Assert.True(calendar.IsHoliday(Day(3, 10)));
        Assert.False(calendar.IsHoliday(Day(3, 9)));
        Assert.True(calendar.IsSundayOrHoliday(Day(3, 7))); // dimanche
    }

    [Fact]
    public void Hol02_ALunarHoliday_CanBeAddedMovedOrRemoved_UntilTheEve_ButNotOnTheDay()
    {
        var announced = Day(3, 9);
        var confirmed = Day(3, 10);
        var current = new Dictionary<DateOnly, string> { [announced] = "Aïd el-Fitr" };

        // Veille de la date annoncée : le déplacement vers la date confirmée est accepté.
        Assert.Null(HolidaySchedule.CheckMove(announced, confirmed, announced.AddDays(-1), current));
        // Veille : le retrait est accepté ; l'ajout d'un jour férié pour demain aussi.
        Assert.Null(HolidaySchedule.CheckRemove(announced, announced.AddDays(-1), current));
        Assert.Null(HolidaySchedule.CheckAdd(confirmed, confirmed.AddDays(-1), current));

        // Le jour même et après : plus aucun changement.
        Assert.Equal("holiday_change_too_late", HolidaySchedule.CheckMove(announced, confirmed, announced, current)!.Code);
        Assert.Equal("holiday_change_too_late", HolidaySchedule.CheckRemove(announced, announced, current)!.Code);
        Assert.Equal("holiday_change_too_late", HolidaySchedule.CheckAdd(confirmed, confirmed, current)!.Code);
        Assert.Equal("holiday_change_too_late", HolidaySchedule.CheckAdd(confirmed, confirmed.AddDays(3), current)!.Code);
    }

    [Fact]
    public void Hol03_AMoveCannotLandOnTodayOrOnAnotherHoliday_NorStartFromAnOrdinaryDay()
    {
        var current = new Dictionary<DateOnly, string> { [Day(3, 9)] = "Aïd el-Fitr", [Day(3, 20)] = "Indépendance" };

        Assert.Equal("holiday_change_too_late", HolidaySchedule.CheckMove(Day(3, 9), Today, Today, current)!.Code);
        Assert.Equal("holiday_exists", HolidaySchedule.CheckMove(Day(3, 9), Day(3, 20), Today, current)!.Code);
        Assert.Equal("holiday_not_found", HolidaySchedule.CheckMove(Day(3, 11), Day(3, 12), Today, current)!.Code);
        Assert.Equal("invalid_move", HolidaySchedule.CheckMove(Day(3, 9), Day(3, 9), Today, current)!.Code);
    }

    [Fact]
    public void Hol04_AddingAnExistingHoliday_OrRemovingAnOrdinaryDay_IsRefused()
    {
        var current = new Dictionary<DateOnly, string> { [Day(3, 20)] = "Indépendance" };
        Assert.Equal("holiday_exists", HolidaySchedule.CheckAdd(Day(3, 20), Today, current)!.Code);
        Assert.Equal("holiday_not_found", HolidaySchedule.CheckRemove(Day(3, 21), Today, current)!.Code);
    }

    [Fact]
    public void Hol05_TheChangeWindow_OpensOnTheNextServiceDay()
    {
        Assert.False(ReferentialChangeWindow.IsOpen(Today.AddDays(-1), Today));
        Assert.False(ReferentialChangeWindow.IsOpen(Today, Today));
        Assert.True(ReferentialChangeWindow.IsOpen(Today.AddDays(1), Today));
    }
}
