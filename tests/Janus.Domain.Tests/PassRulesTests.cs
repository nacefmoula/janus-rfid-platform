using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;

namespace Janus.Domain.Tests;

/// <summary>
/// Titre numérique (ADR-017). Le fichier <c>tests/data/pass-cases.json</c> est lu aussi par les tests de l'application du contrôleur :
/// les deux écritures de la même règle répondent pareil, ou un des deux tests échoue.
/// </summary>
public sealed class PassRulesTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Friday = new(2026, 12, 25);
    private readonly ECDsa _server = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ECDsa _phone = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose()
    {
        _server.Dispose();
        _phone.Dispose();
    }

    private PassTicket Ticket() => new()
    {
        OrganizationCode = "DEMO", CredentialCode = PassTicketFormat.NewCredentialCode(), PassId = 42, Kind = PassKinds.Mobile, ProfileNature = ProfileNatures.Civil,
        Variant = ProductVariants.AllDays, FirstServiceDay = Friday.AddDays(-3), LastServiceDay = Friday.AddDays(3), ExpiresAt = Now.AddHours(48), DisplayName = "Sami T.",
        BirthYear = 1996, Perimeter = PassPerimeter.WholeNetwork, DeviceKey = PassKeys.ExportPoint(_phone)
    };

    private PassInspectionMaterial Material(IEnumerable<string>? blocked = null, params DateOnly[] holidays) =>
        new("DEMO", [PassKeys.ExportPoint(_server)], (blocked ?? []).ToHashSet(), new HolidayCalendar(holidays), ServiceDayClock.Default());

    private string Check(PassTicket ticket, DateTimeOffset? at = null, DateTimeOffset? shown = null, PassInspectionMaterial? material = null, string line = "4", string section = "BARDO")
    {
        var signed = PassTicketFormat.Sign(ticket, _server);
        var now = at ?? Now;
        return PassInspection.Decide(ticket.Kind == PassKinds.Paper ? signed : PassInspection.Present(signed, shown ?? now, _phone), material ?? Material(), line, section, now).Reason;
    }

    [Fact]
    public void Pass01_AGoodCode_IsAccepted_AndFitsInAReadableQr()
    {
        var code = PassInspection.Present(PassTicketFormat.Sign(Ticket(), _server), Now, _phone);
        var result = PassInspection.Decide(code, Material(), "4", "BARDO", Now);
        Assert.True(result.Accepted);
        Assert.Equal(Ticket() with { CredentialCode = result.Ticket!.CredentialCode }, result.Ticket);
        // QR version 17 en correction M : 504 octets. Au-delà, un téléphone modeste peine à lire un autre téléphone.
        Assert.InRange(code.Length, 300, 504);
    }

    [Theory]
    [InlineData(-46, PassReasons.Stale)]
    [InlineData(-45, PassReasons.Valid)]
    [InlineData(45, PassReasons.Valid)]
    [InlineData(46, PassReasons.Stale)]
    public void Pass02_ACodeLivesFortyFiveSeconds(int seconds, string expected) => Assert.Equal(expected, Check(Ticket(), shown: Now.AddSeconds(seconds)));

    [Fact]
    public void Pass03_NothingCanBeChanged_InASignedCode()
    {
        var code = PassInspection.Present(PassTicketFormat.Sign(Ticket(), _server), Now, _phone);
        for (var i = 0; i < code.Length; i++)
        {
            var changed = code[..i] + (code[i] == 'A' ? 'B' : 'A') + code[(i + 1)..];
            var result = PassInspection.Decide(changed, Material(), "4", "BARDO", Now);
            Assert.False(result.Accepted, $"{i}: {result.Reason}");
            if (result.Reason is PassReasons.Forged or PassReasons.Unreadable)
                Assert.Null(result.Ticket);
        }
    }

    [Fact]
    public void Pass04_TheReasons_FollowTheOrderOfTheDecision()
    {
        var ticket = Ticket();
        Assert.Equal(PassReasons.OtherOrganization, Check(ticket with { OrganizationCode = "AUTRE" }));
        Assert.Equal(PassReasons.Blocked, Check(ticket, material: Material([ticket.CredentialCode])));
        Assert.Equal(PassReasons.CredentialExpired, Check(ticket with { ExpiresAt = Now }));
        Assert.Equal(PassReasons.NotStarted, Check(ticket with { FirstServiceDay = Friday.AddDays(1) }));
        Assert.Equal(PassReasons.Expired, Check(ticket with { LastServiceDay = Friday.AddDays(-1) }));
        Assert.Equal(PassReasons.PlaceNotCovered, Check(ticket with { Perimeter = "3:A,B;5:BARDO" }));
        Assert.Equal(PassReasons.Valid, Check(ticket with { Perimeter = "3:A,B;4:BARCELONE,BARDO" }));
        // La nuit appartient à la journée de service de la veille : 2 h du matin, le lendemain du dernier jour.
        Assert.Equal(PassReasons.Valid, Check(ticket with { LastServiceDay = Friday }, at: new DateTimeOffset(2026, 12, 26, 1, 0, 0, TimeSpan.Zero)));
        Assert.Equal(PassReasons.Expired, Check(ticket with { LastServiceDay = Friday }, at: new DateTimeOffset(2026, 12, 26, 2, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Pass05_SundaysAndHolidays_FollowTheCalendar()
    {
        var ticket = Ticket() with { Variant = ProductVariants.SundaysAndHolidays };
        Assert.Equal(PassReasons.DayNotCovered, Check(ticket));
        Assert.Equal(PassReasons.Valid, Check(ticket, material: Material(null, Friday)));
        Assert.Equal(PassReasons.Valid, Check(ticket, at: Now.AddDays(2).AddHours(-1)));
    }

    [Fact]
    public void Pass06_PaperHasNoClock_AndAPhoneCannotPretendToBePaper()
    {
        var paper = Ticket() with { Kind = PassKinds.Paper, DeviceKey = "" };
        Assert.Equal(PassReasons.Valid, Check(paper));
        var phone = PassTicketFormat.Sign(Ticket(), _server);
        Assert.Equal(PassReasons.WrongDevice, PassInspection.Decide(phone, Material(), "4", "BARDO", Now).Reason);
        Assert.Equal(PassReasons.WrongDevice, PassInspection.Decide(PassInspection.Present(phone, Now, _server), Material(), "4", "BARDO", Now).Reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("JP1")]
    [InlineData("JV1|DEMO|BUS-1")]
    [InlineData("https://example.com/?a=JP1|DEMO")]
    public void Pass07_AnythingElse_IsUnreadable(string? code) => Assert.Equal(PassReasons.Unreadable, PassInspection.Decide(code, Material(), "4", "BARDO", Now).Reason);

    [Fact]
    public void Pass08_TheNameShown_IsShort_AndHidesTheFamilyName()
    {
        Assert.Equal("Amira T.", PassTicketFormat.DisplayNameOf(new HolderIdentity("Trabelsi", "Amira", Friday)));
        var name = PassTicketFormat.DisplayNameOf(new HolderIdentity("Ben Ali", new string('a', 64), Friday));
        Assert.InRange(name.Length, 1, PassTicketFormat.DisplayNameMaxLength);
    }

    [Fact]
    public void Pass09_ThePhoneChangesThreeTimes_InThirtyDays()
    {
        DateTimeOffset[] Changes(int count, int daysAgo) => [Now.AddDays(-200), .. Enumerable.Range(0, count).Select(i => Now.AddDays(-daysAgo).AddMinutes(i))];
        Assert.True(PassCredentialRules.CanChangeDevice(Changes(0, 0), Now));
        Assert.True(PassCredentialRules.CanChangeDevice(Changes(2, 5), Now));
        Assert.False(PassCredentialRules.CanChangeDevice(Changes(3, 5), Now));
        Assert.True(PassCredentialRules.CanChangeDevice(Changes(3, 31), Now));
    }

    [Fact]
    public void Pass10_ThePerimeterTooLongForACode_IsSoldAtTheCounterOnly()
    {
        var small = SubscriptionPerimeter.ForLines([new LineSections("4", ["BARDO", "BARCELONE"])]);
        Assert.Equal("4:BARCELONE,BARDO", PassPerimeter.Write(small));
        Assert.Null(PassPerimeter.Write(SubscriptionPerimeter.ForLines(Enumerable.Range(1, 40).Select(i => new LineSections($"L{i}", ["SECTION-1"])))));
    }

    [Theory]
    [InlineData(-600, false)]
    [InlineData(-601, true)]
    [InlineData(600, false)]
    [InlineData(601, true)]
    public void Pass12_ASecondBoarding_WaitsTenMinutes_OnBothSidesOfTheClock(int seconds, bool accepted)
    {
        var code = PassInspection.Present(PassTicketFormat.Sign(Ticket(), _server), Now, _phone);
        var earlier = Now.AddSeconds(seconds);
        var result = PassPassageRules.Decide(code, Material(), "4", "BARDO", Now, (pass, from, to) => pass == 42 && earlier >= from && earlier <= to);
        Assert.Equal((accepted, accepted ? PassReasons.Valid : PassPassageReasons.AlreadyUsed), (result.Accepted, result.Reason));
    }

    [Fact]
    public void Pass13_ARefusal_KeepsItsOwnReason_WithoutLookingForAnEarlierBoarding()
    {
        var blocked = Ticket();
        var code = PassInspection.Present(PassTicketFormat.Sign(blocked, _server), Now, _phone);
        Assert.Equal(PassReasons.Blocked, PassPassageRules.Decide(code, Material([blocked.CredentialCode]), "4", "BARDO", Now, (_, _, _) => throw new InvalidOperationException("not asked")).Reason);
    }

    [Fact]
    public void Pass11_TheSharedCases_GiveTheExpectedAnswers()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "pass-cases.json")));
        var root = file.RootElement;
        var material = new PassInspectionMaterial(root.GetProperty("organizationCode").GetString()!, [root.GetProperty("serverKey").GetString()!],
            root.GetProperty("blocked").EnumerateArray().Select(b => b.GetString()!).ToHashSet(),
            new HolidayCalendar(root.GetProperty("holidays").EnumerateArray().Select(d => DateOnly.Parse(d.GetString()!, CultureInfo.InvariantCulture))), ServiceDayClock.Default());
        var cases = root.GetProperty("cases").EnumerateArray().ToList();
        Assert.All(cases, c => Assert.Equal(c.GetProperty("reason").GetString(),
            PassInspection.Decide(c.GetProperty("code").GetString(), material, c.GetProperty("line").GetString()!, c.GetProperty("section").GetString()!, c.GetProperty("at").GetDateTimeOffset()).Reason));
        // Chaque réponse possible a au moins un exemple.
        Assert.Empty(PassReasons.All.Except(cases.Select(c => c.GetProperty("reason").GetString()!)));
    }
}
