using System.Text.Json;
using Janus.Api.Features.Demo;
using Janus.Domain.Accounts;
using Janus.Domain.EdgeSync;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.OnlineSales;
using Janus.Domain.Passes;
using Janus.Domain.Validations;
using Microsoft.EntityFrameworkCore;
using static Janus.Api.Tests.DemoOrganization;

namespace Janus.Api.Tests;

/// <summary>Trajets comptés par l'autocollant du bus (ADR-021) : en direct, en fréquentation et dans la part des lignes. Une société par test.</summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class DigitalJourneyTests : IAsyncLifetime
{
    private const string Manager = AccountRoles.Manager;
    private readonly DemoOrganization _demo = new() { WithActivity = false };

    public Task InitializeAsync() => _demo.InitializeAsync();

    public Task DisposeAsync() => _demo.DisposeAsync();

    private async Task<JsonElement> GetAsync(string path, string role = Manager) => await ReadAsync(await (await _demo.AsAsync(role)).GetAsync(_demo.Base + path));

    private static string Text(JsonElement json, string name) => json.GetProperty(name).GetString()!;

    private static int Number(JsonElement json, string name) => json.GetProperty(name).GetInt32();

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<DigitalPass> PassAsync(DateOnly? first = null, int amount = 60_000, DateTimeOffset? blockedAt = null, string variant = "ALL_DAYS")
    {
        await using var db = _demo.Factory.CreateDbContext();
        var from = first ?? Today.AddDays(-10);
        var holder = new Holder { OrganizationId = _demo.Id, RequestId = Guid.NewGuid(), LastName = "Essai", FirstName = "Trajet", BirthDate = new DateOnly(1990, 1, 1), IdentityRevision = 1, CreatedBy = "TEST", CreatedAt = Now };
        db.Holders.Add(holder);
        await db.SaveChangesAsync();
        var application = new SubscriptionApplication
        {
            OrganizationId = _demo.Id, HolderId = holder.Id, RequestId = Guid.NewGuid(), ProductId = await db.Products.Where(p => p.OrganizationId == _demo.Id && p.Code == "RESEAU-30").Select(p => p.Id).SingleAsync(),
            ProfileId = await db.Profiles.Where(p => p.OrganizationId == _demo.Id && p.Code == "CIVIL").Select(p => p.Id).SingleAsync(), RequestedFirstDay = from, Status = ApplicationStatuses.Issued,
            PriceMillimes = amount, GridVersion = 1, CreatedAt = Now
        };
        db.SubscriptionApplications.Add(application);
        await db.SaveChangesAsync();
        var pass = new DigitalPass
        {
            OrganizationId = _demo.Id, HolderId = holder.Id, ApplicationId = application.Id, ProductCode = "RESEAU-30", ProfileCode = "CIVIL", ProfileNature = "CIVIL", Variant = variant, Perimeter = "*",
            FirstServiceDay = from, LastServiceDay = from.AddDays(29), AmountMillimes = amount, GridVersion = 1, SoldOn = from, CreatedAt = Now,
            BlockedAt = blockedAt, BlockedBy = blockedAt is null ? null : "TEST", BlockReason = blockedAt is null ? null : "Perdu"
        };
        db.DigitalPasses.Add(pass);
        await db.SaveChangesAsync();
        return pass;
    }

    private async Task<Vehicle> BusAsync(string? line)
    {
        await using var db = _demo.Factory.CreateDbContext();
        var bus = new Vehicle { OrganizationId = _demo.Id, Code = "B-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), LineCode = line, CreatedAt = Now, CreatedBy = "TEST" };
        db.Vehicles.Add(bus);
        await db.SaveChangesAsync();
        return bus;
    }

    private async Task BoardAsync(DigitalPass pass, Vehicle bus, params DateTimeOffset[] times)
    {
        await using var db = _demo.Factory.CreateDbContext();
        db.Boardings.AddRange(times.Select(at => new Boarding
        {
            OrganizationId = _demo.Id, PassId = pass.Id, RequestId = Guid.NewGuid(), VehicleId = bus.Id, LineCode = bus.LineCode, BoardedAt = at, ServiceDay = Clock.ServiceDayOf(at), ReceivedAt = at
        }));
        await db.SaveChangesAsync();
    }

    /// <summary>Passages acceptés d'une borne.</summary>
    private async Task TapAsync(string line, int count, DateTimeOffset at)
    {
        await using var db = _demo.Factory.CreateDbContext();
        var terminal = "T-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        for (var i = 0; i < count; i++)
        {
            var validation = new ValidationEvent
            {
                OrganizationId = _demo.Id, TerminalId = terminal, EventId = Guid.NewGuid(), CardUid = $"04AA{i:0000}", PayloadHash = new string('A', 64), EventType = EdgeContractCodes.EventType,
                Decision = ValidationDecision.Accepted, Reason = "SUBSCRIPTION_VALID", OccurredAt = at, ReceivedAt = at
            };
            db.Validations.Add(validation);
            await db.SaveChangesAsync();
            db.EdgePassages.Add(new EdgePassage
            {
                FormatVersion = 2, OrganizationId = _demo.Id, ValidationId = validation.Id, TerminalId = terminal, EventId = validation.EventId, BatchId = Guid.NewGuid(), Sequence = i + 1, Kind = "VALIDATION",
                Status = "FINAL", CardUid = validation.CardUid, DecisionHash = new string('B', 64), EdgeDecision = "ACCEPTED", EdgeReason = "SUBSCRIPTION_VALID", Usage = "CONTRACT", ContractIndex = 0,
                ContractSaleEquipmentId = "COUNTER-X", ContractSaleNumber = 1, ListVersion = 1, LineId = line, SectionId = "BARDO", SectionSource = "GPS", ServiceDay = Clock.ServiceDayOf(at),
                ReportedServiceDay = Clock.ServiceDayOf(at), MacStatus = "ABSENT", OccurredAt = at, ReceivedAt = at, Result = "RECORDED"
            });
        }
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Jrn01_AScannedSticker_IsAJourney_Everywhere()
    {
        var (pass, other) = (await PassAsync(), await PassAsync());
        var (bus, spare) = (await BusAsync("4"), await BusAsync(null));
        await TapAsync("4", 3, Now.AddMinutes(-30));
        await BoardAsync(pass, bus, Now.AddMinutes(-20), Now.AddHours(-5));
        await BoardAsync(other, spare, Now.AddMinutes(-10));

        var live = await GetAsync("/passages/live");
        Assert.Equal((6, 0, 3, 2), (Number(live, "accepted"), Number(live, "refused"), Number(live, "passBoardings"), Number(live, "buses")));
        Assert.Equal(5, Number(live.GetProperty("lastHour"), "accepted"));
        // La carte du réseau ne montre que des bornes : un autocollant ne connaît pas son arrêt.
        Assert.Single(live.GetProperty("terminals").EnumerateArray());
        Assert.Equal([3], live.GetProperty("sections").EnumerateArray().Select(s => Number(s, "accepted")));
        Assert.Equal([("4", 5), ("?", 1)], live.GetProperty("lines").EnumerateArray().Select(l => (Text(l, "lineCode"), Number(l, "accepted"))).OrderByDescending(l => l.Item2));
        var last = live.GetProperty("recent").EnumerateArray().First();
        Assert.Equal((spare.Code, "?", "PASS", "BOARDED", "RESEAU-30"), (Text(last, "terminalCode"), Text(last, "lineCode"), Text(last, "source"), Text(last, "reason"), Text(last, "productCode")));
        // Rien ne permet de suivre une personne d'un trajet à l'autre.
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (last.GetProperty("cardEnd").ValueKind, last.GetProperty("sectionCode").ValueKind));

        var statistics = await GetAsync($"/passages/statistics?from={Day(Today)}&to={Day(Today)}");
        Assert.Equal([("CARD", 3, 3), ("PASS", 3, 2)], statistics.GetProperty("sources").EnumerateArray().Select(s => (Text(s, "source"), Number(s, "accepted"), Number(s, "holders"))));
        Assert.Equal((6, 3), (Number(statistics, "accepted"), Number(statistics, "cards")));
        Assert.Equal(6, statistics.GetProperty("cells").EnumerateArray().Sum(c => Number(c, "count")));
        Assert.Equal(5, Number(await GetAsync($"/passages/statistics?from={Day(Today)}&to={Day(Today)}&line=4"), "accepted"));
        Assert.Equal(3, Number(await GetAsync($"/passages/statistics?from={Day(Today)}&to={Day(Today)}&product=RESEAU-30"), "accepted"));
        Assert.Equal(3, Number(await GetAsync($"/passages/statistics?from={Day(Today)}&to={Day(Today)}&line=4&section=BARDO"), "accepted"));
    }

    [Fact]
    public async Task Jrn02_ScanningTheSameBusAgain_IsOneJourney()
    {
        var pass = await PassAsync();
        var (bus, next) = (await BusAsync("4"), await BusAsync("4"));
        var at = Now.AddHours(-3);
        // Deux fois à la même seconde, puis neuf minutes après : un trajet. Un autre bus, ou vingt minutes plus tard : un autre trajet.
        await BoardAsync(pass, bus, at, at, at.AddMinutes(9), at.AddMinutes(29));
        await BoardAsync(pass, next, at.AddMinutes(5));
        await BoardAsync(await PassAsync(), bus, at.AddMinutes(1));
        Assert.Equal(4, Number(await GetAsync("/passages/live"), "accepted"));
        // Dix minutes pile font un autre trajet ; une suite de scans rapprochés n'en fait qu'un.
        var (exact, chain) = (await PassAsync(), await PassAsync());
        await BoardAsync(exact, bus, at, at.AddMinutes(10));
        await BoardAsync(chain, bus, at, at.AddMinutes(9), at.AddMinutes(18));
        Assert.Equal(7, Number(await GetAsync("/passages/live"), "accepted"));
    }

    [Fact]
    public async Task Jrn07_ASundayPass_CountsOnSundaysAndHolidays()
    {
        var pass = await PassAsync(new DateOnly(2026, 3, 1), variant: "SUNDAYS_AND_HOLIDAYS");
        var bus = await BusAsync("4");
        DateTimeOffset At(DateOnly day) => Clock.StartOf(day).AddHours(5).ToUniversalTime();
        var (sunday, holiday, removed) = (new DateOnly(2026, 3, 8), new DateOnly(2026, 3, 10), new DateOnly(2026, 3, 11));
        await BoardAsync(pass, bus, At(sunday), At(sunday.AddDays(1)), At(holiday), At(removed));
        await using (var db = _demo.Factory.CreateDbContext())
        {
            foreach (var (day, action) in new[] { (holiday, HolidayActions.Added), (removed, HolidayActions.Added), (removed, HolidayActions.Removed) })
            {
                db.PublicHolidayEvents.Add(new PublicHolidayEvent { OrganizationId = _demo.Id, Day = day, Action = action, Name = "Essai", Reason = "Essai", CreatedBy = "TEST", CreatedAt = Now });
                await db.SaveChangesAsync();
            }
        }
        var days = (await GetAsync($"/passages/statistics?from=2026-03-01&to={Day(Today)}")).GetProperty("days").EnumerateArray().Select(d => Text(d, "day"));
        Assert.Equal([Day(sunday), Day(holiday)], days);
    }

    [Fact]
    public async Task Jrn08_ScansFollowTheHoursTheClockAndTheCompany()
    {
        var (pass, bus) = (await PassAsync(), await BusAsync("4"));
        var lastWeek = Today.AddDays(-7);
        // Mars à Tunis : une heure d'avance sur UTC. Une montée tôt, une plus tard que l'heure qu'il est.
        await BoardAsync(pass, bus, Clock.StartOf(lastWeek).AddHours(4).ToUniversalTime(), Clock.StartOf(lastWeek).AddHours(9).ToUniversalTime());
        var url = $"/passages/statistics?from={Day(lastWeek)}&to={Day(lastWeek)}";
        Assert.Equal((2, 1), (Number(await GetAsync(url), "accepted"), Number(await GetAsync(url + "&untilNow=true"), "accepted")));
        Assert.Equal((1, 0), (Number(await GetAsync(url + "&fromHour=7&toHour=7"), "accepted"), Number(await GetAsync(url + "&fromHour=8&toHour=11"), "accepted")));
        var week = (await GetAsync("/passages/live")).GetProperty("sameTimeLastWeek");
        Assert.Equal((1, 1), (Number(week, "accepted"), Number(week, "boardings")));

        await using var other = new DemoOrganization { WithActivity = false };
        await other.InitializeAsync();
        var foreign = await ReadAsync(await (await other.AsAsync(Manager)).GetAsync(other.Base + url));
        Assert.Equal((0, 0), (Number(foreign, "accepted"), foreign.GetProperty("sources").GetArrayLength()));
    }

    [Fact]
    public async Task Jrn03_AnExpiredOrBlockedPass_DoesNotCount()
    {
        var bus = await BusAsync("4");
        await BoardAsync(await PassAsync(Today.AddDays(-40)), bus, Now.AddHours(-1));
        await BoardAsync(await PassAsync(Today.AddDays(1)), bus, Now.AddHours(-1));
        await BoardAsync(await PassAsync(blockedAt: Now.AddHours(-2)), bus, Now.AddHours(-3), Now.AddHours(-1));
        Assert.Equal(1, Number(await GetAsync("/passages/live"), "accepted"));
    }

    [Fact]
    public async Task Jrn04_InspectionsTellHowManyScan_AndNeverAddAJourney()
    {
        var (scanned, silent, paper, late) = (await PassAsync(), await PassAsync(), await PassAsync(), await PassAsync());
        var read = await PassAsync();
        var bus = await BusAsync("4");
        var at = Now.AddHours(-1);
        await BoardAsync(scanned, bus, at.AddMinutes(-15));
        await ReadAtTerminalAsync(read, "4", at.AddMinutes(-15));
        // Ce matin, dans un autre trajet : le voyageur contrôlé maintenant n'a pas scanné.
        await BoardAsync(late, bus, at.AddHours(-5));
        await using (var db = _demo.Factory.CreateDbContext())
        {
            var account = await db.Accounts.Where(a => a.OrganizationId == _demo.Id).Select(a => a.Id).FirstOrDefaultAsync();
            if (account == 0)
            {
                await _demo.AsAsync(AccountRoles.Inspector);
                account = await db.Accounts.Where(a => a.OrganizationId == _demo.Id).Select(a => a.Id).FirstAsync();
            }
            var sheet = PassTicketFormat.NewCredentialCode();
            db.PassCredentials.Add(new PassCredential { OrganizationId = _demo.Id, PassId = paper.Id, Code = sheet, Kind = PassKinds.Paper, IssuedAt = Now, IssuedBy = "TEST", ExpiresAt = Now.AddDays(30) });
            PassCheck Check(DigitalPass? pass, string reason, DateTimeOffset when, string? code = null) => new()
            {
                OrganizationId = _demo.Id, AccountId = account, RequestId = Guid.NewGuid(), PassId = pass?.Id, CredentialCode = code, LineCode = "4", SectionCode = "BARDO", CheckedAt = when, ServiceDay = Today, Reason = reason
            };
            db.PassChecks.AddRange(Check(scanned, PassReasons.Valid, at), Check(scanned, PassReasons.Valid, at.AddMinutes(20)), Check(silent, PassReasons.Valid, at), Check(paper, PassReasons.Valid, at, sheet),
                Check(late, PassReasons.Valid, at), Check(read, PassReasons.Valid, at), Check(silent, PassReasons.Expired, at), Check(null, PassReasons.Forged, at));
            await db.SaveChangesAsync();
        }
        var statistics = await GetAsync($"/passages/statistics?from={Day(Today)}&to={Day(Today)}");
        var coverage = statistics.GetProperty("coverage");
        Assert.Equal((5, 2, 1), (Number(coverage, "checked"), Number(coverage, "scanned"), Number(coverage, "paper")));
        Assert.Equal((3, 0), (Number(statistics, "accepted"), Number(statistics, "refused")));
        Assert.Equal(0, Number((await GetAsync($"/passages/statistics?from={Day(Today)}&to={Day(Today)}&line=TGM")).GetProperty("coverage"), "checked"));
    }

    [Fact]
    public async Task Jrn05_TheMoneyOfDigitalPasses_FollowsScannedJourneys()
    {
        // Aucune vente de carte : toute la recette vient des titres. Vingt passages de cartes sur la ligne 4 n'y prennent rien.
        var pass = await PassAsync(new DateOnly(2026, 3, 1));
        await TapAsync("4", 20, Now.AddHours(-2));
        await BoardAsync(pass, await BusAsync("33"), Now.AddHours(-2), Now.AddHours(-1));
        await BoardAsync(pass, await BusAsync("4"), Now.AddHours(-3));
        await BoardAsync(pass, await BusAsync(null), Now.AddMinutes(-5));
        var shares = await GetAsync("/accounting/months/2026-03/line-shares", AccountRoles.Accountant);
        var earned = shares.GetProperty("earnedNetMillimes").GetInt64();
        Assert.True(earned > 0);
        Assert.Equal((earned, 1), (shares.GetProperty("passNetMillimes").GetInt64(), Number(shares, "passagesWithoutLine")));
        var lines = shares.GetProperty("lines").EnumerateArray().ToDictionary(l => Text(l, "lineCode"));
        Assert.Equal((20, 1), (Number(lines["4"], "passages"), Number(lines["4"], "boardings")));
        Assert.Equal((0, 2), (Number(lines["33"], "passages"), Number(lines["33"], "boardings")));
        Assert.Equal(earned, lines.Values.Sum(l => l.GetProperty("netMillimes").GetInt64()));
        Assert.InRange(lines["33"].GetProperty("netMillimes").GetInt64() - 2 * lines["4"].GetProperty("netMillimes").GetInt64(), -2, 2);
    }

    /// <summary>Réponse d'une borne à un titre QR ; sans titre, un code illisible.</summary>
    private async Task ReadAtTerminalAsync(DigitalPass? pass, string line, DateTimeOffset at, string reason = PassReasons.Valid)
    {
        await using var db = _demo.Factory.CreateDbContext();
        db.PassPassages.Add(new PassPassage
        {
            OrganizationId = _demo.Id, TerminalId = "BORNE-QR", EventId = Guid.NewGuid(), PassId = pass?.Id, CredentialCode = pass is null ? null : PassTicketFormat.NewCredentialCode(),
            Accepted = reason == PassReasons.Valid, Reason = reason, LineCode = line, SectionCode = "BARDO", SectionSource = "GPS", OccurredAt = at, ServiceDay = Clock.ServiceDayOf(at), ReceivedAt = at
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Jrn09_APassReadByATerminal_IsAJourney_AndNeverTwiceWithTheSticker()
    {
        var (pass, other) = (await PassAsync(new DateOnly(2026, 3, 1)), await PassAsync(new DateOnly(2026, 3, 1)));
        var (bus, elsewhere, unknown) = (await BusAsync("4"), await BusAsync("33"), await BusAsync(null));
        var at = Now.AddHours(-2);
        await TapAsync("4", 1, at);
        await ReadAtTerminalAsync(pass, "4", at);
        await ReadAtTerminalAsync(pass, "4", at.AddMinutes(1), PassPassageReasons.AlreadyUsed);
        await ReadAtTerminalAsync(null, "4", at.AddMinutes(2), PassReasons.Unreadable);
        // L'autocollant scanné avant ou après la borne, sur la même ligne ou dans un bus sans ligne : le même trajet.
        await BoardAsync(pass, bus, at.AddMinutes(3));
        await BoardAsync(pass, unknown, at.AddMinutes(-9));
        // Une autre ligne, une autre personne ou dix minutes plus tard : un autre trajet.
        await BoardAsync(pass, elsewhere, at.AddMinutes(9));
        await BoardAsync(other, bus, at.AddMinutes(3));
        await BoardAsync(pass, await BusAsync("4"), at.AddMinutes(10));

        var url = $"/passages/statistics?from={Day(Today)}&to={Day(Today)}";
        var statistics = await GetAsync(url);
        Assert.Equal([("CARD", 1, 0, 1), ("PASS", 3, 0, 2), ("READER", 1, 2, 1)],
            statistics.GetProperty("sources").EnumerateArray().Select(s => (Text(s, "source"), Number(s, "accepted"), Number(s, "refused"), Number(s, "holders"))));
        Assert.Equal([("ALREADY_USED", 1), ("UNREADABLE", 1)], statistics.GetProperty("refusals").EnumerateArray().Select(r => (Text(r, "reason"), Number(r, "refused"))));
        var readings = await GetAsync(url + "&source=READER");
        Assert.Equal((1, 2), (Number(readings, "accepted"), Number(readings, "refused")));
        Assert.Equal(("BARDO", 1), readings.GetProperty("sections").EnumerateArray().Select(s => (Text(s, "sectionCode"), Number(s, "accepted"))).Single());
        using (var wrong = await (await _demo.AsAsync(Manager)).GetAsync(_demo.Base + url + "&source=FAX"))
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, wrong.StatusCode);

        var live = await GetAsync("/passages/live");
        Assert.Equal((5, 2, 3), (Number(live, "accepted"), Number(live, "refused"), Number(live, "passBoardings")));
        Assert.Contains(live.GetProperty("terminals").EnumerateArray(), t => Text(t, "terminalCode") == "BORNE-QR" && Text(t, "sectionCode") == "BARDO");
        Assert.All(live.GetProperty("recent").EnumerateArray().Where(r => Text(r, "source") != "CARD"), r => Assert.Equal(JsonValueKind.Null, r.GetProperty("cardEnd").ValueKind));

        var shares = await GetAsync("/accounting/months/2026-03/line-shares", AccountRoles.Accountant);
        Assert.Equal([("33", 0, 1), ("4", 1, 3)], shares.GetProperty("lines").EnumerateArray().Select(l => (Text(l, "lineCode"), Number(l, "passages"), Number(l, "boardings"))).Order());
    }

    [Fact]
    public async Task Jrn06_TheDemonstration_WritesPassesAndJourneys_Once()
    {
        await _demo.AsAsync(AccountRoles.Inspector);
        await using var db = _demo.Factory.CreateDbContext();
        var written = await new DemoJourneys(db, Clock, Now, _demo.Id).WriteAsync();
        Assert.InRange(written, 1_000, 20_000);
        Assert.Equal(0, await new DemoJourneys(db, Clock, Now, _demo.Id).WriteAsync());
        var statistics = await GetAsync($"/passages/statistics?from=2026-02-01&to={Day(Today)}");
        var counted = Number(statistics.GetProperty("sources").EnumerateArray().Single(), "accepted");
        Assert.InRange(counted, written * 95 / 100, written);
        var coverage = statistics.GetProperty("coverage");
        Assert.InRange(100 * Number(coverage, "scanned") / Number(coverage, "checked"), 35, 75);
        // Aucun titre avant le mois précédent : les mois fermés de la démonstration ne changent pas.
        Assert.False(await db.DigitalPasses.AnyAsync(p => p.OrganizationId == _demo.Id && p.SoldOn < new DateOnly(2026, 2, 1)));
        Assert.True(Number(await GetAsync("/passages/live"), "passBoardings") > 0);
    }
}
