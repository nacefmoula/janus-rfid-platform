using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Features.Demo;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Une société complète pour les tests du back-office : lignes, tarifs, onze semaines de ventes signées, passages, caisses, banque et
/// mois fermés, écrits par le même code que la démonstration. L'heure de la plateforme est fixée au jeudi 12 mars 2026, 9 h.
/// </summary>
public sealed class DemoOrganization : IAsyncLifetime
{
    /// <summary>Les tests qui se connectent beaucoup ne doivent pas être freinés.</summary>
    private static readonly Dictionary<string, string?> Limits = new()
    {
        ["RateLimiting:AdminPermitLimit"] = "100000", ["RateLimiting:AnonymousPermitLimit"] = "100000", ["RateLimiting:SessionPermitLimit"] = "100000"
    };
    private readonly Dictionary<string, HttpClient> _browsers = new(StringComparer.Ordinal);

    public static ServiceDayClock Clock { get; } = ServiceDayClock.Default();
    public static DateOnly Today { get; } = new(2026, 3, 12);
    public static DateOnly FirstDay { get; } = Today.AddDays(1 - Size.Days);
    public static DateTimeOffset Now { get; } = Clock.StartOf(Today).AddHours(6).ToUniversalTime();
    private static DemoActivitySize Size => new(Days: 75, PassagesPerDay: 45, Cards: 90);

    public JanusApiFactory Factory { get; } = new();
    /// <summary>Ventes et passages d'une saison. Une seule société par base peut les avoir : les numéros des cartes d'essai sont toujours les mêmes.</summary>
    public bool WithActivity { get; init; } = true;
    public string Code { get; } = "OFFICE-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    public int Id { get; private set; }
    public string Base => $"/api/organizations/{Code}";

    public async Task InitializeAsync()
    {
        foreach (var (key, value) in Limits)
            Factory.ExtraSettings[key] = value;
        Factory.ExtraSettings["OnlineSales:OrganizationCode"] = Code;
        Factory.SimulatedTime.SetUtcNow(Clock.StartOf(FirstDay.AddDays(-2)).AddHours(6).ToUniversalTime());
        using var admin = Factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        async Task CreateAsync(string url, object body)
        {
            using var response = await admin.PostAsJsonAsync(url, body);
            Assert.True(response.StatusCode == HttpStatusCode.Created, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }
        await CreateAsync("/api/organizations", new { code = Code, name = "Back-office " + Code });
        var from = Iso(FirstDay.AddDays(-1));
        await CreateAsync(Base + "/lines", new
        {
            code = "4", name = "Ligne 4", effectiveFrom = from, reason = "Ouverture", mode = "METRO", color = "#0f7b3c",
            sections = new[] { new { code = "BARCELONE", name = "Place de Barcelone" }, new { code = "BARDO", name = "Bardo" } }
        });
        foreach (var (code, nature, name, endOfYear) in DemoCatalogSeeder.DemoProfiles)
            await CreateAsync(Base + "/profiles", new { code, nature, name, endOfYear = endOfYear is { } e ? $"{e.Month:00}-{e.Day:00}" : null, effectiveFrom = from, reason = "Ouverture" });
        foreach (var (code, name, days, variant, _) in DemoCatalogSeeder.DemoProducts)
            await CreateAsync(Base + "/products", new { code, name, durationDays = days, variant, wholeNetwork = true, reason = "Ouverture" });
        await CreateAsync(Base + "/price-grids", new
        {
            baseVersion = 0, effectiveFrom = from, newCardFeeMillimes = 5_000, reason = "Tarifs",
            prices = DemoCatalogSeeder.DemoPrices.SelectMany(p => new[]
            {
                new { productCode = p.Key, profileCode = "CIVIL", priceMillimes = p.Value.Civil }, new { productCode = p.Key, profileCode = "SCOLAIRE", priceMillimes = p.Value.School },
                new { productCode = p.Key, profileCode = "UNIVERSITAIRE", priceMillimes = p.Value.University }, new { productCode = p.Key, profileCode = "GRAT-MILITAIRE", priceMillimes = 0 },
                new { productCode = p.Key, profileCode = "GRAT-HANDICAP", priceMillimes = 0 }
            }).ToArray()
        });

        await using var db = Factory.CreateDbContext();
        Id = await db.Organizations.Where(o => o.Code == Code).Select(o => o.Id).SingleAsync();
        Factory.SimulatedTime.SetUtcNow(Now);
        if (!WithActivity)
            return;
        var (sales, passages) = await DemoActivitySeeder.WriteAsync(db, Clock, Now, Size, Id);
        Assert.True(sales > 200 && passages > 1500, $"{sales} ventes, {passages} passages");
        Assert.Equal((0, 0), await DemoActivitySeeder.WriteAsync(db, Clock, Now, Size, Id));
    }

    public async Task DisposeAsync()
    {
        foreach (var browser in _browsers.Values)
            browser.Dispose();
        // Les codes d'équipement sont uniques pour toute la plateforme et ne changent jamais : le propriétaire lève la protection le temps
        // de rendre ceux de la démonstration à la prochaine exécution.
        await OwnerAsync($"""
            BEGIN;
            ALTER TABLE "Terminals" DISABLE TRIGGER trg_protect_terminal_identity;
            UPDATE "Terminals" SET "Code" = 'ANCIEN-' || "Id" WHERE "OrganizationId" = {Id};
            ALTER TABLE "Terminals" ENABLE TRIGGER trg_protect_terminal_identity;
            COMMIT;
            """);
        await Factory.DisposeAsync();
    }

    public static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Personne connectée de cette société, une par rôle.</summary>
    public async Task<HttpClient> AsAsync(string role)
    {
        if (!_browsers.TryGetValue(role, out var browser))
            _browsers[role] = browser = await AccountSessionClient.SignInAsAsync(Factory, role, Id);
        return browser;
    }

    /// <summary>Lit une réponse et vérifie son code.</summary>
    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK, string? error = null)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"{response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {text}");
            using var document = JsonDocument.Parse(text);
            if (error is not null)
                Assert.Equal(error, document.RootElement.GetProperty("error").GetString());
            return document.RootElement.Clone();
        }
    }

    /// <summary>Exécute un ordre SQL avec les droits du propriétaire, que l'application n'a jamais.</summary>
    public async Task OwnerAsync(string sql)
    {
        await using var owner = new NpgsqlConnection(Factory.MigrationConnectionString);
        await owner.OpenAsync();
        await using var command = new NpgsqlCommand(sql, owner);
        await command.ExecuteNonQueryAsync();
    }
}
