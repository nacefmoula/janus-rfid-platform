using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.1b — Catalogue : profils en versions datées, produits immuables au périmètre vérifié, grilles de prix versionnées
/// sans effet rétroactif. Accès administrateur seul, isolation, refus explicites, publications concurrentes, tables en
/// ajout seul, catalogue et jours fériés fixes de démonstration.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public class CatalogApiTests : IAsyncLifetime
{
    private static readonly ServiceDayClock Clock = ServiceDayClock.Default();
    private static readonly string[] CatalogTables = ["Profiles", "ProfileVersions", "Products", "ProductSections", "PriceGrids", "PriceGridEntries"];
    private static readonly string[] TwoSections = ["s02", "S01"];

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
        var code = "CAT-" + Suffix();
        using var resp = await AdminAsync(HttpMethod.Post, "/api/organizations", new { code, name = "Catalogue " + code });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return code;
    }

    private Task<HttpResponseMessage> CreateProfileAsync(string org, string code, string nature, string? endOfYear = null, DateOnly? effectiveFrom = null) =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/profiles",
            new { code, nature, name = "Profil " + code, endOfYear, effectiveFrom = Iso(effectiveFrom ?? Today.AddDays(1)), reason = "Ouverture" });

    private Task<HttpResponseMessage> CreateLineAsync(string org, string code, params string[] sections) =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/lines",
            new { code, name = "Ligne " + code, effectiveFrom = Iso(Today.AddDays(1)), sections = sections.Select(c => new { code = c, name = "Arrêt " + c }).ToArray(), reason = "Ouverture" });

    private Task<HttpResponseMessage> CreateProductAsync(string org, string code, int durationDays = 30, bool wholeNetwork = true, object[]? lines = null, string? variant = null) =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/products",
            new { code, name = "Produit " + code, durationDays, variant, wholeNetwork, lines, reason = "Lancement" });

    private Task<HttpResponseMessage> PublishGridAsync(string org, int baseVersion, DateOnly effectiveFrom, int fee, params object[] prices) =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/price-grids",
            new { baseVersion, effectiveFrom = Iso(effectiveFrom), newCardFeeMillimes = fee, prices, reason = "Tarifs" });

    private static object Price(string product, string profile, int priceMillimes) => new { productCode = product, profileCode = profile, priceMillimes };

    /// <summary>Organisation avec un profil CIVIL, un profil FREE et un produit réseau.</summary>
    private async Task<string> CatalogOrganizationAsync()
    {
        var org = await CreateOrganizationAsync();
        using (var civil = await CreateProfileAsync(org, "CIVIL", "CIVIL")) Assert.Equal(HttpStatusCode.Created, civil.StatusCode);
        using (var free = await CreateProfileAsync(org, "GRATUIT", "FREE")) Assert.Equal(HttpStatusCode.Created, free.StatusCode);
        using (var product = await CreateProductAsync(org, "RESEAU-30")) Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        return org;
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }

    // ---------------------------------------------------------------- accès

    [Fact]
    public async Task Cat01_TheCatalog_IsForAdministratorsOnly()
    {
        var org = await CatalogOrganizationAsync();
        foreach (var url in new[] { $"/api/organizations/{org}/profiles", $"/api/organizations/{org}/products", $"/api/organizations/{org}/products/RESEAU-30", $"/api/organizations/{org}/profiles/CIVIL/versions" })
        {
            using var anonymous = await _client.SendAsync(Authed(HttpMethod.Get, url, null));
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var terminal = await _client.SendAsync(Authed(HttpMethod.Get, url, JanusApiFactory.TerminalToken));
            Assert.Equal(HttpStatusCode.Forbidden, terminal.StatusCode);
            using var admin = await AdminAsync(HttpMethod.Get, url);
            Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        }
        // Les prix sont des montants : jamais visibles par une borne.
        using var terminalGrid = await _client.SendAsync(Authed(HttpMethod.Get, $"/api/organizations/{org}/price-grids", JanusApiFactory.TerminalToken));
        Assert.Equal(HttpStatusCode.Forbidden, terminalGrid.StatusCode);
        using var terminalWrite = await _client.SendAsync(Authed(HttpMethod.Post, $"/api/organizations/{org}/price-grids", JanusApiFactory.TerminalToken,
            new { baseVersion = 0, effectiveFrom = Iso(Today.AddDays(1)), newCardFeeMillimes = 0, prices = new[] { Price("RESEAU-30", "CIVIL", 1) }, reason = "x" }));
        Assert.Equal(HttpStatusCode.Forbidden, terminalWrite.StatusCode);
    }

    [Fact]
    public async Task Cat02_EachOrganization_HasItsOwnCatalog()
    {
        var orgA = await CatalogOrganizationAsync();
        var orgB = await CreateOrganizationAsync();

        // Les mêmes codes sont libres dans une autre organisation.
        using (var civil = await CreateProfileAsync(orgB, "CIVIL", "CIVIL")) Assert.Equal(HttpStatusCode.Created, civil.StatusCode);
        using (var product = await CreateProductAsync(orgB, "RESEAU-30", 365)) Assert.Equal(HttpStatusCode.Created, product.StatusCode);

        // Une grille de B ne peut citer le profil GRATUIT de A.
        using var grid = await PublishGridAsync(orgB, 0, Today.AddDays(1), 0, Price("RESEAU-30", "GRATUIT", 0));
        Assert.Equal(HttpStatusCode.BadRequest, grid.StatusCode);
        Assert.Equal("profile_not_found", await ErrorAsync(grid));

        using var productA = await AdminAsync(HttpMethod.Get, $"/api/organizations/{orgA}/products/RESEAU-30");
        Assert.Equal(30, (await JsonAsync(productA)).GetProperty("durationDays").GetInt32());
        using var productB = await AdminAsync(HttpMethod.Get, $"/api/organizations/{orgB}/products/RESEAU-30");
        Assert.Equal(365, (await JsonAsync(productB)).GetProperty("durationDays").GetInt32());
        using var unknown = await AdminAsync(HttpMethod.Get, "/api/organizations/NOPE-" + Suffix() + "/profiles");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    // ---------------------------------------------------------------- profils

    [Fact]
    public async Task Cat03_AProfile_ChangesOnlyThroughDatedVersions()
    {
        var org = await CreateOrganizationAsync();
        var tomorrow = Today.AddDays(1);
        using (var school = await CreateProfileAsync(org, "scolaire", "school", "06-30"))
        {
            Assert.Equal(HttpStatusCode.Created, school.StatusCode);
            var body = await JsonAsync(school);
            Assert.Equal("SCOLAIRE", body.GetProperty("profileCode").GetString());
            Assert.Equal("SCHOOL", body.GetProperty("nature").GetString());
            Assert.Equal("06-30", body.GetProperty("endOfYear").GetString());
            Assert.Equal(1, body.GetProperty("version").GetInt32());
        }

        // Fin d'année déplacée au 15 juillet à partir de J+10, puis profil fermé à J+20.
        using (var moved = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/profiles/SCOLAIRE/versions",
                   new { baseVersion = 1, name = "Scolaire", endOfYear = "07-15", effectiveFrom = Iso(Today.AddDays(10)), reason = "Calendrier scolaire" }))
            Assert.Equal(HttpStatusCode.Created, moved.StatusCode);
        using (var closed = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/profiles/SCOLAIRE/versions",
                   new { baseVersion = 2, name = "Scolaire", status = "INACTIVE", endOfYear = "07-15", effectiveFrom = Iso(Today.AddDays(20)), reason = "Fermeture" }))
            Assert.Equal(HttpStatusCode.Created, closed.StatusCode);

        async Task<JsonElement> InEffect(DateOnly day)
        {
            using var resp = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/profiles?day={Iso(day)}");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            return (await JsonAsync(resp)).GetProperty("profiles");
        }
        Assert.Equal(0, (await InEffect(Today)).GetArrayLength());
        Assert.Equal("06-30", (await InEffect(tomorrow))[0].GetProperty("endOfYear").GetString());
        Assert.Equal("07-15", (await InEffect(Today.AddDays(10)))[0].GetProperty("endOfYear").GetString());
        Assert.Equal("INACTIVE", (await InEffect(Today.AddDays(20)))[0].GetProperty("status").GetString());

        using var history = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/profiles/SCOLAIRE/versions");
        Assert.Equal([1, 2, 3], (await JsonAsync(history)).EnumerateArray().Select(v => v.GetProperty("version").GetInt32()));
    }

    [Theory]
    [InlineData("P_1", "CIVIL", null, 1, "invalid_profile_code")]
    [InlineData("P", "STUDENT", null, 1, "invalid_nature")]
    [InlineData("P", "SCHOOL", null, 1, "invalid_end_of_year")]
    [InlineData("P", "UNIVERSITY", "02-29", 1, "invalid_end_of_year")]
    [InlineData("P", "FREE", "06-30", 1, "invalid_end_of_year")]
    [InlineData("P", "CIVIL", null, 0, "effective_from_too_early")]
    public async Task Cat04_InvalidProfiles_AreRefusedWith400(string code, string nature, string? endOfYear, int daysAhead, string expected)
    {
        var org = await CreateOrganizationAsync();
        using var resp = await CreateProfileAsync(org, code, nature, endOfYear, Today.AddDays(daysAhead));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal(expected, await ErrorAsync(resp));
    }

    [Fact]
    public async Task Cat05_ProfileConflicts_AreExplicit_AndConcurrentCreationsKeepOneProfile()
    {
        var org = await CreateOrganizationAsync();
        var creations = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CreateProfileAsync(org, "CIVIL", "CIVIL")));
        Assert.Equal(1, creations.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var r in creations.Where(r => r.StatusCode != HttpStatusCode.Created))
            Assert.Equal("profile_code_taken", await ErrorAsync(r));
        foreach (var r in creations) r.Dispose();

        var publications = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/profiles/CIVIL/versions",
            new { baseVersion = 1, name = "Civil " + i, effectiveFrom = Iso(Today.AddDays(2 + i)), reason = "Renommage" })));
        Assert.Equal(1, publications.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var r in publications.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal("stale_version", await ErrorAsync(r));
        }
        foreach (var r in publications) r.Dispose();

        using var missing = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/profiles/ABSENT/versions",
            new { baseVersion = 1, name = "x", effectiveFrom = Iso(Today.AddDays(1)), reason = "x" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("profile_not_found", await ErrorAsync(missing));
    }

    // ---------------------------------------------------------------- produits

    [Fact]
    public async Task Cat06_AProductPerimeter_IsCheckedAgainstTheLatestPublishedLine()
    {
        var org = await CreateOrganizationAsync();
        using (var line = await CreateLineAsync(org, "264", "S01", "S02", "S03")) Assert.Equal(HttpStatusCode.Created, line.StatusCode);

        using (var partial = await CreateProductAsync(org, "L264-7", 7, false, [new { lineCode = "264", sectionCodes = TwoSections }], "sundays_and_holidays"))
        {
            Assert.Equal(HttpStatusCode.Created, partial.StatusCode);
            var body = await JsonAsync(partial);
            Assert.Equal("SUNDAYS_AND_HOLIDAYS", body.GetProperty("variant").GetString());
            Assert.False(body.GetProperty("wholeNetwork").GetBoolean());
            Assert.Equal(["S01", "S02"], body.GetProperty("lines")[0].GetProperty("sectionCodes").EnumerateArray().Select(s => s.GetString()));
        }
        using (var wholeLine = await CreateProductAsync(org, "L264-30", 30, false, [new { lineCode = "264" }]))
            Assert.Equal(3, (await JsonAsync(wholeLine)).GetProperty("lines")[0].GetProperty("sectionCodes").GetArrayLength());

        // Ligne fermée dans sa dernière version publiée (même à effet futur) : plus de nouveau produit dessus.
        using (var close = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/lines/264/versions",
                   new { baseVersion = 1, name = "Ligne 264", status = "INACTIVE", effectiveFrom = Iso(Today.AddDays(5)), sections = Array.Empty<object>(), reason = "Fermeture" }))
            Assert.Equal(HttpStatusCode.Created, close.StatusCode);

        foreach (var (code, lines, expected) in new (string, object[], string)[]
                 {
                     ("P1", [new { lineCode = "264" }], "perimeter_line_inactive"),
                     ("P2", [new { lineCode = "999" }], "perimeter_line_not_found"),
                     ("P3", [], "invalid_perimeter")
                 })
        {
            using var resp = await CreateProductAsync(org, code, 30, false, lines);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            Assert.Equal(expected, await ErrorAsync(resp));
        }
        using (var badDuration = await CreateProductAsync(org, "P4", 31))
            Assert.Equal("invalid_duration", await ErrorAsync(badDuration));
        using (var taken = await CreateProductAsync(org, "L264-7"))
        {
            Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
            Assert.Equal("product_code_taken", await ErrorAsync(taken));
        }
        using var list = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/products");
        Assert.Equal(["L264-30", "L264-7"], (await JsonAsync(list)).EnumerateArray().Select(p => p.GetProperty("code").GetString()));
    }

    // ---------------------------------------------------------------- grilles de prix

    [Fact]
    public async Task Cat07_PriceGrids_AreVersioned_AndNeverApplyToAStartedDay()
    {
        var org = await CatalogOrganizationAsync();
        var tomorrow = Today.AddDays(1);

        using (var none = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/price-grids?day={Iso(tomorrow)}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
            Assert.Equal("price_grid_not_found", await ErrorAsync(none));
        }
        using (var today = await PublishGridAsync(org, 0, Today, 5_000, Price("RESEAU-30", "CIVIL", 60_000)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, today.StatusCode);
            Assert.Equal("effective_from_too_early", await ErrorAsync(today));
        }
        using (var v1 = await PublishGridAsync(org, 0, tomorrow, 5_000, Price("reseau-30", "civil", 60_000), Price("RESEAU-30", "GRATUIT", 0)))
        {
            Assert.Equal(HttpStatusCode.Created, v1.StatusCode);
            Assert.Equal(1, (await JsonAsync(v1)).GetProperty("version").GetInt32());
        }
        using (var v2 = await PublishGridAsync(org, 1, Today.AddDays(30), 6_000, Price("RESEAU-30", "CIVIL", 65_000)))
            Assert.Equal(HttpStatusCode.Created, v2.StatusCode);

        async Task<JsonElement> On(DateOnly day)
        {
            using var resp = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/price-grids?day={Iso(day)}");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            return await JsonAsync(resp);
        }
        var first = await On(Today.AddDays(29));
        Assert.Equal(1, first.GetProperty("version").GetInt32());
        Assert.Equal(5_000, first.GetProperty("newCardFeeMillimes").GetInt32());
        Assert.Equal([("RESEAU-30", "CIVIL", 60_000), ("RESEAU-30", "GRATUIT", 0)], first.GetProperty("prices").EnumerateArray()
            .Select(p => (p.GetProperty("productCode").GetString(), p.GetProperty("profileCode").GetString(), p.GetProperty("priceMillimes").GetInt32())));
        var second = await On(Today.AddDays(30));
        Assert.Equal(2, second.GetProperty("version").GetInt32());
        Assert.Equal(65_000, second.GetProperty("prices")[0].GetProperty("priceMillimes").GetInt32());

        // Le jour où la grille 2 entre en vigueur, elle ne peut plus être remplacée pour ce jour-là.
        _factory.SimulatedTime.SetUtcNow(Clock.StartOf(Today.AddDays(30)).AddHours(9).ToUniversalTime());
        using (var retro = await PublishGridAsync(org, 2, Today, 1_000, Price("RESEAU-30", "CIVIL", 1_000)))
            Assert.Equal("effective_from_too_early", await ErrorAsync(retro));
        using var byVersion = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/price-grids/1");
        Assert.Equal(60_000, (await JsonAsync(byVersion)).GetProperty("prices")[0].GetProperty("priceMillimes").GetInt32());
        using var missing = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/price-grids/9");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Theory]
    [InlineData("RESEAU-30", "GRATUIT", 1, 0, "free_profile_price")]
    [InlineData("RESEAU-30", "CIVIL", -1, 0, "invalid_price")]
    [InlineData("RESEAU-30", "CIVIL", 1_000_001, 0, "invalid_price")]
    [InlineData("RESEAU-30", "CIVIL", 1, 1_000_001, "invalid_card_fee")]
    [InlineData("RESEAU-30", "CIVIL", 1, -1, "invalid_card_fee")]
    [InlineData("ABSENT", "CIVIL", 1, 0, "product_not_found")]
    [InlineData("RESEAU-30", "ABSENT", 1, 0, "profile_not_found")]
    public async Task Cat08_InvalidGrids_AreRefusedWith400(string product, string profile, int price, int fee, string expected)
    {
        var org = await CatalogOrganizationAsync();
        using var resp = await PublishGridAsync(org, 0, Today.AddDays(1), fee, Price(product, profile, price));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal(expected, await ErrorAsync(resp));
    }

    [Fact]
    public async Task Cat09_AGrid_PricesOnlyProfilesActiveOnItsEffectiveDay_AndEachPairOnce()
    {
        var org = await CatalogOrganizationAsync();
        using (var close = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/profiles/CIVIL/versions",
                   new { baseVersion = 1, name = "Civil", status = "INACTIVE", effectiveFrom = Iso(Today.AddDays(10)), reason = "Fermeture" }))
            Assert.Equal(HttpStatusCode.Created, close.StatusCode);
        using (var late = await CreateProfileAsync(org, "TARDIF", "CIVIL", null, Today.AddDays(5)))
            Assert.Equal(HttpStatusCode.Created, late.StatusCode);

        using (var closed = await PublishGridAsync(org, 0, Today.AddDays(10), 0, Price("RESEAU-30", "CIVIL", 1)))
            Assert.Equal("profile_not_active", await ErrorAsync(closed));
        using (var notYet = await PublishGridAsync(org, 0, Today.AddDays(4), 0, Price("RESEAU-30", "TARDIF", 1)))
            Assert.Equal("profile_not_active", await ErrorAsync(notYet));
        using (var twice = await PublishGridAsync(org, 0, Today.AddDays(1), 0, Price("RESEAU-30", "CIVIL", 1), Price("RESEAU-30", "CIVIL", 2)))
            Assert.Equal("duplicate_price", await ErrorAsync(twice));
        using (var ok = await PublishGridAsync(org, 0, Today.AddDays(5), 0, Price("RESEAU-30", "TARDIF", 1), Price("RESEAU-30", "CIVIL", 2)))
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    [Fact]
    public async Task Cat10_ConcurrentGridPublications_OnTheSameBase_OnlyOneSucceeds()
    {
        var org = await CatalogOrganizationAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => PublishGridAsync(org, 0, Today.AddDays(1 + i), 1_000 * i, Price("RESEAU-30", "CIVIL", 10_000 + i))));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var r in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            var body = await JsonAsync(r);
            Assert.Equal("stale_version", body.GetProperty("error").GetString());
            Assert.Equal(1, body.GetProperty("currentVersion").GetInt32());
        }
        foreach (var r in responses) r.Dispose();

        using var db = _factory.CreateDbContext();
        var orgId = await db.Organizations.Where(o => o.Code == org).Select(o => o.Id).SingleAsync();
        Assert.Equal([1], await db.PriceGrids.Where(g => g.OrganizationId == orgId).Select(g => g.Version).ToListAsync());
        Assert.Equal(1, await db.PriceGridEntries.CountAsync(e => e.OrganizationId == orgId));
    }

    // ---------------------------------------------------------------- base de données

    [Fact]
    public async Task Cat11_CatalogTables_AreAppendOnly_ForTheRuntimeRole_AndProtectedByTriggers()
    {
        var org = await CatalogOrganizationAsync();
        using (var line = await CreateLineAsync(org, "3", "S01")) Assert.Equal(HttpStatusCode.Created, line.StatusCode);
        using (var product = await CreateProductAsync(org, "L3", 30, false, [new { lineCode = "3" }])) Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        using (var grid = await PublishGridAsync(org, 0, Today.AddDays(1), 0, Price("RESEAU-30", "CIVIL", 1))) Assert.Equal(HttpStatusCode.Created, grid.StatusCode);

        foreach (var table in CatalogTables)
        {
            // Nom de table issu d'une liste fixe du test.
            var updateSql = string.Concat("UPDATE \"", table, "\" SET \"OrganizationId\" = \"OrganizationId\"");
            var deleteSql = string.Concat("DELETE FROM \"", table, "\"");

            using var runtime = _factory.CreateDbContext();
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => runtime.Database.ExecuteSqlRawAsync(updateSql))).SqlState);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => runtime.Database.ExecuteSqlRawAsync(deleteSql))).SqlState);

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

        var runtimeUser = new NpgsqlConnectionStringBuilder(_factory.RuntimeConnectionString).Username;
        var tableList = string.Join(", ", CatalogTables.Select(t => "'" + t + "'"));
        var updatable = await ScalarAsync(_factory.MigrationConnectionString,
            "SELECT count(*) FROM information_schema.column_privileges WHERE privilege_type = 'UPDATE' AND grantee = '" + runtimeUser + "' AND table_name IN (" + tableList + ")");
        Assert.Equal(0L, Convert.ToInt64(updatable, CultureInfo.InvariantCulture));
        var triggers = await ScalarAsync(_factory.MigrationConnectionString,
            "SELECT count(*) FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE NOT t.tgisinternal AND t.tgenabled = 'O' AND c.relname IN (" + tableList + ")");
        Assert.Equal(12L, Convert.ToInt64(triggers, CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Cat12_TheDatabase_KeepsPricesInTheirOrganization_AndRefusesInvalidAmounts()
    {
        var orgA = await CatalogOrganizationAsync();
        var orgB = await CatalogOrganizationAsync();
        using (var grid = await PublishGridAsync(orgB, 0, Today.AddDays(1), 0, Price("RESEAU-30", "CIVIL", 1))) Assert.Equal(HttpStatusCode.Created, grid.StatusCode);

        // Un prix de la grille de B qui cite le produit de A est refusé par la clé étrangère composite.
        var crossSql = $"""
            INSERT INTO "PriceGridEntries" ("OrganizationId", "PriceGridId", "ProductId", "ProfileId", "PriceMillimes")
            SELECT g."OrganizationId", g."Id", pa."Id", pr."Id", 1
            FROM "PriceGrids" g JOIN "Organizations" b ON b."Id" = g."OrganizationId" AND b."Code" = '{orgB}'
            JOIN "Profiles" pr ON pr."OrganizationId" = b."Id" AND pr."Code" = 'GRATUIT'
            CROSS JOIN "Products" pa JOIN "Organizations" a ON a."Id" = pa."OrganizationId" AND a."Code" = '{orgA}'
            """;
        Assert.Equal("23503", (await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync(_factory.RuntimeConnectionString, crossSql))).SqlState);

        // Les contraintes CHECK doublent le plafond de 1 000 TND et la fin d'année.
        var priceSql = $"""
            INSERT INTO "PriceGridEntries" ("OrganizationId", "PriceGridId", "ProductId", "ProfileId", "PriceMillimes")
            SELECT g."OrganizationId", g."Id", p."Id", pr."Id", {PriceGridRules.MaxAmountMillimes + 1}
            FROM "PriceGrids" g JOIN "Organizations" b ON b."Id" = g."OrganizationId" AND b."Code" = '{orgB}'
            JOIN "Products" p ON p."OrganizationId" = b."Id" JOIN "Profiles" pr ON pr."OrganizationId" = b."Id" AND pr."Code" = 'GRATUIT'
            """;
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync(_factory.RuntimeConnectionString, priceSql))).SqlState);
        var endOfYearSql = $"""
            INSERT INTO "ProfileVersions" ("OrganizationId", "ProfileId", "Version", "EffectiveFrom", "Status", "Name", "EndOfYearMonth", "EndOfYearDay", "Reason", "CreatedBy", "CreatedAt")
            SELECT p."OrganizationId", p."Id", 9, DATE '2099-01-01', 'ACTIVE', 'x', 2, 29, 'x', 'x', now()
            FROM "Profiles" p JOIN "Organizations" b ON b."Id" = p."OrganizationId" AND b."Code" = '{orgB}' WHERE p."Code" = 'CIVIL'
            """;
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync(_factory.RuntimeConnectionString, endOfYearSql))).SqlState);
    }

    // ---------------------------------------------------------------- démonstration

    [Fact]
    public async Task Cat13_InDevelopment_TheDemoOrganization_HasAFictionalCatalog_AndTheOfficialFixedHolidays()
    {
        var demo = OrganizationDefaults.DemoOrganizationCode;
        using (var profiles = await AdminAsync(HttpMethod.Get, $"/api/organizations/{demo}/profiles"))
        {
            var list = (await JsonAsync(profiles)).GetProperty("profiles").EnumerateArray().ToList();
            Assert.Equal(DemoCatalogSeeder.DemoProfiles.Select(p => p.Code).Order(StringComparer.Ordinal), list.Select(p => p.GetProperty("profileCode").GetString()));
            Assert.All(DemoCatalogSeeder.DemoProfiles, p => Assert.True(NetworkCodes.IsValid(p.Code), p.Code));
            Assert.All(list, p => Assert.Contains("fictives", p.GetProperty("reason").GetString(), StringComparison.Ordinal));
        }
        using (var products = await AdminAsync(HttpMethod.Get, $"/api/organizations/{demo}/products"))
        {
            var list = (await JsonAsync(products)).EnumerateArray().ToDictionary(p => p.GetProperty("code").GetString()!);
            Assert.Equal(DemoCatalogSeeder.DemoProducts.Count, list.Count);
            Assert.True(list["RESEAU-365"].GetProperty("wholeNetwork").GetBoolean());
            Assert.Equal("SUNDAYS_AND_HOLIDAYS", list["L3-DIM-30"].GetProperty("variant").GetString());
            Assert.Equal("4", list["L4-30"].GetProperty("lines")[0].GetProperty("lineCode").GetString());
        }
        using (var grid = await AdminAsync(HttpMethod.Get, $"/api/organizations/{demo}/price-grids"))
        {
            Assert.Equal(HttpStatusCode.OK, grid.StatusCode);
            var body = await JsonAsync(grid);
            Assert.Equal(DemoCatalogSeeder.DemoNewCardFeeMillimes, body.GetProperty("newCardFeeMillimes").GetInt32());
            var prices = body.GetProperty("prices").EnumerateArray().ToList();
            Assert.Equal(DemoCatalogSeeder.DemoProducts.Count * DemoCatalogSeeder.DemoProfiles.Count, prices.Count);
            Assert.All(prices.Where(p => p.GetProperty("profileCode").GetString()!.StartsWith("GRAT-", StringComparison.Ordinal)),
                p => Assert.Equal(0, p.GetProperty("priceMillimes").GetInt32()));
        }

        // Jours fériés fixes officiels : huit par an, le 14 janvier n'en fait plus partie (décret 2021-223).
        using var holidays = await AdminAsync(HttpMethod.Get, $"/api/organizations/{demo}/holidays");
        var days = (await JsonAsync(holidays)).GetProperty("holidays").EnumerateArray()
            .Select(h => DateOnly.ParseExact(h.GetProperty("day").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList();
        var nextYear = Today.Year + 1;
        Assert.Equal(
            [D(nextYear, 1, 1), D(nextYear, 3, 20), D(nextYear, 4, 9), D(nextYear, 5, 1), D(nextYear, 7, 25), D(nextYear, 8, 13), D(nextYear, 10, 15), D(nextYear, 12, 17)],
            days.Where(d => d.Year == nextYear));
        Assert.DoesNotContain(days, d => d is { Month: 1, Day: 14 });
        using var journal = await AdminAsync(HttpMethod.Get, $"/api/organizations/{demo}/holidays/events");
        Assert.Contains((await JsonAsync(journal)).EnumerateArray(), e => e.GetProperty("reason").GetString() == DemoNetworkSeeder.FixedHolidaysSource);
        Assert.Contains("2021-223", DemoNetworkSeeder.FixedHolidaysSource, StringComparison.Ordinal);
    }

    private static DateOnly D(int year, int month, int day) => new(year, month, day);
}
