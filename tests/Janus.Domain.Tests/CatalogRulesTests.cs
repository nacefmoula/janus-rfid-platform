using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;

namespace Janus.Domain.Tests;

/// <summary>Profils et fin de profil, produits et périmètre, grilles de prix (lot 7.1b, ADR-010 §2.2, §2.5 et §2.7).</summary>
public class CatalogRulesTests
{
    private static readonly DateOnly Today = new(2027, 3, 1);

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    // ---------------------------------------------------------------- fin d'année et fin de profil

    [Theory]
    [InlineData("06-30", 6, 30)]
    [InlineData("07-31", 7, 31)]
    [InlineData("02-28", 2, 28)]
    [InlineData("12-31", 12, 31)]
    public void Cat01_EndOfYear_IsParsedAsMonthAndDay(string text, int month, int day) =>
        Assert.Equal(new EndOfYear(month, day), EndOfYear.Parse(text));

    [Theory]
    [InlineData("02-29")]
    [InlineData("04-31")]
    [InlineData("13-01")]
    [InlineData("6-30")]
    [InlineData("30/06")]
    [InlineData("")]
    [InlineData(null)]
    public void Cat02_AnEndOfYearThatDoesNotExistEveryYear_IsRefused(string? text) => Assert.Null(EndOfYear.Parse(text));

    [Theory]
    [InlineData(2027, 6, 29, 2027, 6, 30)] // la veille : fin le lendemain
    [InlineData(2027, 6, 30, 2028, 6, 30)] // le jour même : fin l'année suivante (strictement après)
    [InlineData(2027, 7, 1, 2028, 6, 30)]
    [InlineData(2027, 9, 15, 2028, 6, 30)]
    [InlineData(2028, 2, 29, 2028, 6, 30)] // attribution un 29 février
    public void Cat03_ASchoolProfile_EndsAtTheFirstEndOfYearStrictlyAfterTheAttribution(int y, int m, int d, int ey, int em, int ed) =>
        Assert.Equal(D(ey, em, ed), ProfileEndRule.EndOfYearAfter(D(y, m, d), new EndOfYear(6, 30)));

    [Fact]
    public void Cat04_AFreeProfile_EndsWithItsProof_AtMostTheDayBeforeTheFirstAnniversary()
    {
        Assert.Equal(D(2027, 5, 31), ProfileEndRule.FreeEnd(D(2027, 3, 1), D(2027, 5, 31)));
        Assert.Equal(D(2028, 2, 29), ProfileEndRule.FreeEnd(D(2027, 3, 1), D(2030, 1, 1)));
        Assert.Equal(D(2028, 2, 29), ProfileEndRule.FreeEnd(D(2027, 3, 1), D(2028, 2, 29)));
        // Attribution un 29 février : l'anniversaire est le 1er mars, fin au plus tard le 28 février suivant.
        Assert.Equal(D(2029, 2, 28), ProfileEndRule.FreeEnd(D(2028, 2, 29), D(2031, 1, 1)));
        // Attribution le 1er mars d'une année bissextile : fin au plus tard le 28 février suivant.
        Assert.Equal(D(2029, 2, 28), ProfileEndRule.FreeEnd(D(2028, 3, 1), D(2031, 1, 1)));
    }

    [Fact]
    public void Cat05_TheLastServiceDay_DependsOnTheNature()
    {
        Assert.Null(ProfileEndRule.LastServiceDay(ProfileNatures.Civil, Today, null, null));
        Assert.Equal(D(2027, 7, 31), ProfileEndRule.LastServiceDay(ProfileNatures.University, Today, new EndOfYear(7, 31), null));
        Assert.Equal(D(2027, 4, 30), ProfileEndRule.LastServiceDay(ProfileNatures.Free, Today, null, D(2027, 4, 30)));
        Assert.Throws<ArgumentException>(() => ProfileEndRule.LastServiceDay(ProfileNatures.School, Today, null, null));
        Assert.Throws<ArgumentException>(() => ProfileEndRule.LastServiceDay(ProfileNatures.Free, Today, null, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProfileEndRule.LastServiceDay("OTHER", Today, null, null));
    }

    [Fact]
    public void Cat06_TheProfileEnd_FeedsTheSubscriptionTruncation()
    {
        // Abonnement annuel vendu le 1er mars à un scolaire (fin d'année 30/06) : tronqué au 30 juin.
        var end = ProfileEndRule.LastServiceDay(ProfileNatures.School, Today, new EndOfYear(6, 30), null);
        var term = SubscriptionTerm.Compute(Today, Today, 365, new CardProfile("SCOLAIRE", end));
        Assert.True(term.TruncatedByProfile);
        Assert.Equal(D(2027, 6, 30), term.LastServiceDay);
    }

    // ---------------------------------------------------------------- versions de profil

    [Fact]
    public void Cat07_SchoolAndUniversityProfiles_NeedAnEndOfYear_OthersHaveNone()
    {
        var tomorrow = Today.AddDays(1);
        Assert.Equal(new EndOfYear(6, 30), ProfileRules.Validate(ProfileNatures.School, "Scolaire", null, "06-30", tomorrow, Today).Version!.EndOfYear);
        Assert.Equal("invalid_end_of_year", ProfileRules.Validate(ProfileNatures.School, "Scolaire", null, null, tomorrow, Today).Refusal!.Code);
        Assert.Equal("invalid_end_of_year", ProfileRules.Validate(ProfileNatures.University, "U", null, "02-29", tomorrow, Today).Refusal!.Code);
        Assert.Equal("invalid_end_of_year", ProfileRules.Validate(ProfileNatures.Free, "G", null, "06-30", tomorrow, Today).Refusal!.Code);
        Assert.Null(ProfileRules.Validate(ProfileNatures.Civil, "Civil", null, null, tomorrow, Today).Version!.EndOfYear);
    }

    [Fact]
    public void Cat08_AProfileVersion_TakesEffectAtTheEarliestTomorrow_WithAKnownStatus()
    {
        Assert.Equal("effective_from_too_early", ProfileRules.Validate(ProfileNatures.Civil, "Civil", null, null, Today, Today).Refusal!.Code);
        Assert.Equal("invalid_effective_from", ProfileRules.Validate(ProfileNatures.Civil, "Civil", null, null, null, Today).Refusal!.Code);
        Assert.Equal("invalid_status", ProfileRules.Validate(ProfileNatures.Civil, "Civil", "CLOSED", null, Today.AddDays(1), Today).Refusal!.Code);
        Assert.Equal("invalid_name", ProfileRules.Validate(ProfileNatures.Civil, "", null, null, Today.AddDays(1), Today).Refusal!.Code);
        Assert.Equal(ProfileStatuses.Inactive, ProfileRules.Validate(ProfileNatures.Civil, "Civil", "inactive", null, Today.AddDays(1), Today).Version!.Status);
        Assert.Equal(ProfileNatures.Free, ProfileNatures.Normalize(" free "));
        Assert.Null(ProfileNatures.Normalize("STUDENT"));
    }

    // ---------------------------------------------------------------- produits

    private static Dictionary<string, NetworkLineVersion> Lines()
    {
        static NetworkLineVersion Line(string status, params string[] sections)
        {
            var version = new NetworkLineVersion { Version = 1, Status = status, Name = "L", Reason = "r", CreatedBy = "T" };
            for (var i = 0; i < sections.Length; i++)
                version.Sections.Add(new NetworkSection { Position = i + 1, Code = sections[i], Name = sections[i] });
            return version;
        }
        return new Dictionary<string, NetworkLineVersion>
        {
            ["264"] = Line(LineStatuses.Active, "S01", "S02", "S03"),
            ["3"] = Line(LineStatuses.Active, "S01", "S02"),
            ["99"] = Line(LineStatuses.Inactive)
        };
    }

    [Fact]
    public void Cat09_AProductPerimeter_IsCheckedAgainstTheLatestPublishedLines()
    {
        var (product, refusal) = ProductRules.Validate("l264-30", "Ligne 264", 30, null, false,
            [new PerimeterLineDraft("264", ["s02", "S01", "S02"]), new PerimeterLineDraft("3", null)], Lines());
        Assert.Null(refusal);
        Assert.Equal("L264-30", product!.Code);
        Assert.Equal(ProductVariants.AllDays, product.Variant);
        Assert.Equal([("264", "S01"), ("264", "S02"), ("3", "S01"), ("3", "S02")], product.Sections);

        Assert.Equal("perimeter_line_not_found", ProductRules.Validate("P", "P", 30, null, false, [new PerimeterLineDraft("360", null)], Lines()).Refusal!.Code);
        Assert.Equal("perimeter_section_not_found", ProductRules.Validate("P", "P", 30, null, false, [new PerimeterLineDraft("264", ["S09"])], Lines()).Refusal!.Code);
        Assert.Equal("perimeter_line_inactive", ProductRules.Validate("P", "P", 30, null, false, [new PerimeterLineDraft("99", null)], Lines()).Refusal!.Code);
    }

    [Theory]
    [InlineData("P_1", 30, "ALL_DAYS", false, 1, "invalid_product_code")]
    [InlineData("P", 31, "ALL_DAYS", true, 0, "invalid_duration")]
    [InlineData("P", 30, "WEEKDAYS", true, 0, "invalid_variant")]
    [InlineData("P", 30, "ALL_DAYS", true, 1, "invalid_perimeter")]
    [InlineData("P", 30, "ALL_DAYS", false, 0, "invalid_perimeter")]
    public void Cat10_InvalidProducts_AreRefused(string code, int days, string variant, bool wholeNetwork, int lineCount, string expected)
    {
        var lines = Enumerable.Repeat(new PerimeterLineDraft("264", null), lineCount).ToList();
        Assert.Equal(expected, ProductRules.Validate(code, "Produit", days, variant, wholeNetwork, lines, Lines()).Refusal!.Code);
    }

    [Fact]
    public void Cat11_AWholeNetworkProduct_HasTheNetworkPerimeter_AndAProductMapsToTheSubscriptionModel()
    {
        var (network, _) = ProductRules.Validate("RESEAU-365", "Réseau", 365, "sundays_and_holidays", true, null, Lines());
        Assert.True(network!.WholeNetwork);
        Assert.Equal(SubscriptionVariant.SundaysAndHolidays, ProductVariants.ToSubscriptionVariant(network.Variant));

        var entity = new Product { Code = "L3", Name = "L3", Variant = ProductVariants.AllDays, Reason = "r", CreatedBy = "T" };
        entity.Sections.Add(new ProductSection { LineCode = "3", SectionCode = "S02" });
        entity.Sections.Add(new ProductSection { LineCode = "3", SectionCode = "S01" });
        var perimeter = entity.ToPerimeter();
        Assert.True(perimeter.Covers("3", "S01"));
        Assert.False(perimeter.Covers("264", "S01"));
    }

    // ---------------------------------------------------------------- grilles de prix

    private static readonly Dictionary<string, int> Products = new() { ["RESEAU-30"] = 1, ["L264-7"] = 2 };

    private static Dictionary<string, GridProfile> Profiles(string? schoolStatus = ProfileStatuses.Active) => new()
    {
        ["CIVIL"] = new GridProfile(10, ProfileNatures.Civil, ProfileStatuses.Active),
        ["SCOLAIRE"] = new GridProfile(11, ProfileNatures.School, schoolStatus),
        ["GRATUIT"] = new GridProfile(12, ProfileNatures.Free, ProfileStatuses.Active)
    };

    private static (ValidPriceGrid? Grid, NetworkRefusal? Refusal) Grid(DateOnly? effectiveFrom, int? fee, params PriceDraft[] prices) =>
        PriceGridRules.Validate(effectiveFrom, fee, prices, Today, Products, Profiles());

    [Fact]
    public void Cat12_AValidGrid_PricesEachPairOnce_WithFreeProfilesAtZero()
    {
        var (grid, refusal) = Grid(Today.AddDays(1), 5_000,
            new PriceDraft("reseau-30", "civil", 60_000), new PriceDraft("RESEAU-30", "GRATUIT", 0), new PriceDraft("L264-7", "SCOLAIRE", PriceGridRules.MaxAmountMillimes));
        Assert.Null(refusal);
        Assert.Equal(5_000, grid!.NewCardFeeMillimes);
        Assert.Equal([(1, 10, 60_000), (1, 12, 0), (2, 11, 1_000_000)], grid.Prices);
    }

    [Fact]
    public void Cat13_AFreeProfile_IsNeverCharged()
    {
        Assert.Equal("free_profile_price", Grid(Today.AddDays(1), 0, new PriceDraft("RESEAU-30", "GRATUIT", 1)).Refusal!.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_001)]
    [InlineData(null)]
    public void Cat14_APriceOutsideZeroToOneThousandDinars_IsRefused(int? price) =>
        Assert.Equal("invalid_price", Grid(Today.AddDays(1), 0, new PriceDraft("RESEAU-30", "CIVIL", price)).Refusal!.Code);

    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_001)]
    [InlineData(null)]
    public void Cat15_ACardFeeOutsideZeroToOneThousandDinars_IsRefused(int? fee) =>
        Assert.Equal("invalid_card_fee", Grid(Today.AddDays(1), fee, new PriceDraft("RESEAU-30", "CIVIL", 1)).Refusal!.Code);

    [Fact]
    public void Cat16_AGrid_NeverAppliesToAStartedDay_AndReferencesKnownActiveItems()
    {
        Assert.Equal("effective_from_too_early", Grid(Today, 0, new PriceDraft("RESEAU-30", "CIVIL", 1)).Refusal!.Code);
        Assert.Equal("effective_from_too_early", Grid(Today.AddDays(-10), 0, new PriceDraft("RESEAU-30", "CIVIL", 1)).Refusal!.Code);
        Assert.Equal("invalid_effective_from", Grid(null, 0, new PriceDraft("RESEAU-30", "CIVIL", 1)).Refusal!.Code);
        Assert.Equal("invalid_prices", Grid(Today.AddDays(1), 0).Refusal!.Code);
        Assert.Equal("product_not_found", Grid(Today.AddDays(1), 0, new PriceDraft("L999", "CIVIL", 1)).Refusal!.Code);
        Assert.Equal("profile_not_found", Grid(Today.AddDays(1), 0, new PriceDraft("RESEAU-30", "ETUDIANT", 1)).Refusal!.Code);
        Assert.Equal("duplicate_price", Grid(Today.AddDays(1), 0, new PriceDraft("RESEAU-30", "CIVIL", 1), new PriceDraft("reseau-30", "civil", 2)).Refusal!.Code);

        foreach (var status in new[] { ProfileStatuses.Inactive, null })
        {
            var refusal = PriceGridRules.Validate(Today.AddDays(1), 0, [new PriceDraft("L264-7", "SCOLAIRE", 1)], Today, Products, Profiles(status)).Refusal;
            Assert.Equal("profile_not_active", refusal!.Code);
        }
    }

    [Fact]
    public void Cat17_TheGridInEffect_IsTheLatestPublishedAmongThoseStarted()
    {
        var v1 = new PriceGrid { Version = 1, EffectiveFrom = D(2027, 1, 1), Reason = "r", CreatedBy = "T" };
        var v2 = new PriceGrid { Version = 2, EffectiveFrom = D(2027, 9, 1), Reason = "r", CreatedBy = "T" };
        var v3 = new PriceGrid { Version = 3, EffectiveFrom = D(2027, 8, 1), Reason = "r", CreatedBy = "T" }; // remplace v2 planifiée
        PriceGrid[] grids = [v1, v2, v3];

        Assert.Null(VersionSchedule.InEffect(grids, D(2026, 12, 31)));
        Assert.Same(v1, VersionSchedule.InEffect(grids, D(2027, 7, 31)));
        Assert.Same(v3, VersionSchedule.InEffect(grids, D(2027, 8, 1)));
        Assert.Same(v3, VersionSchedule.InEffect(grids, D(2027, 12, 1)));
    }
}
