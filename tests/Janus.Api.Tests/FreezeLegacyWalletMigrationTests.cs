using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.3b (ADR-010 §10.4, R3 et R4) : la migration FreezeLegacyWallet fige l'historique du porte-monnaie sans rien
/// supprimer. Une base migrée jusqu'au lot 7.2b-2 reçoit un historique (carte à solde, journal, débit en ligne, audit),
/// puis le gel est appliqué : chaque ligne se relit à l'identique, l'API administrateur relit le solde figé et le journal
/// équilibré, et les déclencheurs refusent toute écriture d'argent, y compris au propriétaire. La migration est réversible.
/// </summary>
#pragma warning disable CA2100 // SQL entièrement fixé par le test (constantes et identifiants générés par le test), jamais issu d'une entrée.
public class FreezeLegacyWalletMigrationTests : IAsyncLifetime
{
    private const string BeforeFreeze = "20261211233543_AddCardLossDeclarations";
    private const string Uid = "04F7EE2E000001";
    private static readonly Guid EventId = Guid.Parse("0194a1b2-0000-7000-8000-000000073b00");
    private static readonly string[] FreezeTriggers =
        ["trg_freeze_wallet_ledger_insert", "trg_freeze_fare_transactions", "trg_freeze_fare_transactions_truncate", "trg_freeze_card_balance"];

    private readonly JanusApiFactory _factory = new();

    public Task InitializeAsync()
    {
        // Démarre l'hôte de test : il fixe les chaînes de connexion de la base jetable.
        _factory.CreateClient().Dispose();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task<List<string>> RowsAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
            rows.Add(reader.GetString(0));
        return rows;
    }

    /// <summary>Instruction refusée par un déclencheur de gel (23000), dans une transaction annulée ensuite.</summary>
    private static async Task<string> RefusedAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        await tx.RollbackAsync();
        return ex.SqlState;
    }

    private static async Task<Dictionary<string, List<string>>> SnapshotAsync(string connectionString) => new(StringComparer.Ordinal)
    {
        ["Cards"] = await RowsAsync(connectionString, "SELECT to_jsonb(c)::text FROM \"Cards\" c ORDER BY \"Id\""),
        ["WalletLedgerEntries"] = await RowsAsync(connectionString, "SELECT to_jsonb(l)::text FROM \"WalletLedgerEntries\" l ORDER BY \"Id\""),
        ["FareTransactions"] = await RowsAsync(connectionString, "SELECT to_jsonb(f)::text FROM \"FareTransactions\" f ORDER BY \"Id\""),
        ["Validations"] = await RowsAsync(connectionString, "SELECT to_jsonb(v)::text FROM \"Validations\" v ORDER BY \"Id\""),
        ["CardAuditLogs"] = await RowsAsync(connectionString, "SELECT to_jsonb(a)::text FROM \"CardAuditLogs\" a ORDER BY \"Id\""),
    };

    /// <summary>Historique du porte-monnaie : ouverture de 10 000, débit en ligne de 1 500, solde 8 500 (identifiants fixes du test).</summary>
    private const string HistorySql = """
        INSERT INTO "Cards" ("OrganizationId", "Uid", "Status", "Label", "BalanceMillimes") VALUES (1, '{UID}', 0, 'Historique porte-monnaie', 8500);
        INSERT INTO "WalletLedgerEntries" ("OrganizationId", "CardId", "CardUid", "EntryType", "AmountMillimes", "BalanceAfterMillimes", "IdempotencyKey", "Actor", "CreatedAt")
            SELECT 1, "Id", "Uid", 'OPENING_BALANCE', 10000, 10000, 'admin-set:73b-opening', 'ADMIN', '2026-12-01T07:00:00Z' FROM "Cards" WHERE "Uid" = '{UID}';
        INSERT INTO "Validations" ("OrganizationId", "TerminalId", "EventId", "CardUid", "PayloadHash", "EventType", "Decision", "Reason", "OccurredAt", "ReceivedAt")
            VALUES (1, 'BORNE-HIST', '{EVENT}', '{UID}', repeat('B', 64), 'TRANSPORT_VALIDATION', 0, 'ACTIVE_CARD', '2026-12-01T08:00:00Z', '2026-12-01T08:00:01Z');
        INSERT INTO "FareTransactions" ("OrganizationId", "CardId", "CardUid", "TerminalId", "EventId", "AmountMillimes", "BalanceAfterMillimes", "CreatedAt")
            SELECT 1, "Id", "Uid", 'BORNE-HIST', '{EVENT}', 1500, 8500, '2026-12-01T08:00:01Z' FROM "Cards" WHERE "Uid" = '{UID}';
        INSERT INTO "WalletLedgerEntries" ("OrganizationId", "CardId", "CardUid", "EntryType", "AmountMillimes", "BalanceAfterMillimes", "IdempotencyKey", "Actor", "CreatedAt")
            SELECT 1, "Id", "Uid", 'FARE_DEBIT', -1500, 8500, 'fare:BORNE-HIST:{EVENT}', 'BORNE-HIST', '2026-12-01T08:00:01Z' FROM "Cards" WHERE "Uid" = '{UID}';
        INSERT INTO "CardAuditLogs" ("OrganizationId", "CardUid", "Action", "PreviousBalanceMillimes", "NewBalanceMillimes", "NewStatus", "Actor", "CreatedAt")
            VALUES (1, '{UID}', 'ADMIN_CARD_CREATED', NULL, 10000, 'Active', 'ADMIN', '2026-12-01T07:00:00Z');
        """;

    private static async Task<JsonElement> GetOkAsync(HttpClient client, string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        using var resp = await client.SendAsync(request);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.OK, $"{url} -> {(int)resp.StatusCode}: {body}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/cards/{Uid}") { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task MIG73B_TheWalletHistory_IsFrozenAndReadable_AfterFreezeLegacyWallet()
    {
        var tempDbName = $"janus_mig_73b_{Guid.NewGuid():N}"[..27];
        using var adminDb = _factory.CreateMigrationDbContext();
#pragma warning disable EF1002 // Nom de base généré par le test, jamais issu d'une entrée.
        await adminDb.Database.ExecuteSqlRawAsync($"CREATE DATABASE \"{tempDbName}\";");
#pragma warning restore EF1002
        var tempConn = new NpgsqlConnectionStringBuilder(_factory.MigrationConnectionString) { Database = tempDbName }.ConnectionString;

        try
        {
            Dictionary<string, List<string>> before;
            await using (var migrationDb = new JanusDbContext(new DbContextOptionsBuilder<JanusDbContext>().UseNpgsql(tempConn).Options))
            {
                var migrator = migrationDb.GetService<IMigrator>();
                await migrator.MigrateAsync(BeforeFreeze);
                await using (var conn = new NpgsqlConnection(tempConn))
                {
                    await conn.OpenAsync();
                    await using var history = new NpgsqlCommand(HistorySql
                        .Replace("{UID}", Uid, StringComparison.Ordinal)
                        .Replace("{EVENT}", EventId.ToString(), StringComparison.Ordinal), conn);
                    await history.ExecuteNonQueryAsync();
                }

                before = await SnapshotAsync(tempConn);
                await migrator.MigrateAsync();
            }

            // 1. Rien n'est supprimé ni modifié : chaque ligne se relit à l'identique, et l'invariant du journal tient.
            var after = await SnapshotAsync(tempConn);
            foreach (var (table, rows) in before)
            {
                Assert.NotEmpty(rows);
                Assert.Equal(rows, after[table]);
            }
            Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(tempConn,
                "SELECT count(*) FROM \"Cards\" c WHERE c.\"BalanceMillimes\" = (SELECT sum(\"AmountMillimes\") FROM \"WalletLedgerEntries\" l WHERE l.\"CardId\" = c.\"Id\")"), CultureInfo.InvariantCulture));

            // 2. Déclencheurs de gel actifs ; les déclencheurs append-only existants n'ont jamais été désactivés.
            foreach (var trigger in FreezeTriggers.Concat(["trg_protect_wallet_ledger", "trg_protect_wallet_ledger_truncate", "trg_protect_declared_card"]))
                Assert.Equal("O", Convert.ToString(await ScalarAsync(tempConn, $"SELECT tgenabled::text FROM pg_trigger WHERE tgname = '{trigger}'"), CultureInfo.InvariantCulture));

            // 3. Même le propriétaire ne peut plus écrire d'argent : journal, débits (y compris lignes existantes) et solde.
            var cardId = Convert.ToInt32(await ScalarAsync(tempConn, $"SELECT \"Id\" FROM \"Cards\" WHERE \"Uid\" = '{Uid}'"), CultureInfo.InvariantCulture);
            foreach (var sql in new[]
            {
                "INSERT INTO \"WalletLedgerEntries\" (\"OrganizationId\", \"CardId\", \"CardUid\", \"EntryType\", \"AmountMillimes\", \"BalanceAfterMillimes\", \"IdempotencyKey\", \"Actor\", \"CreatedAt\") "
                    + $"VALUES (1, {cardId}, '{Uid}', 'ADMIN_CREDIT', 1000, 9500, 'credit:73b', 'ADMIN', now())",
                "UPDATE \"WalletLedgerEntries\" SET \"Reason\" = 'altéré'",
                "DELETE FROM \"WalletLedgerEntries\"",
                "INSERT INTO \"FareTransactions\" (\"OrganizationId\", \"CardId\", \"CardUid\", \"TerminalId\", \"EventId\", \"AmountMillimes\", \"BalanceAfterMillimes\", \"CreatedAt\") "
                    + $"VALUES (1, {cardId}, '{Uid}', 'BORNE-HIST', gen_random_uuid(), 1500, 7000, now())",
                "UPDATE \"FareTransactions\" SET \"AmountMillimes\" = 0",
                "DELETE FROM \"FareTransactions\"",
                "TRUNCATE \"FareTransactions\"",
                $"UPDATE \"Cards\" SET \"BalanceMillimes\" = 9500 WHERE \"Id\" = {cardId}",
                $"UPDATE \"Cards\" SET \"BalanceMillimes\" = 0 WHERE \"Id\" = {cardId}",
                "INSERT INTO \"Cards\" (\"OrganizationId\", \"Uid\", \"Status\", \"Label\", \"BalanceMillimes\") VALUES (1, '04F7EE2E000002', 0, 'Carte à solde', 1)",
            })
            {
                Assert.True(await RefusedAsync(tempConn, sql) == "23000", sql);
            }

            // 4. L'API administrateur relit le solde figé, les débits passés et le journal équilibré (R3), sans montant dans
            //    l'inventaire ni le tableau de bord ; le PUT change le libellé et refuse un solde.
            await using (var api = new JanusApiFactory())
            {
                api.ExtraSettings["ConnectionStrings:JanusDb"] = tempConn;
                api.ExtraSettings["ConnectionStrings:MigrationDb"] = tempConn;
                using var client = api.CreateClient();

                var detail = await GetOkAsync(client, $"/api/cards/{Uid}");
                Assert.Equal((8500, 1), (detail.GetProperty("balanceMillimes").GetInt32(), detail.GetProperty("transactionsCount").GetInt32()));
                Assert.Equal(1500, detail.GetProperty("transactions")[0].GetProperty("amountMillimes").GetInt32());

                var ledger = await GetOkAsync(client, $"/api/cards/{Uid}/ledger");
                Assert.True(ledger.GetProperty("isBalanced").GetBoolean());
                Assert.Equal((8500, 8500L, 2), (ledger.GetProperty("balanceMillimes").GetInt32(), ledger.GetProperty("ledgerSumMillimes").GetInt64(), ledger.GetProperty("totalCount").GetInt32()));
                Assert.Equal(["FARE_DEBIT", "OPENING_BALANCE"], ledger.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("entryType").GetString()));

                var list = await GetOkAsync(client, $"/api/cards?q={Uid}");
                var item = Assert.Single(list.GetProperty("items").EnumerateArray());
                Assert.False(item.TryGetProperty("balanceMillimes", out _));

                var dashboard = await GetOkAsync(client, "/api/dashboard/summary");
                Assert.DoesNotContain("Millimes", dashboard.GetRawText());

                using (var refused = await PutAsync(client, new { balanceMillimes = 8500, label = "x" }))
                    Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                using (var relabel = await PutAsync(client, new { label = "Historique relu", reason = "Lot 7.3b" }))
                    Assert.Equal(HttpStatusCode.OK, relabel.StatusCode);
            }
            Assert.Equal(8500, Convert.ToInt32(await ScalarAsync(tempConn, $"SELECT \"BalanceMillimes\" FROM \"Cards\" WHERE \"Uid\" = '{Uid}'"), CultureInfo.InvariantCulture));
            Assert.Equal("8500/8500", Convert.ToString(await ScalarAsync(tempConn,
                $"SELECT \"PreviousBalanceMillimes\" || '/' || \"NewBalanceMillimes\" FROM \"CardAuditLogs\" WHERE \"CardUid\" = '{Uid}' AND \"Action\" = 'ADMIN_CARD_UPDATED'"), CultureInfo.InvariantCulture));
            Assert.Equal(2L, Convert.ToInt64(await ScalarAsync(tempConn, "SELECT count(*) FROM \"WalletLedgerEntries\""), CultureInfo.InvariantCulture));

            // 5. Réversibilité : Down retire les déclencheurs de gel, Up les remet.
            await using (var migrationDb = new JanusDbContext(new DbContextOptionsBuilder<JanusDbContext>().UseNpgsql(tempConn).Options))
            {
                var migrator = migrationDb.GetService<IMigrator>();
                await migrator.MigrateAsync(BeforeFreeze);
                foreach (var trigger in FreezeTriggers)
                    Assert.Equal(0L, Convert.ToInt64(await ScalarAsync(tempConn, $"SELECT count(*) FROM pg_trigger WHERE tgname = '{trigger}'"), CultureInfo.InvariantCulture));
                await migrator.MigrateAsync();
                foreach (var trigger in FreezeTriggers)
                    Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(tempConn, $"SELECT count(*) FROM pg_trigger WHERE tgname = '{trigger}'"), CultureInfo.InvariantCulture));
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await adminDb.Database.ExecuteSqlAsync($"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = {tempDbName} AND pid <> pg_backend_pid();");
#pragma warning disable EF1002
            await adminDb.Database.ExecuteSqlRawAsync($"DROP DATABASE IF EXISTS \"{tempDbName}\";");
#pragma warning restore EF1002
        }
    }
}
#pragma warning restore CA2100
