using Janus.Api.Infrastructure.ErrorHandling;
using Npgsql;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Janus.Api.Tests;

/// <summary>
/// LOT-3A — Correctifs de robustesse :
/// - FIN-05 : tarif obligatoire au démarrage (fail-fast) ;
/// - INP-01 : bornes d'entrée alignées sur le schéma (400 au lieu de 500) ;
/// - TIME-01 : horodatage d'audit issu du TimeProvider injecté (testable, déterministe) ;
/// - SDAY-01 (lot 7.0b) : fuseau et heure de fin de la journée de service vérifiés au démarrage.
/// </summary>
public class InputAndConfigurationRobustnessTests : IAsyncLifetime
{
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

    private static string NewUid() => "04RB" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private static HttpRequestMessage Upsert(string uid, object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Put, $"/api/cards/{uid}") { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        return req;
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
    }

    /// <summary>Carte sans solde (lot 7.3b : une carte naît d'une vente au guichet, plus d'un PUT).</summary>
    private async Task<string> CreateCardAsync()
    {
        var uid = NewUid();
        using var db = _factory.CreateDbContext();
        db.Cards.Add(new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = uid, Status = CardStatus.Active, Label = "Carte " + uid });
        await db.SaveChangesAsync();
        return uid;
    }

    /// <summary>Configuration de production valide en tout point, complétée ou modifiée par <paramref name="extra"/>.</summary>
    private static WebApplicationFactory<Program> ProductionFactory(IReadOnlyDictionary<string, string?>? extra = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Database:SkipMigration"] = "true",
            ["ConnectionStrings:JanusDb"] = $"Host=localhost;Port=5433;Database=janus_db;Username=janus_runtime;Password=prod-rt-{Guid.NewGuid():N}",
            ["ConnectionStrings:MigrationDb"] = "",
            ["TerminalAuth:DemoToken"] = "prod-t1-" + Guid.NewGuid().ToString("N"),
            ["TerminalAuth:Terminal2Token"] = "prod-t2-" + Guid.NewGuid().ToString("N"),
            ["AdminAuth:DemoToken"] = "prod-adm-" + Guid.NewGuid().ToString("N"),
            ["Accounts:SecretKey"] = JanusApiFactory.AccountsSecretKey,
            ["EquipmentTls:Required"] = "false",
            ["MetricsAuth:ScrapeToken"] = "prod-scr-" + Guid.NewGuid().ToString("N"),
            // Lot 7.2c : pas de passage de purge au démarrage (aucune base derrière ces fabriques).
            ["Holders:PurgeIntervalHours"] = "0"
        };
        foreach (var (key, value) in extra ?? new Dictionary<string, string?>())
            values[key] = value;

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(values));
        });
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("1500", "true", "30")]
    [InlineData("abc", "maybe", "-1")]
    [InlineData("0", "false", "0")]
    public void R6_Startup_IgnoresTheRemovedFareAndAntiPassbackSettings(string? fare, string? apbEnabled, string? apbWindow)
    {
        // Lot 7.3b (ADR-010, R6) : le débit en ligne est retiré ; Fare:* et AntiPassback:* ne sont plus lues, ni exigées ni
        // validées, pour ne pas casser un ancien .env.
        using var factory = ProductionFactory(new Dictionary<string, string?>
        {
            ["Fare:AmountMillimes"] = fare,
            ["AntiPassback:Enabled"] = apbEnabled,
            ["AntiPassback:WindowSeconds"] = apbWindow,
        });

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Theory]
    [InlineData("Accounts:SecretKey", null)]
    [InlineData("Accounts:SecretKey", " ")]
    [InlineData("Accounts:SecretKey", "pas du base64")]
    [InlineData("Accounts:SecretKey", "AAAA")]
    [InlineData("Accounts:SecondFactorRequired", "false")]
    [InlineData("Accounts:DemoPassword", "demo-grand-tunis-2026")]
    public void ACC28_ProductionStartup_RefusesAWeakAccountConfiguration(string key, string? value)
    {
        using var factory = ProductionFactory(new Dictionary<string, string?> { [key] = value });
        Assert.Contains(key, Assert.ThrowsAny<Exception>(() => factory.CreateClient()).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACC29_Production_HasNoDemoAccountsRoute()
    {
        using var factory = ProductionFactory();
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync("/api/session/demo-accounts")).StatusCode);
    }

    [Theory]
    [InlineData("Mars/Olympus_Mons", null, "ServiceDay:TimeZone")]
    [InlineData("Not a zone", null, "ServiceDay:TimeZone")]
    [InlineData(null, "07:00", "ServiceDay:EndTime")]
    [InlineData(null, "3h", "ServiceDay:EndTime")]
    [InlineData(null, "24:00", "ServiceDay:EndTime")]
    [InlineData(null, "03:00:00", "ServiceDay:EndTime")]
    public void SDAY01_Startup_RejectsAnUnknownTimeZoneOrAnInvalidEndTime(string? zone, string? endTime, string expectedKey)
    {
        using var factory = ProductionFactory(new Dictionary<string, string?>
        {
            ["ServiceDay:TimeZone"] = zone,
            ["ServiceDay:EndTime"] = endTime,
        });

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(expectedKey, ex.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("Africa/Tunis", "03:00")]
    [InlineData("Europe/Paris", "00:00")]
    [InlineData("UTC", "06:00")]
    public void SDAY01_Startup_AcceptsTheDefaultsOrAValidZoneAndEndTime(string? zone, string? endTime)
    {
        using var factory = ProductionFactory(new Dictionary<string, string?>
        {
            ["ServiceDay:TimeZone"] = zone,
            ["ServiceDay:EndTime"] = endTime,
        });

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Theory]
    [InlineData("29", null, "Holders:RetentionDays")]
    [InlineData("3651", null, "Holders:RetentionDays")]
    [InlineData("-365", null, "Holders:RetentionDays")]
    [InlineData("un an", null, "Holders:RetentionDays")]
    [InlineData(null, "169", "Holders:PurgeIntervalHours")]
    [InlineData(null, "-1", "Holders:PurgeIntervalHours")]
    [InlineData(null, "1.5", "Holders:PurgeIntervalHours")]
    public void RET01_Startup_RejectsARetentionOrAPurgeIntervalOutOfBounds(string? days, string? hours, string expectedKey)
    {
        using var factory = ProductionFactory(new Dictionary<string, string?>
        {
            ["Holders:RetentionDays"] = days,
            ["Holders:PurgeIntervalHours"] = hours ?? "0",
        });

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(expectedKey, ex.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, 365)]
    [InlineData("30", 30)]
    [InlineData("3650", 3650)]
    public void RET01_Startup_AcceptsTheDefaultOrABoundedRetention(string? days, int expected)
    {
        using var factory = ProductionFactory(new Dictionary<string, string?> { ["Holders:RetentionDays"] = days });

        using var client = factory.CreateClient();

        Assert.Equal(expected, factory.Services.GetRequiredService<Janus.Api.Configuration.HolderRetentionSettings>().RetentionDays);
        Assert.Equal(365, Janus.Api.Configuration.HolderRetentionConfiguration.Read(new ConfigurationBuilder().Build()).RetentionDays);
        Assert.Equal(24, Janus.Api.Configuration.HolderRetentionConfiguration.Read(new ConfigurationBuilder().Build()).PurgeIntervalHours);
    }

    [Fact]
    public void SDAY01_TheDefaultServiceDay_IsTunisEndingAt3()
    {
        var clock = Janus.Api.Configuration.ServiceDayConfiguration.Read(new ConfigurationBuilder().Build());

        Assert.Equal(("Africa/Tunis", TimeSpan.FromHours(3)), (clock.TimeZone.Id, clock.EndTime));
        // 2 h 30 à Tunis (1 h 30 UTC) le 8 : encore la journée du 7 ; 3 h 00 à Tunis : journée du 8.
        Assert.Equal(new DateOnly(2026, 12, 7), clock.ServiceDayOf(new DateTimeOffset(2026, 12, 8, 1, 30, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 12, 8), clock.ServiceDayOf(new DateTimeOffset(2026, 12, 8, 2, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public async Task INP01_Update_LabelTooLong_Returns400_AndChangesNothing()
    {
        var uid = await CreateCardAsync();

        using var resp = await _client.SendAsync(Upsert(uid, new { label = new string('L', 121), reason = "robustness" }));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("invalid_label", await ReadErrorCodeAsync(resp));

        using var db = _factory.CreateDbContext();
        Assert.Equal("Carte " + uid, (await db.Cards.AsNoTracking().SingleAsync(c => c.Uid == uid)).Label);
        Assert.False(await db.CardAuditLogs.AnyAsync(a => a.CardUid == uid));
    }

    [Fact]
    public async Task INP01_Update_LabelAtMaxLength_IsAccepted()
    {
        var uid = await CreateCardAsync();

        using var resp = await _client.SendAsync(Upsert(uid, new { label = new string('L', 120), reason = "robustness" }));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task INP01_Update_ReasonTooLong_Returns400_AndLeavesTheCardUntouched()
    {
        var uid = await CreateCardAsync();

        using var resp = await _client.SendAsync(Upsert(uid, new { status = "Revoked", reason = new string('R', 257) }));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("invalid_reason", await ReadErrorCodeAsync(resp));

        using var db = _factory.CreateDbContext();
        var card = await db.Cards.AsNoTracking().SingleAsync(c => c.Uid == uid);
        Assert.Equal(CardStatus.Active, card.Status);
        Assert.False(await db.CardAuditLogs.AnyAsync(a => a.CardUid == uid));
    }

    [Fact]
    public async Task INP01_GetCard_UidTooLong_Returns400()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/cards/{new string('A', 65)}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);

        using var resp = await _client.SendAsync(req);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("invalid_uid", await ReadErrorCodeAsync(resp));
    }

    [Fact]
    public async Task TIME01_AuditTimestamp_ComesFromInjectedTimeProvider()
    {
        var fixedInstant = new DateTimeOffset(2030, 1, 15, 8, 30, 0, TimeSpan.Zero);
        _factory.SimulatedTime.SetUtcNow(fixedInstant);
        var uid = await CreateCardAsync();

        using var resp = await _client.SendAsync(Upsert(uid, new { label = "Horloge", reason = "clock" }));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var db = _factory.CreateDbContext();
        var audit = await db.CardAuditLogs.AsNoTracking().SingleAsync(a => a.CardUid == uid);
        Assert.Equal(fixedInstant, audit.CreatedAt.ToUniversalTime());
    }

    [Theory]
    [InlineData("53100", true)]  // plus de mémoire partagée ou de disque
    [InlineData("53300", true)]  // trop de connexions
    [InlineData("57P01", true)]  // arrêt demandé par l'opérateur
    [InlineData("57P03", true)]  // démarrage en cours
    [InlineData("55P03", true)]  // verrou
    [InlineData("57014", true)]  // instruction trop longue
    [InlineData("23505", false)] // doublon : une erreur de programme, à voir
    [InlineData("42501", false)] // droit manquant : idem
    public void OnlyAPassingOutageOfTheDatabase_IsToBeTriedAgain(string sqlState, bool passing)
    {
        var refused = new PostgresException("refused", "ERROR", "ERROR", sqlState);
        Assert.Equal(passing, ExceptionHandlingExtensions.IsDatabaseUnavailable(refused));
        Assert.Equal(passing, ExceptionHandlingExtensions.IsDatabaseUnavailable(new InvalidOperationException("wrapped", refused)));
        Assert.True(ExceptionHandlingExtensions.IsDatabaseUnavailable(new NpgsqlException("connection refused")));
        Assert.False(ExceptionHandlingExtensions.IsDatabaseUnavailable(new InvalidOperationException("other")));
    }
}
