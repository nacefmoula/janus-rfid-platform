using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Domain.Cards;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.2b-2 — Déclaration de perte ou de vol (ADR-010 §2.7 ; décisions H7 à H9, H14 et H15) : opposition et audit dans
/// une transaction, porte-monnaie intact, idempotence par requestId, déclarations concurrentes, irréversibilité (API et
/// trigger), table en ajout seul et journaux sans UID.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class CardLossTests : IAsyncLifetime
{
    private readonly JanusApiFactory _factory = new();
    private readonly CapturingLoggerProvider _logs = new();
    private WebApplicationFactory<Program> _app = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _app = _factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:AdminPermitLimit"] = "10000",
                ["RateLimiting:AnonymousPermitLimit"] = "10000",
                ["RateLimiting:CardsReadPermitLimit"] = "10000",
            }));
            b.ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
        });
        _client = _app.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        await _factory.DisposeAsync();
        _logs.Dispose();
    }

    // ---------------------------------------------------------------- outils

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    private Task<HttpResponseMessage> AdminAsync(HttpMethod method, string url, object? body = null) => SendAsync(method, url, JanusApiFactory.AdminToken, body);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage resp)
    {
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage resp) =>
        (await JsonAsync(resp)).TryGetProperty("error", out var e) ? e.GetString() : null;

    /// <summary>Carte active de l'organisation de démonstration, sans solde (lot 7.3b : une carte ne naît plus d'un PUT).</summary>
    private async Task<string> CardAsync()
    {
        var uid = EdgeBench.NewUid();
        await using var db = _factory.CreateDbContext();
        db.Cards.Add(new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = uid, Status = CardStatus.Active, Label = "Carte perte" });
        await db.SaveChangesAsync();
        return uid;
    }

    private Task<HttpResponseMessage> DeclareAsync(string uid, Guid requestId, string reason = CardLossReasons.Lost) =>
        AdminAsync(HttpMethod.Post, $"/api/cards/{uid}/loss-declarations", new { reason, requestId });

    // SQL de test écrit dans ce fichier, à partir de constantes et d'UID générés par le test : aucune entrée externe.
#pragma warning disable CA2100
    private static async Task<PostgresException> SqlFailsAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ProvisioningLock.AcquireAsync(conn, tx); // TRUNCATE … CASCADE du propriétaire : voir ProvisioningLock.
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        await tx.RollbackAsync();
        return ex;
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }
#pragma warning restore CA2100

    // ---------------------------------------------------------------- tests

    [Fact]
    public async Task Loss01_ADeclaration_OpposesTheCard_InOneTransaction_WithoutTouchingTheWallet_AndReturnsThePlan()
    {
        var uid = await CardAsync();
        var requestId = Guid.NewGuid();

        using var resp = await DeclareAsync(uid, requestId, "stolen");
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var body = await JsonAsync(resp);
        Assert.Equal(uid, body.GetProperty("cardUid").GetString());
        Assert.Equal(CardLossReasons.Stolen, body.GetProperty("reason").GetString());
        Assert.False(body.GetProperty("duplicate").GetBoolean());
        var plan = body.GetProperty("plan");
        Assert.Equal(JsonValueKind.Null, plan.GetProperty("profile").ValueKind); // carte sans vente reçue
        Assert.Empty(plan.GetProperty("contracts").EnumerateArray());

        await using var db = _factory.CreateDbContext();
        var card = await db.Cards.AsNoTracking().SingleAsync(c => c.Uid == uid);
        Assert.Equal(CardStatus.Revoked, card.Status);
        Assert.Equal(0, card.BalanceMillimes);
        Assert.Equal(0, await db.WalletLedgerEntries.CountAsync(e => e.CardId == card.Id));
        var declaration = await db.CardLossDeclarations.AsNoTracking().SingleAsync(d => d.CardId == card.Id);
        Assert.Equal((CardLossReasons.Stolen, requestId, card.OrganizationId), (declaration.Reason, declaration.RequestId, declaration.OrganizationId));
        var audit = await db.CardAuditLogs.AsNoTracking().Where(a => a.CardUid == uid).OrderBy(a => a.Id).LastAsync();
        Assert.Equal((CardLossAuditActions.Declared, "Active", "Revoked", 0, 0),
            (audit.Action, audit.PreviousStatus, audit.NewStatus, audit.PreviousBalanceMillimes!.Value, audit.NewBalanceMillimes));

        using var planResp = await AdminAsync(HttpMethod.Get, $"/api/cards/{uid}/replacement-plan");
        Assert.Equal(HttpStatusCode.OK, planResp.StatusCode);
        Assert.Equal(CardLossReasons.Stolen, (await JsonAsync(planResp)).GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Loss02_TheDeclaration_IsIdempotentByRequestId_AndASecondDeclaration_IsAConflict()
    {
        var uid = await CardAsync();
        var other = await CardAsync();
        var requestId = Guid.NewGuid();
        using (var first = await DeclareAsync(uid, requestId))
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using (var replay = await DeclareAsync(uid, requestId))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.True((await JsonAsync(replay)).GetProperty("duplicate").GetBoolean());
        }
        using (var otherReason = await DeclareAsync(uid, requestId, CardLossReasons.Stolen))
            Assert.Equal(("idempotency_conflict", HttpStatusCode.Conflict), (await ErrorAsync(otherReason), otherReason.StatusCode));
        using (var otherCard = await DeclareAsync(other, requestId))
            Assert.Equal(("idempotency_conflict", HttpStatusCode.Conflict), (await ErrorAsync(otherCard), otherCard.StatusCode));
        using (var second = await DeclareAsync(uid, Guid.NewGuid()))
            Assert.Equal(("card_already_declared", HttpStatusCode.Conflict), (await ErrorAsync(second), second.StatusCode));

        using (var unknown = await DeclareAsync(EdgeBench.NewUid(), Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using (var badReason = await DeclareAsync(other, Guid.NewGuid(), "BROKEN"))
            Assert.Equal(("invalid_reason", HttpStatusCode.BadRequest), (await ErrorAsync(badReason), badReason.StatusCode));
        using (var noRequest = await AdminAsync(HttpMethod.Post, $"/api/cards/{other}/loss-declarations", new { reason = "LOST" }))
            Assert.Equal(("invalid_request_id", HttpStatusCode.BadRequest), (await ErrorAsync(noRequest), noRequest.StatusCode));
        using (var terminal = await SendAsync(HttpMethod.Post, $"/api/cards/{other}/loss-declarations", JanusApiFactory.TerminalToken, new { reason = "LOST", requestId = Guid.NewGuid() }))
            Assert.Equal(HttpStatusCode.Forbidden, terminal.StatusCode);
        using (var notDeclared = await AdminAsync(HttpMethod.Get, $"/api/cards/{other}/replacement-plan"))
            Assert.Equal(("card_not_declared", HttpStatusCode.Conflict), (await ErrorAsync(notDeclared), notDeclared.StatusCode));

        await using var db = _factory.CreateDbContext();
        var cardId = await db.Cards.Where(c => c.Uid == uid).Select(c => c.Id).SingleAsync();
        Assert.Equal(1, await db.CardLossDeclarations.CountAsync(d => d.CardId == cardId));
        Assert.Equal(1, await db.CardAuditLogs.CountAsync(a => a.CardUid == uid && a.Action == CardLossAuditActions.Declared));
        Assert.Equal(CardStatus.Active, await db.Cards.Where(c => c.Uid == other).Select(c => c.Status).SingleAsync());
    }

    [Fact]
    public async Task Loss03_ConcurrentDeclarations_OfTheSameCard_RecordExactlyOneDeclaration()
    {
        var uid = await CardAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => DeclareAsync(uid, Guid.NewGuid())));
        try
        {
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        }
        finally
        {
            foreach (var r in responses)
                r.Dispose();
        }

        await using var db = _factory.CreateDbContext();
        var cardId = await db.Cards.Where(c => c.Uid == uid).Select(c => c.Id).SingleAsync();
        Assert.Equal(1, await db.CardLossDeclarations.CountAsync(d => d.CardId == cardId));
        Assert.Equal(1, await db.CardAuditLogs.CountAsync(a => a.CardUid == uid && a.Action == CardLossAuditActions.Declared));
    }

    [Fact]
    public async Task Loss04_ADeclaredCard_StaysRevoked_ThroughTheApi_AndThroughSql()
    {
        var uid = await CardAsync();
        using (var declared = await DeclareAsync(uid, Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Created, declared.StatusCode);

        using (var reactivate = await AdminAsync(HttpMethod.Put, $"/api/cards/{uid}", new { status = "Active", reason = "Retrouvée" }))
            Assert.Equal(("card_declared_lost", HttpStatusCode.Conflict), (await ErrorAsync(reactivate), reactivate.StatusCode));
        using (var relabel = await AdminAsync(HttpMethod.Put, $"/api/cards/{uid}", new { label = "Carte perdue" }))
        {
            Assert.Equal(HttpStatusCode.OK, relabel.StatusCode);
            Assert.Equal("Revoked", (await JsonAsync(relabel)).GetProperty("status").GetString());
        }

        // Le trigger refuse le retour à l'état actif, même par SQL (rôle de l'API ou propriétaire).
        var runtime = await SqlFailsAsync(_factory.RuntimeConnectionString, $"UPDATE \"Cards\" SET \"Status\" = 0 WHERE \"Uid\" = '{uid}'");
        Assert.Equal(PostgresErrorCodes.IntegrityConstraintViolation, runtime.SqlState);
        var owner = await SqlFailsAsync(_factory.MigrationConnectionString, $"UPDATE \"Cards\" SET \"Status\" = 0 WHERE \"Uid\" = '{uid}'");
        Assert.Contains("stays revoked", owner.MessageText, StringComparison.Ordinal);

        await using var db = _factory.CreateDbContext();
        Assert.Equal(CardStatus.Revoked, await db.Cards.Where(c => c.Uid == uid).Select(c => c.Status).SingleAsync());
    }

    [Fact]
    public async Task Loss05_TheDeclarations_AreAppendOnly_ForTheRuntimeRole_AndProtectedByTriggers()
    {
        var uid = await CardAsync();
        using (var declared = await DeclareAsync(uid, Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Created, declared.StatusCode);
        const string Table = "CardLossDeclarations";

        var runtimeUser = new NpgsqlConnectionStringBuilder(_factory.RuntimeConnectionString).Username!;
        foreach (var privilege in new[] { "UPDATE", "DELETE", "TRUNCATE" })
            Assert.False((bool)(await ScalarAsync(_factory.MigrationConnectionString, $"SELECT has_table_privilege('{runtimeUser}', 'public.\"{Table}\"', '{privilege}')"))!, privilege);
        Assert.True((bool)(await ScalarAsync(_factory.MigrationConnectionString, $"SELECT has_table_privilege('{runtimeUser}', 'public.\"{Table}\"', 'INSERT')"))!);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,
            (await SqlFailsAsync(_factory.RuntimeConnectionString, $"UPDATE \"{Table}\" SET \"Reason\" = 'STOLEN'")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await SqlFailsAsync(_factory.RuntimeConnectionString, $"DELETE FROM \"{Table}\"")).SqlState);
        foreach (var sql in new[] { $"UPDATE \"{Table}\" SET \"Reason\" = \"Reason\"", $"DELETE FROM \"{Table}\"", $"TRUNCATE \"{Table}\" CASCADE" })
            Assert.Contains("append-only", (await SqlFailsAsync(_factory.MigrationConnectionString, sql)).MessageText, StringComparison.Ordinal);

        // Un seul enregistrement par carte, même inséré à la main (dernier rempart, H14), et un motif de la liste fermée.
        var duplicate = await SqlFailsAsync(_factory.MigrationConnectionString,
            $"INSERT INTO \"{Table}\" (\"OrganizationId\", \"CardId\", \"Reason\", \"RequestId\", \"DeclaredAt\", \"ServiceDay\", \"Actor\") " +
            $"SELECT \"OrganizationId\", \"Id\", 'LOST', gen_random_uuid(), now(), current_date, 'TEST' FROM \"Cards\" WHERE \"Uid\" = '{uid}'");
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        var badReason = await SqlFailsAsync(_factory.MigrationConnectionString,
            $"INSERT INTO \"{Table}\" (\"OrganizationId\", \"CardId\", \"Reason\", \"RequestId\", \"DeclaredAt\", \"ServiceDay\", \"Actor\") " +
            "SELECT \"OrganizationId\", \"Id\", 'BROKEN', gen_random_uuid(), now(), current_date, 'TEST' FROM \"Cards\" LIMIT 1");
        Assert.Equal(PostgresErrorCodes.CheckViolation, badReason.SqlState);
    }

    [Fact]
    public async Task Loss06_TheDeclarationLogs_NeverContainTheCardUid()
    {
        var uid = await CardAsync();
        var requestId = Guid.NewGuid();
        using (var declared = await DeclareAsync(uid, requestId))
            Assert.Equal(HttpStatusCode.Created, declared.StatusCode);
        using (var replay = await DeclareAsync(uid, requestId))
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using (var plan = await AdminAsync(HttpMethod.Get, $"/api/cards/{uid}/replacement-plan"))
            Assert.Equal(HttpStatusCode.OK, plan.StatusCode);

        Assert.Contains(_logs.Messages, m => m.Text.Contains("Card declared lost or stolen", StringComparison.Ordinal)
            && m.Text.Contains(requestId.ToString(), StringComparison.Ordinal));
        var leak = _logs.Messages.FirstOrDefault(m => m.Text.Contains(uid, StringComparison.OrdinalIgnoreCase));
        Assert.True(leak is null, $"card UID found in an application log ({leak?.Category}): {leak?.Text}");
    }

    private sealed record LogLine(string Category, LogLevel Level, string Text);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogLine> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(CapturingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                owner.Messages.Enqueue(new LogLine(category, logLevel, formatter(state, exception) + (exception is null ? "" : " " + exception)));
        }
    }
}
