using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.EdgeSync;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.0b (ADR-010 §10.1) : la migration du contrat v2 garde l'historique v1 intact. Une base migrée jusqu'au lot
/// 6A.2 reçoit un historique v1 complet (passage débité, anomalies dont les types retirés, règlement avec montants,
/// lot), puis la migration 7.0b est appliquée : chaque ligne se relit à l'identique par SQL, par EF et par
/// GET /api/edge-anomalies, les triggers append-only restent actifs et l'invariant du journal tient.
/// </summary>
#pragma warning disable CA2100 // SQL entièrement fixé par le test (constantes et noms de triggers d'une liste fixe), jamais issu d'une entrée.
public class EdgeContractV2MigrationTests : IAsyncLifetime
{
    private const string BeforeContractV2 = "20261208124055_AddEdgeSettlement";
    private const string Uid = "04A1B2C3D4E5F7";
    private static readonly Guid EventId = Guid.Parse("0194a1b2-0000-7000-8000-0000000007b0");
    private static readonly string[] V2Columns =
        ["FormatVersion", "ContractSaleEquipmentId", "ContractSaleNumber", "SectionId", "SectionSource", "ServiceDay", "ReportedServiceDay"];
    private static readonly string[] LegacyAnomalies =
        [EdgeAnomalyTypes.MirrorMismatch, EdgeAnomalyTypes.ZoneDefaulted, EdgeAnomalyTypes.FareNotFound];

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

    /// <summary>Lignes v1 en JSON, ordonnées ; pour les passages, sans les colonnes ajoutées au lot 7.0b.</summary>
    private static async Task<Dictionary<string, List<string>>> SnapshotAsync(string connectionString)
    {
        var dropped = string.Join(", ", V2Columns.Select(c => $"'{c}'"));
        return new Dictionary<string, List<string>>(StringComparer.Ordinal)
        {
            ["EdgePassages"] = await RowsAsync(connectionString, $"SELECT (to_jsonb(p) - ARRAY[{dropped}])::text FROM \"EdgePassages\" p ORDER BY \"Id\""),
            ["EdgeAnomalies"] = await RowsAsync(connectionString, "SELECT to_jsonb(a)::text FROM \"EdgeAnomalies\" a ORDER BY \"Id\""),
            // Lot 7.2a : SaleId (règlement d'une vente au guichet) est postérieur et vide sur l'historique, vérifié à part.
            ["EdgeSettlements"] = await RowsAsync(connectionString, "SELECT (to_jsonb(s) - 'SaleId')::text FROM \"EdgeSettlements\" s ORDER BY \"Id\""),
            // Version du logiciel : colonne postérieure, vide sur l'historique.
            ["EdgeBatches"] = await RowsAsync(connectionString, "SELECT (to_jsonb(b) - 'SoftwareVersion')::text FROM \"EdgeBatches\" b ORDER BY \"Id\""),
            ["WalletLedgerEntries"] = await RowsAsync(connectionString, "SELECT to_jsonb(l)::text FROM \"WalletLedgerEntries\" l ORDER BY \"Id\""),
        };
    }

    /// <summary>Historique v1 (identifiants fixes du test, substitués avant exécution).</summary>
    private const string HistorySql = """
                    INSERT INTO "Cards" ("OrganizationId", "Uid", "Status", "Label", "BalanceMillimes") VALUES (1, '{UID}', 0, 'Historique v1', 8000);
                    INSERT INTO "WalletLedgerEntries" ("OrganizationId", "CardId", "CardUid", "EntryType", "AmountMillimes", "BalanceAfterMillimes", "IdempotencyKey", "Actor", "CreatedAt")
                        SELECT 1, "Id", "Uid", 'OPENING_BALANCE', 10000, 10000, 'opening:hist7b:1', 'ADMIN', '2026-12-07T07:00:00Z' FROM "Cards" WHERE "Uid" = '{UID}';
                    INSERT INTO "WalletLedgerEntries" ("OrganizationId", "CardId", "CardUid", "EntryType", "AmountMillimes", "BalanceAfterMillimes", "IdempotencyKey", "Actor", "CreatedAt")
                        SELECT 1, "Id", "Uid", 'FARE_DEBIT', -1500, 8500, 'fare:BORNE-HIST:{EVENT}', 'BORNE-HIST', '2026-12-07T08:05:00Z' FROM "Cards" WHERE "Uid" = '{UID}';
                    INSERT INTO "WalletLedgerEntries" ("OrganizationId", "CardId", "CardUid", "EntryType", "AmountMillimes", "BalanceAfterMillimes", "IdempotencyKey", "Actor", "Reason", "CreatedAt")
                        SELECT 1, "Id", "Uid", 'RECONCILIATION_ADJUSTMENT', -500, 8000, 'edge-adjust:' || "Id" || ':1', 'EDGE_SETTLEMENT', 'CARD_MIRROR_DRIFT', '2026-12-07T08:05:00Z' FROM "Cards" WHERE "Uid" = '{UID}';
                    INSERT INTO "Validations" ("OrganizationId", "TerminalId", "EventId", "CardUid", "PayloadHash", "EventType", "Decision", "Reason", "OccurredAt", "ReceivedAt")
                        VALUES (1, 'BORNE-HIST', '{EVENT}', '{UID}', repeat('B', 64), 'TRANSPORT_VALIDATION', 0, 'WALLET_DEBITED', '2026-12-07T08:00:00Z', '2026-12-07T08:05:00Z');
                    INSERT INTO "EdgePassages" ("OrganizationId", "ValidationId", "TerminalId", "EventId", "BatchId", "Sequence", "Kind", "Status", "CardId", "CardUid",
                            "DecisionHash", "EdgeDecision", "EdgeReason", "Usage", "ContractIndex", "FareMillimes", "FareGridVersion", "DebitMillimes",
                            "CardCounterRead", "LastKnownCardCounter", "CardTransactionCounter", "TransactionMac", "KeyVersion", "WalletBeforeMillimes",
                            "WalletAfterMillimes", "AppliedActionNumbers", "AppliedActionNumber", "Markers", "ListVersion", "LineId", "ZoneId", "ZoneSource",
                            "AbortReason", "MacStatus", "OccurredAt", "CorrectedOccurredAt", "ClockOffsetMs", "ReceivedAt", "Result")
                        SELECT 1, v."Id", 'BORNE-HIST', v."EventId", '0194a1b2-0000-7000-8000-0000000007b1', 1, 'VALIDATION', 'CONFIRMED', c."Id", c."Uid",
                            repeat('C', 64), 'ACCEPTED', 'WALLET_DEBITED', 'WALLET', NULL, 1500, 'G-6A', 1500,
                            0, NULL, 1, '0011223344556677', 1, 10000,
                            8500, '{}', 0, 10, 7, 'L1', 'Z0', 'LINE_DEFAULT',
                            NULL, 'VALID', '2026-12-07T08:00:00Z', NULL, NULL, '2026-12-07T08:05:00Z', 'ANOMALY'
                        FROM "Validations" v, "Cards" c WHERE v."EventId" = '{EVENT}' AND c."Uid" = '{UID}';
                    INSERT INTO "EdgeAnomalies" ("OrganizationId", "Type", "TerminalId", "EdgePassageId", "EventId", "CardUid", "Detail", "DetectedAt")
                        SELECT 1, t.type, 'BORNE-HIST', p."Id", p."EventId", p."CardUid", t.detail, '2026-12-07T08:05:00Z'
                        FROM "EdgePassages" p,
                            (VALUES ('ZONE_DEFAULTED', 'lineId=L1, zoneId=Z0'), ('FARE_NOT_FOUND', 'grid=G-6A, zone=Z0'),
                                    ('MIRROR_MISMATCH', 'reason=CARD_MIRROR_DRIFT, counter=1, mirror=9000, cardBefore=10000')) AS t(type, detail)
                        WHERE p."EventId" = '{EVENT}';
                    INSERT INTO "EdgeSettlements" ("OrganizationId", "CardId", "CardUid", "Outcome", "Counter", "GapFromCounter", "EdgePassageId", "DebitMillimes",
                            "CreditMillimes", "AdjustmentMillimes", "AdjustmentReason", "MirrorBeforeMillimes", "MirrorAfterMillimes", "LedgerWatermark", "SettledAt")
                        SELECT 1, p."CardId", p."CardUid", 'POSTED', 1, NULL, p."Id", 1500, 0, -500, 'CARD_MIRROR_DRIFT', 10000, 8000, 1, '2026-12-07T08:05:00Z'
                        FROM "EdgePassages" p WHERE p."EventId" = '{EVENT}';
                    INSERT INTO "EdgeBatches" ("OrganizationId", "TerminalId", "BatchId", "ContentHash", "EventCount", "ResultsJson", "ReceivedAt")
                        VALUES (1, 'BORNE-HIST', '0194a1b2-0000-7000-8000-0000000007b1', repeat('D', 64), 1,
                            '[{"eventId":"{EVENT}","sequence":1,"result":"ANOMALY","anomalies":["ZONE_DEFAULTED","FARE_NOT_FOUND"]}]', '2026-12-07T08:05:00Z');
                    """;

    [Fact]
    public async Task MIG7B_TheV1History_IsReadBackIdentically_AfterTheContractV2Migration()
    {
        var tempDbName = $"janus_mig_7b_{Guid.NewGuid():N}"[..26];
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
                await migrator.MigrateAsync(BeforeContractV2);

                // Historique v1 du lot 6A.2 : un passage porte-monnaie débité et réglé, ses anomalies (dont les types
                // retirés au lot 7.0b), son règlement avec montants et ajustement, son lot, ses écritures au journal.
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

            // 1. Chaque ligne v1 se relit à l'identique ; les colonnes v2 du passage sont vides, sa version est 1.
            var after = await SnapshotAsync(tempConn);
            foreach (var (table, rows) in before)
            {
                Assert.NotEmpty(rows);
                Assert.Equal(rows, after[table]);
            }
            Assert.Equal(0L, Convert.ToInt64(await ScalarAsync(tempConn,
                "SELECT count(*) FROM \"EdgeSettlements\" WHERE \"SaleId\" IS NOT NULL"), CultureInfo.InvariantCulture));
            Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(tempConn,
                "SELECT count(*) FROM \"EdgePassages\" WHERE \"FormatVersion\" = 1 AND num_nonnulls(\"ContractSaleEquipmentId\", \"ContractSaleNumber\", \"SectionId\", \"SectionSource\", \"ServiceDay\", \"ReportedServiceDay\") = 0"), CultureInfo.InvariantCulture));
            var formatDefault = await ScalarAsync(tempConn,
                "SELECT column_default FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'EdgePassages' AND column_name = 'FormatVersion'");
            Assert.True(formatDefault is null or DBNull, "EdgePassages.FormatVersion still has a DEFAULT");

            // 2. Les triggers append-only n'ont jamais été désactivés, et restent effectifs.
            foreach (var trigger in new[]
            {
                "trg_protect_edge_passages", "trg_protect_edge_passages_truncate", "trg_protect_edge_anomalies", "trg_protect_edge_anomalies_truncate",
                "trg_protect_edge_batches", "trg_protect_edge_batches_truncate", "trg_protect_edge_settlements", "trg_protect_edge_settlements_truncate",
                "trg_protect_wallet_ledger", "trg_protect_wallet_ledger_truncate",
            })
            {
                Assert.Equal("O", Convert.ToString(await ScalarAsync(tempConn, $"SELECT tgenabled::text FROM pg_trigger WHERE tgname = '{trigger}'"), CultureInfo.InvariantCulture));
            }
            await using (var conn = new NpgsqlConnection(tempConn))
            {
                await conn.OpenAsync();
                await using var update = new NpgsqlCommand("UPDATE \"EdgePassages\" SET \"FormatVersion\" = 2", conn);
                Assert.Equal("23000", (await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync())).SqlState);
            }

            // 3. Invariant du journal : somme des écritures = solde de la carte.
            Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(tempConn,
                "SELECT count(*) FROM \"Cards\" c WHERE c.\"BalanceMillimes\" = (SELECT sum(\"AmountMillimes\") FROM \"WalletLedgerEntries\" l WHERE l.\"CardId\" = c.\"Id\")"), CultureInfo.InvariantCulture));

            // 4. La contrainte v2 refuse une ligne de forme v1 qui se déclarerait v2.
            await using (var conn = new NpgsqlConnection(tempConn))
            {
                await conn.OpenAsync();
                await using var forged = new NpgsqlCommand("""
                    INSERT INTO "EdgePassages" ("OrganizationId", "ValidationId", "TerminalId", "EventId", "BatchId", "Sequence", "Kind", "Status", "CardUid",
                        "DecisionHash", "EdgeDecision", "EdgeReason", "Usage", "DebitMillimes", "AppliedActionNumbers", "Markers", "ListVersion", "LineId",
                        "ZoneId", "ZoneSource", "MacStatus", "OccurredAt", "ReceivedAt", "Result", "FormatVersion")
                    SELECT "OrganizationId", "ValidationId", "TerminalId", gen_random_uuid(), "BatchId", 2, 'VALIDATION', 'FINAL', "CardUid",
                        "DecisionHash", 'REJECTED', 'INSUFFICIENT_FUNDS', 'NONE', 0, '{}', 0, 7, 'L1', 'Z1', 'GPS', 'ABSENT', "OccurredAt", "ReceivedAt", 'RECORDED', 2
                    FROM "EdgePassages" LIMIT 1
                    """, conn);
                Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => forged.ExecuteNonQueryAsync())).SqlState);
            }

            // 5. EF relit l'historique v1 tel qu'il a été écrit.
            await using (var db = new JanusDbContext(new DbContextOptionsBuilder<JanusDbContext>().UseNpgsql(tempConn).Options))
            {
                var passage = await db.EdgePassages.AsNoTracking().SingleAsync();
                Assert.Equal((EdgePassageFormats.V1, "WALLET", 1500, "G-6A", 1500, 10000, 8500), (passage.FormatVersion, passage.Usage,
                    passage.FareMillimes!.Value, passage.FareGridVersion, passage.DebitMillimes, passage.WalletBeforeMillimes!.Value, passage.WalletAfterMillimes!.Value));
                Assert.Equal(("Z0", "LINE_DEFAULT", (string?)null, (DateOnly?)null), (passage.ZoneId, passage.ZoneSource, passage.SectionId, passage.ServiceDay));
                var settlement = await db.EdgeSettlements.AsNoTracking().SingleAsync();
                Assert.Equal((1500, -500, EdgeAdjustmentReasons.CardMirrorDrift, 10000, 8000),
                    (settlement.DebitMillimes, settlement.AdjustmentMillimes, settlement.AdjustmentReason, settlement.MirrorBeforeMillimes, settlement.MirrorAfterMillimes));
                Assert.Equal(LegacyAnomalies.Order(StringComparer.Ordinal),
                    (await db.EdgeAnomalies.AsNoTracking().Select(a => a.Type).ToListAsync()).Order(StringComparer.Ordinal));
            }

            // 6. L'API liste les anomalies v1, types retirés compris, et accepte ces types en filtre.
            await using var api = new JanusApiFactory();
            api.ExtraSettings["ConnectionStrings:JanusDb"] = tempConn;
            api.ExtraSettings["ConnectionStrings:MigrationDb"] = tempConn;
            using var client = api.CreateClient();
            foreach (var type in LegacyAnomalies)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/edge-anomalies?type={type}&cardUid={Uid}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
                using var resp = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var item = Assert.Single(doc.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal((type, "BORNE-HIST", EventId), (item.GetProperty("type").GetString(), item.GetProperty("terminalId").GetString(), item.GetProperty("eventId").GetGuid()));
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
