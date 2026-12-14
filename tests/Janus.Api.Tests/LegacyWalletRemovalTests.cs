using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.3b — Retrait du porte-monnaie (ADR-010 §10.4, R1 à R3 et R9) : routes de débit en ligne et de recharge retirées
/// (404), PUT d'une carte limité au statut et au libellé d'une carte existante (400 wallet_removed, 404 card_not_found),
/// réponses sans montant, aucune écriture au journal, plus de cartes de démonstration à solde.
/// </summary>
public sealed class LegacyWalletRemovalTests : IAsyncLifetime
{
    private readonly JanusApiFactory _factory = new();
    private WebApplicationFactory<Program> _app = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _app = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimiting:AdminPermitLimit"] = "10000",
            ["RateLimiting:AnonymousPermitLimit"] = "10000",
            ["RateLimiting:CardsReadPermitLimit"] = "10000",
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

    private static string NewUid() => "04WR" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    private Task<HttpResponseMessage> PutCardAsync(string uid, object body) => SendAsync(HttpMethod.Put, $"/api/cards/{uid}", JanusApiFactory.AdminToken, body);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage resp)
    {
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage resp) =>
        (await JsonAsync(resp)).TryGetProperty("error", out var e) ? e.GetString() : null;

    private async Task<string> CreateCardAsync()
    {
        var uid = NewUid();
        using var db = _factory.CreateDbContext();
        db.Cards.Add(new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = uid, Status = CardStatus.Active, Label = "Carte " + uid });
        await db.SaveChangesAsync();
        return uid;
    }

    // ---------------------------------------------------------------- routes retirées (R1)

    [Fact]
    public async Task Wr01_TheOnlineDebitRoute_IsRemoved_ForTerminalsAndAdmins()
    {
        var uid = await CreateCardAsync();
        var body = new { eventId = Guid.NewGuid(), cardUid = uid, occurredAt = DateTimeOffset.UtcNow, eventType = "TRANSPORT_VALIDATION" };

        foreach (var token in new[] { JanusApiFactory.TerminalToken, JanusApiFactory.AdminToken })
        {
            using var resp = await SendAsync(HttpMethod.Post, "/api/validations", token, body);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        }

        using var db = _factory.CreateDbContext();
        Assert.False(await db.Validations.AnyAsync(v => v.CardUid == uid));
    }

    [Fact]
    public async Task Wr02_TheTopUpRoute_IsRemoved()
    {
        var uid = await CreateCardAsync();

        using var resp = await SendAsync(HttpMethod.Post, $"/api/cards/{uid}/credits", JanusApiFactory.AdminToken,
            new { operationId = Guid.NewGuid(), amountMillimes = 5000, reason = "Recharge" });

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        using var db = _factory.CreateDbContext();
        Assert.Equal(0, (await db.Cards.AsNoTracking().SingleAsync(c => c.Uid == uid)).BalanceMillimes);
        Assert.False(await db.CardAuditLogs.AnyAsync(a => a.CardUid == uid));
    }

    // ---------------------------------------------------------------- PUT limité au statut et au libellé (R2)

    [Theory]
    [InlineData(5000, null)]
    [InlineData(0, null)]
    [InlineData(null, 0)]
    [InlineData(0, 0)]
    public async Task Wr03_APutWithABalance_IsRefused_AndChangesNothing(int? balance, int? expectedBalance)
    {
        var uid = await CreateCardAsync();

        using var resp = await PutCardAsync(uid, new { balanceMillimes = balance, expectedBalanceMillimes = expectedBalance, status = "Revoked", label = "Changée" });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("wallet_removed", await ErrorAsync(resp));
        using var db = _factory.CreateDbContext();
        var card = await db.Cards.AsNoTracking().SingleAsync(c => c.Uid == uid);
        Assert.Equal((CardStatus.Active, "Carte " + uid, 0), (card.Status, card.Label, card.BalanceMillimes));
        Assert.False(await db.CardAuditLogs.AnyAsync(a => a.CardUid == uid));
    }

    [Fact]
    public async Task Wr04_APutOnAnUnknownCard_IsNotFound_AndCreatesNothing()
    {
        var uid = NewUid();

        using var resp = await PutCardAsync(uid, new { status = "Active", label = "Nouvelle", organizationCode = OrganizationDefaults.DemoOrganizationCode });

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        Assert.Equal("card_not_found", await ErrorAsync(resp));
        using var db = _factory.CreateDbContext();
        Assert.False(await db.Cards.AnyAsync(c => c.Uid == uid));
        Assert.False(await db.CardAuditLogs.AnyAsync(a => a.CardUid == uid));
    }

    [Fact]
    public async Task Wr05_APutChangesStatusAndLabel_AuditsTheFrozenBalance_AndWritesNoLedgerLine()
    {
        var uid = await CreateCardAsync();

        using (var revoke = await PutCardAsync(uid.ToLowerInvariant(), new { status = "revoked", label = "Opposée", reason = "Fraude" }))
        {
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
            var body = await JsonAsync(revoke);
            Assert.Equal((uid, "Revoked", "Opposée"), (body.GetProperty("uid").GetString(), body.GetProperty("status").GetString(), body.GetProperty("label").GetString()));
            Assert.False(body.TryGetProperty("balanceMillimes", out _));
            Assert.DoesNotContain("Millimes", body.GetRawText());
        }
        using (var reactivate = await PutCardAsync(uid, new { status = "Active" }))
            Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);

        using var db = _factory.CreateDbContext();
        var card = await db.Cards.AsNoTracking().SingleAsync(c => c.Uid == uid);
        Assert.Equal((CardStatus.Active, "Opposée", 0), (card.Status, card.Label, card.BalanceMillimes));
        var audits = await db.CardAuditLogs.AsNoTracking().Where(a => a.CardUid == uid).OrderBy(a => a.Id).ToListAsync();
        Assert.Equal([("Active", "Revoked", "Fraude"), ("Revoked", "Active", "Admin status/label update")],
            audits.Select(a => (a.PreviousStatus!, a.NewStatus, a.Reason!)));
        Assert.All(audits, a => Assert.Equal(("ADMIN_CARD_UPDATED", "ADMIN", 0, 0),
            (a.Action, a.Actor, a.PreviousBalanceMillimes!.Value, a.NewBalanceMillimes)));
        Assert.False(await db.WalletLedgerEntries.AnyAsync(e => e.CardUid == uid));
    }

    // ---------------------------------------------------------------- données de démonstration (R9)

    [Fact]
    public async Task Wr06_ANewDevelopmentDatabase_HasNoDemoWalletCard_AndNoLedgerLine()
    {
        // Base neuve créée pour ce test (la base de test partagée peut contenir des cartes d'autres tests) : l'API démarre
        // en Development, applique les migrations puis le semis de démonstration. L'ancien semis aurait créé deux cartes à
        // solde et leurs écritures OPENING_BALANCE ; plus aucun chemin n'écrit au journal depuis le lot 7.3b (R9).
        var tempDbName = $"janus_wr06_{Guid.NewGuid():N}"[..24];
        using var adminDb = _factory.CreateMigrationDbContext();
#pragma warning disable EF1002 // Nom de base généré par le test, jamais issu d'une entrée.
        await adminDb.Database.ExecuteSqlRawAsync($"CREATE DATABASE \"{tempDbName}\";");
#pragma warning restore EF1002
        var tempConn = new Npgsql.NpgsqlConnectionStringBuilder(_factory.MigrationConnectionString) { Database = tempDbName }.ConnectionString;
        try
        {
            await using (var api = new JanusApiFactory())
            {
                api.ExtraSettings["ConnectionStrings:JanusDb"] = tempConn;
                api.ExtraSettings["ConnectionStrings:MigrationDb"] = tempConn;
                using var client = api.CreateClient();
                using var live = await client.GetAsync("/health/live");
                Assert.Equal(HttpStatusCode.OK, live.StatusCode);

                using var db = api.CreateDbContext();
                Assert.True(await db.NetworkLines.AnyAsync(), "the demo network seeding must have run on the new database");
                Assert.False(await db.Cards.AnyAsync(c => c.Uid == "04A1B2C3D4E5F6" || c.Uid == "04DEAD00000001"));
                Assert.False(await db.Cards.AnyAsync(c => c.BalanceMillimes != 0));
                Assert.False(await db.WalletLedgerEntries.AnyAsync());
                Assert.False(await db.FareTransactions.AnyAsync());
            }
        }
        finally
        {
            Npgsql.NpgsqlConnection.ClearAllPools();
            await adminDb.Database.ExecuteSqlAsync($"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = {tempDbName} AND pid <> pg_backend_pid();");
#pragma warning disable EF1002
            await adminDb.Database.ExecuteSqlRawAsync($"DROP DATABASE IF EXISTS \"{tempDbName}\";");
#pragma warning restore EF1002
        }
    }
}
