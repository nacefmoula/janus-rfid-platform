using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.1a — Référentiel du réseau : lignes et sections en versions datées, calendrier des jours fériés en journal.
/// Accès administrateur seul, isolation entre organisations, refus explicites, publications concurrentes, tables en ajout
/// seul (droits et triggers), jours fériés lunaires modifiables jusqu'à la veille, réseau de démonstration du Grand Tunis.
/// </summary>
public class NetworkReferentialApiTests : IAsyncLifetime
{
    private static readonly ServiceDayClock Clock = ServiceDayClock.Default();
    private static readonly string[] ReferentialTables = ["NetworkLines", "NetworkLineVersions", "NetworkSections", "PublicHolidayEvents", "ArabicNames"];

    private readonly JanusApiFactory _factory = new();
    private WebApplicationFactory<Program> _app = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _app = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimiting:AdminPermitLimit"] = "10000",
            ["RateLimiting:AnonymousPermitLimit"] = "10000"
        })));
        _client = _app.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        await _factory.DisposeAsync();
    }

    // ---------------------------------------------------------------- helpers

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private DateOnly Today => Clock.ServiceDayOf(_factory.SimulatedTime.GetUtcNow());

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static HttpRequestMessage Authed(HttpMethod method, string url, string? token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private Task<HttpResponseMessage> AdminAsync(HttpMethod method, string url, object? body = null) =>
        _client.SendAsync(Authed(method, url, JanusApiFactory.AdminToken, body));

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage resp)
    {
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage resp) =>
        (await JsonAsync(resp)).TryGetProperty("error", out var e) ? e.GetString() : null;

    private async Task<string> CreateOrganizationAsync()
    {
        var code = "NET-" + Suffix();
        using var resp = await AdminAsync(HttpMethod.Post, "/api/organizations", new { code, name = "Réseau " + code });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return code;
    }

    private static object[] SectionsOf(params string[] codes) => codes.Select(c => (object)new { code = c, name = "Arrêt " + c }).ToArray();

    private Task<HttpResponseMessage> CreateLineAsync(string org, string code, DateOnly effectiveFrom, params string[] sections) =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/lines",
            new { code, name = "Ligne " + code, effectiveFrom = Iso(effectiveFrom), sections = SectionsOf(sections), reason = "Ouverture" });

    private Task<HttpResponseMessage> PublishAsync(string org, string line, int baseVersion, DateOnly effectiveFrom, params string[] sections) =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/lines/{line}/versions",
            new { baseVersion, name = "Ligne " + line, effectiveFrom = Iso(effectiveFrom), sections = SectionsOf(sections), reason = "Nouvelle desserte" });

    private Task<HttpResponseMessage> AddHolidayAsync(string org, DateOnly day, string name = "Aïd el-Fitr") =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays", new { day = Iso(day), name, reason = "Annonce officielle" });

    private async Task<JsonElement> LinesAsync(string org, DateOnly day)
    {
        using var resp = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/lines?day={Iso(day)}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await JsonAsync(resp)).GetProperty("lines");
    }

    private async Task<List<string>> HolidaysAsync(string org)
    {
        using var resp = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holidays");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await JsonAsync(resp)).GetProperty("holidays").EnumerateArray().Select(h => h.GetProperty("day").GetString()!).ToList();
    }

    /// <summary>Place l'horloge simulée à midi (heure de Tunis) de la journée de service donnée.</summary>
    private void SetServiceDay(DateOnly day) => _factory.SimulatedTime.SetUtcNow(Clock.StartOf(day).AddHours(9).ToUniversalTime());

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }

    // ---------------------------------------------------------------- accès

    [Fact]
    public async Task Ref01_TheReferential_IsForAdministratorsOnly()
    {
        var org = await CreateOrganizationAsync();
        foreach (var url in new[] { $"/api/organizations/{org}/lines", $"/api/organizations/{org}/holidays", $"/api/organizations/{org}/holidays/events" })
        {
            using var anonymous = await _client.SendAsync(Authed(HttpMethod.Get, url, null));
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var terminal = await _client.SendAsync(Authed(HttpMethod.Get, url, JanusApiFactory.TerminalToken));
            Assert.Equal(HttpStatusCode.Forbidden, terminal.StatusCode);
            using var admin = await AdminAsync(HttpMethod.Get, url);
            Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        }

        using var terminalWrite = await _client.SendAsync(Authed(HttpMethod.Post, $"/api/organizations/{org}/lines", JanusApiFactory.TerminalToken,
            new { code = "1", name = "x", effectiveFrom = Iso(Today.AddDays(1)), sections = SectionsOf("S01"), reason = "x" }));
        Assert.Equal(HttpStatusCode.Forbidden, terminalWrite.StatusCode);
        using var unknown = await AdminAsync(HttpMethod.Get, "/api/organizations/NOPE-" + Suffix() + "/lines");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    // ---------------------------------------------------------------- lignes

    [Fact]
    public async Task Ref02_ANewLine_TakesEffectOnTheNextServiceDay_WithItsFirstSectionAsDefault()
    {
        var org = await CreateOrganizationAsync();
        var tomorrow = Today.AddDays(1);

        using var created = await CreateLineAsync(org, "264", tomorrow, "S01", "S02", "S03");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await JsonAsync(created);
        Assert.Equal(1, body.GetProperty("version").GetInt32());
        Assert.Equal("S01", body.GetProperty("defaultSectionCode").GetString());
        Assert.Equal("ACTIVE", body.GetProperty("status").GetString());
        Assert.Equal(Iso(tomorrow), body.GetProperty("effectiveFrom").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("createdBy").GetString()));

        Assert.Equal(0, (await LinesAsync(org, Today)).GetArrayLength());
        var lines = await LinesAsync(org, tomorrow);
        Assert.Equal("264", Assert.Single(lines.EnumerateArray()).GetProperty("lineCode").GetString());
        Assert.Equal(["S01", "S02", "S03"], lines[0].GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("code").GetString()));

        using var defaultDay = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/lines");
        Assert.Equal(Iso(Today), (await JsonAsync(defaultDay)).GetProperty("serviceDay").GetString());
    }

    [Fact]
    public async Task Ref03_InvalidInput_IsRefusedWithAnExplicit400()
    {
        var org = await CreateOrganizationAsync();
        var tomorrow = Iso(Today.AddDays(1));
        var tooMany = Enumerable.Range(1, 65).Select(i => (object)new { code = "S" + i.ToString(CultureInfo.InvariantCulture), name = "x" }).ToArray();
        var cases = new (object Body, string Error)[]
        {
            (new { code = "L_1", name = "x", effectiveFrom = tomorrow, sections = SectionsOf("S01"), reason = "r" }, "invalid_line_code"),
            (new { code = new string('A', 17), name = "x", effectiveFrom = tomorrow, sections = SectionsOf("S01"), reason = "r" }, "invalid_line_code"),
            (new { code = "1", name = new string('x', 121), effectiveFrom = tomorrow, sections = SectionsOf("S01"), reason = "r" }, "invalid_name"),
            (new { code = "1", name = "x", effectiveFrom = tomorrow, sections = SectionsOf("S01"), reason = " " }, "invalid_reason"),
            (new { code = "1", name = "x", effectiveFrom = tomorrow, sections = SectionsOf("S01"), reason = new string('r', 257) }, "invalid_reason"),
            (new { code = "1", name = "x", effectiveFrom = tomorrow, sections = SectionsOf("S01", "s01"), reason = "r" }, "duplicate_section_code"),
            (new { code = "1", name = "x", effectiveFrom = tomorrow, sections = SectionsOf("S 1"), reason = "r" }, "invalid_section_code"),
            (new { code = "1", name = "x", effectiveFrom = tomorrow, sections = Array.Empty<object>(), reason = "r" }, "invalid_sections"),
            (new { code = "1", name = "x", effectiveFrom = tomorrow, sections = tooMany, reason = "r" }, "invalid_sections"),
            (new { code = "1", name = "x", effectiveFrom = Iso(Today), sections = SectionsOf("S01"), reason = "r" }, "effective_from_too_early"),
            (new { code = "1", name = "x", sections = SectionsOf("S01"), reason = "r" }, "invalid_effective_from")
        };
        foreach (var (body, error) in cases)
        {
            using var resp = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/lines", body);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            Assert.Equal(error, await ErrorAsync(resp));
        }

        using var badDay = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/lines?day=31-12-2027");
        Assert.Equal("invalid_day", await ErrorAsync(badDay));
        using var badOrg = await AdminAsync(HttpMethod.Get, "/api/organizations/a_b/lines");
        Assert.Equal("invalid_organization_code", await ErrorAsync(badOrg));
        using var db = _factory.CreateDbContext();
        var orgId = await db.Organizations.Where(o => o.Code == org).Select(o => o.Id).SingleAsync();
        Assert.False(await db.NetworkLines.AnyAsync(l => l.OrganizationId == orgId));
    }

    [Fact]
    public async Task Ref04_ALineCode_IsUniqueInItsOrganization_ButNotAcrossOrganizations()
    {
        var orgA = await CreateOrganizationAsync();
        var orgB = await CreateOrganizationAsync();
        var tomorrow = Today.AddDays(1);

        using (var first = await CreateLineAsync(orgA, "3", tomorrow, "S01"))
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using (var again = await CreateLineAsync(orgA, "3", tomorrow, "S01"))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
            Assert.Equal("line_code_taken", await ErrorAsync(again));
        }
        using (var other = await CreateLineAsync(orgB, "3", tomorrow, "S01", "S02"))
            Assert.Equal(HttpStatusCode.Created, other.StatusCode);

        // Isolation : chaque organisation ne voit que ses lignes et ses versions.
        Assert.Single((await LinesAsync(orgA, tomorrow)).EnumerateArray());
        Assert.Equal(2, (await LinesAsync(orgB, tomorrow))[0].GetProperty("sections").GetArrayLength());
        using var foreign = await AdminAsync(HttpMethod.Get, $"/api/organizations/{await CreateOrganizationAsync()}/lines/3/versions");
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal("line_not_found", await ErrorAsync(foreign));
    }

    [Fact]
    public async Task Ref05_ANewVersion_KeepsTheHistory_AndIsRefusedOnAStaleBase()
    {
        var org = await CreateOrganizationAsync();
        var tomorrow = Today.AddDays(1);
        using (var created = await CreateLineAsync(org, "316", tomorrow, "S01", "S02", "S03"))
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Version 2 : la section S02 est retirée à partir de J+5.
        using (var v2 = await PublishAsync(org, "316", 1, Today.AddDays(5), "S01", "S03"))
        {
            Assert.Equal(HttpStatusCode.Created, v2.StatusCode);
            Assert.Equal(2, (await JsonAsync(v2)).GetProperty("version").GetInt32());
        }
        using (var stale = await PublishAsync(org, "316", 1, Today.AddDays(6), "S01"))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var body = await JsonAsync(stale);
            Assert.Equal("stale_version", body.GetProperty("error").GetString());
            Assert.Equal(2, body.GetProperty("currentVersion").GetInt32());
        }
        using (var tooEarly = await PublishAsync(org, "316", 2, Today, "S01"))
            Assert.Equal("effective_from_too_early", await ErrorAsync(tooEarly));
        using (var missing = await PublishAsync(org, "999", 1, tomorrow, "S01"))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using (var noBase = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/lines/316/versions",
                   new { name = "x", effectiveFrom = Iso(tomorrow), sections = SectionsOf("S01"), reason = "r" }))
            Assert.Equal("invalid_base_version", await ErrorAsync(noBase));

        // Désactivation : version 3 inactive, sans section.
        using (var inactive = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/lines/316/versions",
                   new { baseVersion = 2, name = "Ligne 316", status = "INACTIVE", effectiveFrom = Iso(Today.AddDays(9)), reason = "Fermeture" }))
        {
            Assert.Equal(HttpStatusCode.Created, inactive.StatusCode);
            Assert.Equal(JsonValueKind.Null, (await JsonAsync(inactive)).GetProperty("defaultSectionCode").ValueKind);
        }

        Assert.Equal(3, (await LinesAsync(org, tomorrow))[0].GetProperty("sections").GetArrayLength());
        Assert.Equal(2, (await LinesAsync(org, Today.AddDays(5)))[0].GetProperty("sections").GetArrayLength());
        Assert.Equal("INACTIVE", (await LinesAsync(org, Today.AddDays(9)))[0].GetProperty("status").GetString());

        using var history = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/lines/316/versions");
        var versions = (await JsonAsync(history)).EnumerateArray().ToList();
        Assert.Equal([1, 2, 3], versions.Select(v => v.GetProperty("version").GetInt32()));
        Assert.Contains("S02", versions[0].GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Ref06_ConcurrentPublications_OnTheSameBase_OnlyOneSucceeds()
    {
        var org = await CreateOrganizationAsync();
        var tomorrow = Today.AddDays(1);

        var creations = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CreateLineAsync(org, "320", tomorrow, "S01")));
        Assert.Equal(1, creations.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(creations.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        foreach (var r in creations) r.Dispose();

        var publications = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => PublishAsync(org, "320", 1, Today.AddDays(2 + i), "S01", "S02")));
        Assert.Equal(1, publications.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var r in publications.Where(r => r.StatusCode != HttpStatusCode.Created))
            Assert.Equal("stale_version", await ErrorAsync(r));
        foreach (var r in publications) r.Dispose();

        using var db = _factory.CreateDbContext();
        var orgId = await db.Organizations.Where(o => o.Code == org).Select(o => o.Id).SingleAsync();
        Assert.Equal([1, 2], await db.NetworkLineVersions.Where(v => v.OrganizationId == orgId).OrderBy(v => v.Version).Select(v => v.Version).ToListAsync());
    }

    [Fact]
    public async Task Ref07_ASuspendedOrganization_CannotChangeItsReferential()
    {
        var org = await CreateOrganizationAsync();
        await ScalarAsync(_factory.MigrationConnectionString, $"UPDATE \"Organizations\" SET \"Status\" = 1 WHERE \"Code\" = '{org}'");

        using var line = await CreateLineAsync(org, "1", Today.AddDays(1), "S01");
        Assert.Equal(HttpStatusCode.Conflict, line.StatusCode);
        Assert.Equal("organization_suspended", await ErrorAsync(line));
        using var holiday = await AddHolidayAsync(org, Today.AddDays(3));
        Assert.Equal("organization_suspended", await ErrorAsync(holiday));
    }

    // ---------------------------------------------------------------- jours fériés

    [Fact]
    public async Task Ref08_ALunarHoliday_IsAnnounced_ThenMovedOnTheEve_ThenFrozenOnTheDay()
    {
        var org = await CreateOrganizationAsync();
        var announced = Today.AddDays(3);
        var confirmed = announced.AddDays(1);

        using (var add = await AddHolidayAsync(org, announced))
            Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        Assert.Equal([Iso(announced)], await HolidaysAsync(org));

        // Veille de la date annoncée : l'observation du croissant décale la fête d'un jour.
        SetServiceDay(announced.AddDays(-1));
        using (var move = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays/{Iso(announced)}/move",
                   new { to = Iso(confirmed), reason = "Date confirmée par le Mufti de la République" }))
        {
            Assert.Equal(HttpStatusCode.OK, move.StatusCode);
            var moved = await JsonAsync(move);
            Assert.Equal(Iso(confirmed), moved.GetProperty("day").GetString());
            Assert.Equal(Iso(announced), moved.GetProperty("movedFrom").GetString());
            Assert.Equal("Aïd el-Fitr", moved.GetProperty("name").GetString());
        }
        Assert.Equal([Iso(confirmed)], await HolidaysAsync(org));

        // Le jour même de la date confirmée : plus de retrait ni de déplacement possible.
        SetServiceDay(confirmed);
        using (var remove = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays/{Iso(confirmed)}/removal", new { reason = "Erreur" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, remove.StatusCode);
            Assert.Equal("holiday_change_too_late", await ErrorAsync(remove));
        }
        using (var lateMove = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays/{Iso(confirmed)}/move",
                   new { to = Iso(confirmed.AddDays(2)), reason = "Erreur" }))
            Assert.Equal("holiday_change_too_late", await ErrorAsync(lateMove));
        using (var lateAdd = await AddHolidayAsync(org, confirmed.AddDays(-1), "Rattrapage"))
            Assert.Equal("holiday_change_too_late", await ErrorAsync(lateAdd));

        // La veille d'un autre jour férié, le retrait reste possible.
        using (var next = await AddHolidayAsync(org, confirmed.AddDays(2), "Lendemain de l'Aïd"))
            Assert.Equal(HttpStatusCode.Created, next.StatusCode);
        SetServiceDay(confirmed.AddDays(1));
        using (var removeOnEve = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays/{Iso(confirmed.AddDays(2))}/removal", new { reason = "Annulé" }))
            Assert.Equal(HttpStatusCode.OK, removeOnEve.StatusCode);
        Assert.Equal([Iso(confirmed)], await HolidaysAsync(org));

        using var journal = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holidays/events");
        var events = (await JsonAsync(journal)).EnumerateArray().Select(e => (e.GetProperty("action").GetString(), e.GetProperty("day").GetString())).ToList();
        Assert.Equal(
        [
            ("ADDED", Iso(announced)), ("REMOVED", Iso(announced)), ("ADDED", Iso(confirmed)),
            ("ADDED", Iso(confirmed.AddDays(2))), ("REMOVED", Iso(confirmed.AddDays(2)))
        ], events);
    }

    [Fact]
    public async Task Ref09_HolidayErrors_AreExplicit()
    {
        var org = await CreateOrganizationAsync();
        var day = Today.AddDays(10);
        using (var add = await AddHolidayAsync(org, day, "Fête de la République"))
            Assert.Equal(HttpStatusCode.Created, add.StatusCode);

        using (var twice = await AddHolidayAsync(org, day))
        {
            Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
            Assert.Equal("holiday_exists", await ErrorAsync(twice));
        }
        using (var ordinary = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays/{Iso(day.AddDays(1))}/removal", new { reason = "r" }))
        {
            Assert.Equal(HttpStatusCode.NotFound, ordinary.StatusCode);
            Assert.Equal("holiday_not_found", await ErrorAsync(ordinary));
        }
        using (var badRoute = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays/2027-13-01/removal", new { reason = "r" }))
            Assert.Equal("invalid_day", await ErrorAsync(badRoute));
        using (var noName = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays", new { day = Iso(day.AddDays(2)), reason = "r" }))
            Assert.Equal("invalid_name", await ErrorAsync(noName));
        using (var noReason = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays/{Iso(day)}/move", new { to = Iso(day.AddDays(1)) }))
            Assert.Equal("invalid_reason", await ErrorAsync(noReason));
        using (var onto = await AddHolidayAsync(org, day.AddDays(3), "Autre"))
            Assert.Equal(HttpStatusCode.Created, onto.StatusCode);
        using (var collide = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holidays/{Iso(day)}/move", new { to = Iso(day.AddDays(3)), reason = "r" }))
            Assert.Equal("holiday_exists", await ErrorAsync(collide));

        using var range = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holidays?from={Iso(day.AddDays(1))}&to={Iso(day.AddDays(5))}");
        var holidays = (await JsonAsync(range)).GetProperty("holidays");
        Assert.Equal(Iso(day.AddDays(3)), Assert.Single(holidays.EnumerateArray()).GetProperty("day").GetString());
    }

    [Fact]
    public async Task Ref10_ConcurrentAdditionsOfTheSameHoliday_OnlyOneSucceeds()
    {
        var org = await CreateOrganizationAsync();
        var day = Today.AddDays(20);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => AddHolidayAsync(org, day)));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        foreach (var r in responses) r.Dispose();

        using var journal = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holidays/events");
        Assert.Single((await JsonAsync(journal)).EnumerateArray());
    }

    // ---------------------------------------------------------------- base

    [Fact]
    public async Task Ref11_ReferentialTables_AreAppendOnly_ForTheRuntimeRole_AndProtectedByTriggers()
    {
        var org = await CreateOrganizationAsync();
        using (var line = await CreateLineAsync(org, "360", Today.AddDays(1), "S01", "S02"))
            Assert.Equal(HttpStatusCode.Created, line.StatusCode);
        using (var holiday = await AddHolidayAsync(org, Today.AddDays(4)))
            Assert.Equal(HttpStatusCode.Created, holiday.StatusCode);

        foreach (var table in ReferentialTables)
        {
            // Nom de table issu d'une liste fixe du test.
            var updateSql = string.Concat("UPDATE \"", table, "\" SET \"OrganizationId\" = \"OrganizationId\"");
            var deleteSql = string.Concat("DELETE FROM \"", table, "\"");

            using var runtime = _factory.CreateDbContext();
            var update = await Assert.ThrowsAsync<PostgresException>(() => runtime.Database.ExecuteSqlRawAsync(updateSql));
            Assert.Equal("42501", update.SqlState);
            var delete = await Assert.ThrowsAsync<PostgresException>(() => runtime.Database.ExecuteSqlRawAsync(deleteSql));
            Assert.Equal("42501", delete.SqlState);

            // Le propriétaire est arrêté par le trigger (transactions annulées par sécurité).
            foreach (var sql in new[] { updateSql, deleteSql, string.Concat("TRUNCATE \"", table, "\" CASCADE") })
            {
                await using var owner = _factory.CreateMigrationDbContext();
                await using var tx = await owner.Database.BeginTransactionAsync();
                await ProvisioningLock.AcquireAsync(owner.Database); // TRUNCATE … CASCADE : voir ProvisioningLock.
                var refused = await Assert.ThrowsAsync<PostgresException>(() => owner.Database.ExecuteSqlRawAsync(sql));
                Assert.Equal("23000", refused.SqlState);
                await tx.RollbackAsync();
            }
        }

        // Aucune colonne du référentiel n'est modifiable par le runtime (rien dans v_column_updates).
        var runtimeUser = new NpgsqlConnectionStringBuilder(_factory.RuntimeConnectionString).Username;
        var updatable = await ScalarAsync(_factory.MigrationConnectionString,
            "SELECT count(*) FROM information_schema.column_privileges WHERE privilege_type = 'UPDATE' AND grantee = '" + runtimeUser
            + "' AND table_name IN ('NetworkLines', 'NetworkLineVersions', 'NetworkSections', 'PublicHolidayEvents', 'ArabicNames')");
        Assert.Equal(0L, Convert.ToInt64(updatable, CultureInfo.InvariantCulture));
        var triggers = await ScalarAsync(_factory.MigrationConnectionString,
            "SELECT count(*) FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE NOT t.tgisinternal AND t.tgenabled = 'O'"
            + " AND c.relname IN ('NetworkLines', 'NetworkLineVersions', 'NetworkSections', 'PublicHolidayEvents', 'ArabicNames')");
        Assert.Equal(10L, Convert.ToInt64(triggers, CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task ArabicNames_FollowTheFrenchName_AndTheLastOneWins()
    {
        var organization = await CreateOrganizationAsync();
        using (var line = await CreateLineAsync(organization, "3", Today.AddDays(1), "S01", "S02"))
            Assert.Equal(HttpStatusCode.Created, line.StatusCode);
        var url = $"/api/organizations/{organization}/arabic-names";
        async Task<JsonElement> ListAsync() => await JsonAsync(await AdminAsync(HttpMethod.Get, url));
        var name = (await ListAsync())[0].GetProperty("name").GetString()!;
        Assert.Equal("STOP", (await ListAsync())[0].GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, (await ListAsync())[0].GetProperty("arabicName").ValueKind);

        foreach (var (arabic, error) in new[] { ("Bardo", "invalid_arabic_name"), ("باردو\u202E", "invalid_arabic_name"), (new string('ب', 121), "invalid_arabic_name") })
        {
            using var refused = await AdminAsync(HttpMethod.Put, url, new { name, arabicName = arabic });
            Assert.Equal((HttpStatusCode.BadRequest, error), (refused.StatusCode, await ErrorAsync(refused)));
        }
        using (var unknown = await AdminAsync(HttpMethod.Put, url, new { name = "Un arrêt inconnu", arabicName = "باردو" }))
            Assert.Equal((HttpStatusCode.NotFound, "name_not_found"), (unknown.StatusCode, await ErrorAsync(unknown)));

        foreach (var arabic in new[] { "باردو", " باب سعدون ", "باب سعدون" })
        {
            using var saved = await AdminAsync(HttpMethod.Put, url, new { name, arabicName = arabic });
            Assert.Equal((HttpStatusCode.OK, arabic.Trim()), (saved.StatusCode, (await JsonAsync(saved)).GetProperty("arabicName").GetString()));
        }
        Assert.Equal("باب سعدون", (await ListAsync())[0].GetProperty("arabicName").GetString());
        await using (var db = _factory.CreateMigrationDbContext())
            Assert.Equal(2, await db.ArabicNames.CountAsync(n => db.Organizations.Any(o => o.Id == n.OrganizationId && o.Code == organization)));

        using (var removed = await AdminAsync(HttpMethod.Put, url, new { name, arabicName = " " }))
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ListAsync())[0].GetProperty("arabicName").ValueKind);

        // Une autre organisation ne voit rien de tout cela, et personne ne lit sans compte.
        var other = await CreateOrganizationAsync();
        Assert.Equal(0, (await JsonAsync(await AdminAsync(HttpMethod.Get, $"/api/organizations/{other}/arabic-names"))).GetArrayLength());
        using var anonymous = await _client.SendAsync(Authed(HttpMethod.Get, url, null));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Ref12_TheDatabase_KeepsVersionsAndSectionsInTheirOrganization()
    {
        var orgA = await CreateOrganizationAsync();
        var orgB = await CreateOrganizationAsync();
        using (var line = await CreateLineAsync(orgA, "3", Today.AddDays(1), "S01"))
            Assert.Equal(HttpStatusCode.Created, line.StatusCode);

        // Une version rattachée à la ligne d'une autre organisation est refusée par la clé étrangère composite.
        var sql = $"""
            INSERT INTO "NetworkLineVersions" ("OrganizationId", "LineId", "Version", "EffectiveFrom", "Status", "Name", "Reason", "CreatedBy", "CreatedAt")
            SELECT b."Id", l."Id", 2, DATE '2099-01-01', 'INACTIVE', 'x', 'x', 'x', now()
            FROM "NetworkLines" l JOIN "Organizations" a ON a."Id" = l."OrganizationId" AND a."Code" = '{orgA}'
            CROSS JOIN "Organizations" b WHERE b."Code" = '{orgB}'
            """;
        var ex = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync(_factory.RuntimeConnectionString, sql));
        Assert.Equal("23503", ex.SqlState);
    }

    // ---------------------------------------------------------------- démonstration

    [Fact]
    public void DemoArabicNames_CoverTheRailStops_TheCatalogue_AndTheHolidays()
    {
        var arabic = DemoNetworkSeeder.ReadDemoArabicNames().ToDictionary(n => n.Name, n => n.Arabic, StringComparer.Ordinal);
        var needed = DemoNetworkSeeder.ReadDemoLines().Where(l => l.Mode != TransportModes.Bus).SelectMany(l => l.Stops)
            .Concat(DemoNetworkSeeder.FixedHolidays.Select(h => h.Name))
            .Concat(["Réseau 30 jours", "Ligne 4, 7 jours", "Civil", "Scolaire", "Universitaire"]);
        Assert.Equal([], needed.Distinct().Except(arabic.Keys));
        // Un même nom arabe pour deux noms français est soit une même gare écrite de deux façons, soit une erreur.
        Assert.Equal(["المركب الجامعي", "خير الدين"], arabic.Values.GroupBy(a => a).Where(g => g.Count() > 1).Select(g => g.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Ref13_InDevelopment_TheDemoOrganization_HasTheTwelveRealGreaterTunisLines_WithFictionalSections()
    {
        var demo = DemoNetworkSeeder.ReadDemoLines();
        Assert.Equal(["1", "2", "3", "4", "5", "6", "33", "104", "635", "TGM", "20B", "51A"], demo.Select(l => l.Code));

        var lines = (await LinesAsync(OrganizationDefaults.DemoOrganizationCode, Today)).EnumerateArray().ToDictionary(l => l.GetProperty("lineCode").GetString()!);
        foreach (var expected in demo)
        {
            var line = lines[expected.Code];
            Assert.Equal(expected.Name, line.GetProperty("name").GetString());
            Assert.Equal(expected.Mode, line.GetProperty("mode").GetString());
            Assert.Equal(expected.Color, line.GetProperty("color").GetString());
            var sections = line.GetProperty("sections").EnumerateArray().ToList();
            Assert.Equal(expected.Stops, sections.Select(s => s.GetProperty("name").GetString()));
            Assert.Equal(Enumerable.Range(1, expected.Stops.Count).Select(DemoNetworkSeeder.SectionCode), sections.Select(s => s.GetProperty("code").GetString()));
            Assert.Contains("sections fictives", line.GetProperty("reason").GetString(), StringComparison.Ordinal);
        }
        Assert.Equal("Place de Barcelone", lines["4"].GetProperty("sections")[0].GetProperty("name").GetString());
        Assert.Equal(20, lines["4"].GetProperty("sections").GetArrayLength());
        Assert.Equal("TRAIN", lines["TGM"].GetProperty("mode").GetString());
    }

    [Fact]
    public async Task Ref14_ModeAndColor_AreOptional_Checked_AndKeptByTheNextVersion()
    {
        var org = await CreateOrganizationAsync();
        var url = $"/api/organizations/{org}/lines";
        object Line(string code, string? mode, string? color) => new
        {
            code, name = "Ligne " + code, effectiveFrom = Iso(Today.AddDays(1)), sections = new[] { new { code = "S01", name = "Départ" } },
            reason = "essai", mode, color
        };
        using (var badMode = await AdminAsync(HttpMethod.Post, url, Line("A", "BATEAU", null)))
            Assert.Equal("invalid_mode", await ErrorAsync(badMode));
        using (var badColor = await AdminAsync(HttpMethod.Post, url, Line("A", null, "bleu")))
            Assert.Equal("invalid_color", await ErrorAsync(badColor));
        using (var plain = await AdminAsync(HttpMethod.Post, url, Line("A", null, null)))
        {
            var created = await JsonAsync(plain);
            Assert.Equal(TransportModes.Bus, created.GetProperty("mode").GetString());
            Assert.Equal(LineColors.Default, created.GetProperty("color").GetString());
        }
        using (var metro = await AdminAsync(HttpMethod.Post, url, Line("B", "metro", "#0a84d6")))
            Assert.Equal(HttpStatusCode.Created, metro.StatusCode);
        using var next = await AdminAsync(HttpMethod.Post, $"{url}/B/versions", new
        {
            baseVersion = 1, name = "Ligne B prolongée", effectiveFrom = Iso(Today.AddDays(2)),
            sections = new[] { new { code = "S01", name = "Départ" }, new { code = "S02", name = "Terminus" } }, reason = "prolongement"
        });
        var version = await JsonAsync(next);
        Assert.Equal((2, "METRO", "#0A84D6"), (version.GetProperty("version").GetInt32(), version.GetProperty("mode").GetString(), version.GetProperty("color").GetString()));
    }
}
