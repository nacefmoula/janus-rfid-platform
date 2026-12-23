using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Features.Demo;
using Janus.Domain.EdgeSync;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Fréquentation : les chiffres rendus sont comparés à un calcul direct sur les passages écrits par le test, jamais à une
/// valeur recopiée. Chaque test travaille dans sa propre société.
/// </summary>
public sealed class PassageStatisticsTests : IAsyncLifetime
{
    private static readonly ServiceDayClock Clock = ServiceDayClock.Default();
    private static readonly DateOnly Monday = new(2026, 3, 2);
    private readonly JanusApiFactory _factory = new();
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private sealed record Tap(DateTimeOffset At, string Line, string Section, bool Accepted, string Reason, string Uid, string Terminal, bool Aborted = false)
    {
        public DateOnly Day => Clock.ServiceDayOf(At);
        public int Hour => TimeZoneInfo.ConvertTime(At, Clock.TimeZone).Hour;
        public int Weekday => Day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)Day.DayOfWeek;
        public bool Green => Accepted && !Aborted;
        public string Shown => Aborted ? EdgeContractCodes.CardWriteAbortedReason : Reason;
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private async Task<JsonElement> GetAsync(string url)
    {
        using var response = await SendAsync(HttpMethod.Get, url);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {text}");
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private async Task<(string Code, int Id)> CreateOrganizationAsync()
    {
        var code = "PAS-" + Suffix();
        using var response = await SendAsync(HttpMethod.Post, "/api/organizations", new { code, name = "Fréquentation " + code });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var db = _factory.CreateDbContext();
        return (code, db.Organizations.Single(o => o.Code == code).Id);
    }

    /// <summary>Un jeu de passages varié et reproductible : lignes, sections, heures, refus et cartes retirées trop tôt.</summary>
    private static List<Tap> Taps(DateOnly from, int days, int perDay, string mark)
    {
        var random = new Random(20260302);
        string[] reasons = ["NO_VALID_CONTRACT", "CARD_EXPIRED", "ANTI_PASSBACK"];
        var taps = new List<Tap>();
        for (var d = 0; d < days; d++)
        {
            for (var i = 0; i < perDay; i++)
            {
                var accepted = random.Next(10) < 7;
                taps.Add(new Tap(Clock.StartOf(from.AddDays(d)).AddMinutes(random.Next(24 * 60 - 1)), random.Next(3) switch { 0 => "4", 1 => "TGM", _ => "20B" },
                    $"S{random.Next(1, 5):00}", accepted, accepted ? "VALID_CONTRACT" : reasons[random.Next(reasons.Length)], $"04{mark}{random.Next(30):0000}",
                    $"T-{mark}-{random.Next(4)}", Aborted: random.Next(20) == 0));
            }
        }
        return taps;
    }

    private async Task WriteAsync(int organizationId, IReadOnlyList<Tap> taps)
    {
        await using var db = _factory.CreateDbContext();
        var validations = taps.Select(t => new ValidationEvent
        {
            OrganizationId = organizationId, TerminalId = t.Terminal, EventId = Guid.NewGuid(), CardUid = t.Uid, PayloadHash = new string('A', 64),
            EventType = EdgeContractCodes.EventType, Decision = t.Green ? ValidationDecision.Accepted : ValidationDecision.Rejected,
            Reason = t.Shown, OccurredAt = t.At.ToUniversalTime(), ReceivedAt = t.At.ToUniversalTime()
        }).ToList();
        db.Validations.AddRange(validations);
        await db.SaveChangesAsync();
        db.EdgePassages.AddRange(taps.Select((t, i) => new EdgePassage
        {
            FormatVersion = 2, OrganizationId = organizationId, ValidationId = validations[i].Id, TerminalId = t.Terminal, EventId = validations[i].EventId,
            BatchId = Guid.NewGuid(), Sequence = i + 1, Kind = t.Aborted ? "CARD_WRITE_ABORTED" : "VALIDATION", Status = t.Aborted ? "ABORTED" : "FINAL",
            CardUid = t.Uid, DecisionHash = new string('B', 64), EdgeDecision = t.Accepted ? "ACCEPTED" : "REJECTED", EdgeReason = t.Reason,
            Usage = t.Accepted ? "CONTRACT" : "NONE", ContractIndex = t.Accepted ? 0 : null, ContractSaleEquipmentId = t.Accepted ? "COUNTER-X" : null,
            ContractSaleNumber = t.Accepted ? 1 : null, ListVersion = 1, LineId = t.Line, SectionId = t.Section, SectionSource = "GPS",
            ServiceDay = t.Day, ReportedServiceDay = t.Day, MacStatus = "ABSENT", OccurredAt = t.At.ToUniversalTime(), ReceivedAt = t.At.ToUniversalTime(), Result = "RECORDED"
        }));
        await db.SaveChangesAsync();
    }

    private static (int, int) Counts(JsonElement e) => (e.GetProperty("accepted").GetInt32(), e.GetProperty("refused").GetInt32());

    private static (int, int) Counts(IEnumerable<Tap> taps) => (taps.Count(t => t.Green), taps.Count(t => !t.Green));

    private static void AssertGroups<TKey>(JsonElement statistics, string property, IEnumerable<Tap> taps, Func<Tap, TKey> expectedKey, Func<JsonElement, TKey> actualKey) where TKey : notnull =>
        Assert.Equal(
            taps.GroupBy(expectedKey).ToDictionary(g => g.Key, g => Counts(g)).OrderBy(p => p.Key.ToString(), StringComparer.Ordinal),
            statistics.GetProperty(property).EnumerateArray().ToDictionary(actualKey, Counts).OrderBy(p => p.Key.ToString(), StringComparer.Ordinal));

    private static void AssertMatches(JsonElement statistics, IReadOnlyList<Tap> taps)
    {
        Assert.Equal(Counts(taps), Counts(statistics));
        Assert.Equal(taps.Select(t => t.Uid).Distinct().Count(), statistics.GetProperty("cards").GetInt32());
        AssertGroups(statistics, "days", taps, t => Iso(t.Day), e => e.GetProperty("day").GetString()!);
        AssertGroups(statistics, "hours", taps, t => t.Hour, e => e.GetProperty("hour").GetInt32());
        AssertGroups(statistics, "weekHours", taps, t => (t.Weekday, t.Hour), e => (e.GetProperty("weekday").GetInt32(), e.GetProperty("hour").GetInt32()));
        AssertGroups(statistics, "lines", taps, t => t.Line, e => e.GetProperty("lineCode").GetString()!);
        Assert.Equal(
            taps.Where(t => !t.Green).GroupBy(t => t.Shown).ToDictionary(g => g.Key, g => g.Count()).OrderBy(p => p.Key, StringComparer.Ordinal),
            statistics.GetProperty("refusals").EnumerateArray().ToDictionary(e => e.GetProperty("reason").GetString()!, e => e.GetProperty("refused").GetInt32()).OrderBy(p => p.Key, StringComparer.Ordinal));
        AssertGroups(statistics, "sections", taps, t => (t.Line, t.Section), e => (e.GetProperty("lineCode").GetString()!, e.GetProperty("sectionCode").GetString()!));
        Assert.Equal(
            taps.GroupBy(t => (t.Hour, t.Line, Refusal: t.Green ? "" : t.Shown)).ToDictionary(g => g.Key, g => g.Count()).OrderBy(p => p.Key.ToString(), StringComparer.Ordinal),
            statistics.GetProperty("cells").EnumerateArray()
                .ToDictionary(e => (e.GetProperty("hour").GetInt32(), e.GetProperty("lineCode").GetString()!, e.GetProperty("refusal").GetString() ?? ""), e => e.GetProperty("count").GetInt32())
                .OrderBy(p => p.Key.ToString(), StringComparer.Ordinal));
        // Aucune vente n'existe pour ces abonnements : le produit reste inconnu, il n'est pas inventé.
        var products = statistics.GetProperty("products").EnumerateArray().ToList();
        Assert.Equal(taps.Count(t => t.Green), products.Sum(p => p.GetProperty("accepted").GetInt32()));
        Assert.All(products, p => Assert.Equal(JsonValueKind.Null, p.GetProperty("productCode").ValueKind));
    }

    [Fact]
    public async Task Pas01_EveryGrouping_EqualsADirectCount_ForThePeriod_TheLineAndTheSection()
    {
        var (code, id) = await CreateOrganizationAsync();
        var (_, otherId) = await CreateOrganizationAsync();
        var taps = Taps(Monday, days: 10, perDay: 60, Suffix()[..4]);
        await WriteAsync(id, taps);
        await WriteAsync(otherId, Taps(Monday, days: 2, perDay: 5, Suffix()[..4]));
        var url = $"/api/organizations/{code}/passages/statistics";

        AssertMatches(await GetAsync($"{url}?from={Iso(Monday)}&to={Iso(Monday.AddDays(9))}"), taps);
        var week = taps.Where(t => t.Day >= Monday.AddDays(2) && t.Day <= Monday.AddDays(4)).ToList();
        AssertMatches(await GetAsync($"{url}?from={Iso(Monday.AddDays(2))}&to={Iso(Monday.AddDays(4))}"), week);
        AssertMatches(await GetAsync($"{url}?from={Iso(Monday)}&to={Iso(Monday.AddDays(9))}&line=tgm"), [.. taps.Where(t => t.Line == "TGM")]);
        AssertMatches(await GetAsync($"{url}?from={Iso(Monday)}&to={Iso(Monday.AddDays(9))}&line=4&section=S02"), [.. taps.Where(t => t is { Line: "4", Section: "S02" })]);
        AssertMatches(await GetAsync($"{url}?from={Iso(Monday)}&to={Iso(Monday.AddDays(9))}&product=RESEAU-30"), []);
        AssertMatches(await GetAsync($"{url}?from={Iso(Monday)}&to={Iso(Monday.AddDays(9))}&fromHour=7&toHour=9"), [.. taps.Where(t => t.Hour is >= 7 and <= 9)]);
        AssertMatches(await GetAsync($"{url}?from={Iso(Monday)}&to={Iso(Monday.AddDays(9))}&fromHour=22&toHour=1"), [.. taps.Where(t => t.Hour is >= 22 or <= 1)]);
    }

    [Fact]
    public async Task Pas02_AnEmptyPeriod_IsAllZeros_AndTheDefaultPeriodIsToday()
    {
        var (code, _) = await CreateOrganizationAsync();
        var statistics = await GetAsync($"/api/organizations/{code}/passages/statistics");
        var today = Iso(Clock.ServiceDayOf(_factory.SimulatedTime.GetUtcNow()));
        Assert.Equal((today, today), (statistics.GetProperty("from").GetString(), statistics.GetProperty("to").GetString()));
        AssertMatches(statistics, []);
    }

    [Theory]
    [InlineData("from=2026-03-02&to=2026-03-01", "invalid_period")]
    [InlineData("from=02/03/2026", "invalid_period")]
    [InlineData("from=2024-01-01&to=2026-01-01", "period_too_long")]
    [InlineData("line=%27%20OR%201%3D1", "invalid_line_code")]
    [InlineData("section=S01", "invalid_section_code")]
    [InlineData("line=4&section=%3Bdrop", "invalid_section_code")]
    [InlineData("product=a%20b", "invalid_product_code")]
    [InlineData("fromHour=7", "invalid_hours")]
    [InlineData("fromHour=2&toHour=5", "invalid_hours")]
    [InlineData("fromHour=24&toHour=24", "invalid_hours")]
    public async Task Pas03_InvalidFilters_AreRefused(string query, string error)
    {
        using var response = await SendAsync(HttpMethod.Get, $"/api/organizations/DEMO-TRANSIT/passages/statistics?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Pas04_TheLiveView_CountsTheServiceDay_AndGivesTheLastPlaceOfEachTerminal()
    {
        var (code, id) = await CreateOrganizationAsync();
        // 1 h du matin : la journée de service est encore celle de la veille.
        _factory.SimulatedTime.SetUtcNow(Clock.StartOf(Monday.AddDays(8)).AddHours(-2).ToUniversalTime());
        var now = _factory.SimulatedTime.GetUtcNow();
        var today = Monday.AddDays(7);
        var mark = Suffix()[..4];
        List<Tap> taps =
        [
            new(now.AddMinutes(-5), "4", "S03", true, "VALID_CONTRACT", $"04{mark}0001", "T1" + mark),
            new(now.AddMinutes(-50), "TGM", "S01", true, "VALID_CONTRACT", $"04{mark}0002", "T1" + mark),
            new(now.AddMinutes(-61), "4", "S01", false, "NO_VALID_CONTRACT", $"04{mark}0003", "T2" + mark),
            new(now.AddHours(-10), "4", "S02", true, "VALID_CONTRACT", $"04{mark}0001", "T2" + mark),
            // Semaine précédente : un passage avant la même heure, un après.
            new(now.AddDays(-7).AddMinutes(-1), "4", "S02", true, "VALID_CONTRACT", $"04{mark}0004", "T2" + mark),
            new(now.AddDays(-7).AddMinutes(30), "4", "S02", true, "VALID_CONTRACT", $"04{mark}0004", "T2" + mark),
        ];
        await WriteAsync(id, taps);

        var live = await GetAsync($"/api/organizations/{code}/passages/live");
        Assert.Equal(Iso(today), live.GetProperty("serviceDay").GetString());
        Assert.Equal((3, 1), Counts(live));
        Assert.Equal((2, 0), Counts(live.GetProperty("lastHour")));
        Assert.Equal((1, 0), Counts(live.GetProperty("sameTimeLastWeek")));
        // Les statistiques arrêtées à la même heure donnent le même compte que la vue en direct ; sans cela, la journée entière.
        var lastWeek = $"/api/organizations/{code}/passages/statistics?from={Iso(today.AddDays(-7))}&to={Iso(today.AddDays(-7))}";
        Assert.Equal((1, 0), Counts(await GetAsync($"{lastWeek}&untilNow=true")));
        Assert.Equal((2, 0), Counts(await GetAsync(lastWeek)));
        Assert.Equal((3, 1), Counts(await GetAsync($"/api/organizations/{code}/passages/statistics?untilNow=true")));
        var terminals = live.GetProperty("terminals").EnumerateArray().ToDictionary(t => t.GetProperty("terminalCode").GetString()!);
        Assert.Equal(("4", "S03"), (terminals["T1" + mark].GetProperty("lineCode").GetString(), terminals["T1" + mark].GetProperty("sectionCode").GetString()));
        Assert.Equal((2, 0), Counts(terminals["T1" + mark]));
        Assert.Equal((1, 1), Counts(terminals["T2" + mark]));
        var recent = live.GetProperty("recent").EnumerateArray().ToList();
        Assert.Equal(["0001", "0002", "0003", "0001"], recent.Select(r => r.GetProperty("cardEnd").GetString()));
        Assert.DoesNotContain($"04{mark}0001", live.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pas05_AnUnknownOrganization_IsNotFound()
    {
        foreach (var view in new[] { "live", "statistics" })
        {
            using var response = await SendAsync(HttpMethod.Get, $"/api/organizations/ABSENTE/passages/{view}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Pas06_TheDemoActivity_IsNotWritten_WithoutTheArgument()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        await using var app = builder.Build();
        Assert.Null(await DemoActivitySeeder.RunAsync(app, []));
        Assert.Equal(1, await DemoActivitySeeder.RunAsync(app, [DemoActivitySeeder.Argument]));
    }
}
