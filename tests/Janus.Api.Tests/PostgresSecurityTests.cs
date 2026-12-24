using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Migrations;
using Janus.Api.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace Janus.Api.Tests;

public class PostgresSecurityTests : IClassFixture<JanusApiFactory>, IAsyncLifetime
{
    private readonly JanusApiFactory _factory;
    private HttpClient _client = null!;

    public PostgresSecurityTests(JanusApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync()
    {
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    private static string TerminalToken => JanusApiFactory.TerminalToken;

    [Fact]
    public async Task SEC_LOT2B_01_RuntimeRole_IsNonSuperuser_And_CanPerformLegitimateApplicationOperations()
    {
        // 1. Vérifie que le contexte runtime est effectivement connecté sous un rôle non-superutilisateur distinct du rôle de migration
        using var db = _factory.CreateDbContext();
        using var migrationDb = _factory.CreateMigrationDbContext();

        await using var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
        {
            await conn.OpenAsync();
        }

        await using (var roleCmd = conn.CreateCommand())
        {
            roleCmd.CommandText = @"
                SELECT rolname, rolsuper, rolinherit, rolcreaterole, rolcreatedb, rolbypassrls
                FROM pg_catalog.pg_roles
                WHERE rolname = current_user;";
            await using var reader = await roleCmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            var runtimeRoleName = reader.GetString(0);
            var isSuper = reader.GetBoolean(1);
            var isInherit = reader.GetBoolean(2);
            var canCreateRole = reader.GetBoolean(3);
            var canCreateDb = reader.GetBoolean(4);
            var bypassRls = reader.GetBoolean(5);

            Assert.False(isSuper, $"Runtime role '{runtimeRoleName}' MUST NOT be a PostgreSQL superuser.");
            Assert.False(isInherit, $"Runtime role '{runtimeRoleName}' MUST have NOINHERIT.");
            Assert.False(canCreateRole, $"Runtime role '{runtimeRoleName}' MUST have NOCREATEROLE.");
            Assert.False(canCreateDb, $"Runtime role '{runtimeRoleName}' MUST have NOCREATEDB.");
            Assert.False(bypassRls, $"Runtime role '{runtimeRoleName}' MUST have NOBYPASSRLS.");

            var migBuilder = new NpgsqlConnectionStringBuilder(_factory.MigrationConnectionString);
            Assert.NotEqual(migBuilder.Username, runtimeRoleName, StringComparer.OrdinalIgnoreCase);
        }

        // 2. Vérifie que le rôle runtime restreint peut accomplir toutes les opérations DML légitimes
        var uid = $"04SEC{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        var card = new TransitCard
        {
            OrganizationId = OrganizationDefaults.DemoOrganizationId,
            Uid = uid,
            Status = CardStatus.Active,
            Label = "Test Runtime Role"
        };

        // Insertion TransitCard
        db.Cards.Add(card);
        await db.SaveChangesAsync();

        // Lecture TransitCard
        var fetchedCard = await db.Cards.SingleAsync(c => c.Uid == uid);
        Assert.Equal(0, fetchedCard.BalanceMillimes);

        // Mise à jour TransitCard (statut et libellé : le solde est figé depuis le lot 7.3b)
        fetchedCard.Status = CardStatus.Revoked;
        fetchedCard.Label = "Updated by Runtime";
        await db.SaveChangesAsync();

        // Insertion ValidationEvent
        var eventId = Guid.NewGuid();
        var valEvent = new ValidationEvent
        {
            OrganizationId = OrganizationDefaults.DemoOrganizationId,
            TerminalId = "TERM-TEST-01",
            EventId = eventId,
            CardUid = uid,
            PayloadHash = "hash123",
            EventType = "PASSAGE",
            Decision = ValidationDecision.Accepted,
            Reason = "OK",
            ReceivedAt = DateTimeOffset.UtcNow
        };
        db.Validations.Add(valEvent);
        await db.SaveChangesAsync();

        // Insertion CardAuditLog
        var audit = new CardAuditLog
        {
            OrganizationId = OrganizationDefaults.DemoOrganizationId,
            CardUid = uid,
            Action = "TEST_AUDIT",
            PreviousBalanceMillimes = 0,
            NewBalanceMillimes = 0,
            PreviousStatus = "Active",
            NewStatus = "Revoked",
            Reason = "Legitimate Audit Test",
            Actor = "TEST_RUNNER",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CardAuditLogs.Add(audit);
        await db.SaveChangesAsync();

        // Lecture de vérification
        var auditCount = await db.CardAuditLogs.CountAsync(a => a.CardUid == uid);
        Assert.Equal(1, auditCount);
    }

    [Fact]
    public async Task SEC_LOT2B_02_RuntimeRole_CannotExecuteUnauthorizedDDL()
    {
        // Vérifie que le rôle runtime ne dispose d'aucun droit DDL (CREATE, DROP, ALTER, TRUNCATE)
        using var db = _factory.CreateDbContext();

        // 1. Tentative de CREATE TABLE arbitraire
        var createEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE \"MaliciousTable\" (id int);");
        });
        Assert.Equal("42501", createEx.SqlState); // insufficient_privilege

        // 2. Tentative de DROP TABLE sur une table existante
        var dropEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE \"Cards\";");
        });
        Assert.Equal("42501", dropEx.SqlState); // must be owner of table

        // 3. Tentative de ALTER TABLE
        var alterEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Cards\" ADD COLUMN \"MaliciousCol\" text;");
        });
        Assert.Equal("42501", alterEx.SqlState); // must be owner of table

        // 4. Tentative de TRUNCATE TABLE
        var truncateEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE \"Cards\";");
        });
        Assert.Equal("42501", truncateEx.SqlState); // permission denied
    }

    [Fact]
    public async Task SEC_LOT2B_03_RuntimeRole_CannotUpdateDeleteOrTruncate_CardAuditLogs()
    {
        // Vérifie que le rôle runtime ne peut ni modifier, ni supprimer, ni tronquer CardAuditLogs (bloqué par DAC PostgreSQL)
        using var db = _factory.CreateDbContext();

        var uid = $"04AUD{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        var audit = new CardAuditLog
        {
            OrganizationId = OrganizationDefaults.DemoOrganizationId,
            CardUid = uid,
            Action = "INITIAL_LOG",
            NewBalanceMillimes = 1000,
            NewStatus = "Active",
            Actor = "ADMIN",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CardAuditLogs.Add(audit);
        await db.SaveChangesAsync();

        var auditId = audit.Id;

        // 1. Tentative d'UPDATE direct sur CardAuditLogs
        var updateEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CardAuditLogs\" SET \"Reason\" = 'tampered' WHERE \"Id\" = {auditId}");
        });
        Assert.Equal("42501", updateEx.SqlState); // insufficient_privilege

        // 2. Tentative de DELETE direct sur CardAuditLogs
        var deleteEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CardAuditLogs\" WHERE \"Id\" = {auditId}");
        });
        Assert.Equal("42501", deleteEx.SqlState); // insufficient_privilege

        // 3. Tentative de TRUNCATE direct sur CardAuditLogs
        var truncateEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE \"CardAuditLogs\";");
        });
        Assert.Equal("42501", truncateEx.SqlState); // insufficient_privilege

        // 4. Vérification de l'intégrité de la ligne d'audit
        using var verifyDb = _factory.CreateDbContext();
        var untouched = await verifyDb.CardAuditLogs.SingleAsync(a => a.Id == auditId);
        Assert.Null(untouched.Reason);
        Assert.Equal("INITIAL_LOG", untouched.Action);
    }

    [Fact]
    public async Task SEC_LOT2B_04_CardAuditLogs_ImmutabilityTrigger_BlocksUpdateDeleteAndTruncate_IncludingNonSuperuserOwner()
    {
        // Vérifie que les triggers (row-level et statement-level) bloquent UPDATE, DELETE et TRUNCATE
        // 1) Sous le rôle de migration
        // 2) Sous un rôle propriétaire non-superutilisateur (NOSUPERUSER)
        using var migrationDb = _factory.CreateMigrationDbContext();

        var uid = $"04TRG{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        var audit = new CardAuditLog
        {
            OrganizationId = OrganizationDefaults.DemoOrganizationId,
            CardUid = uid,
            Action = "TRIGGER_TEST",
            NewBalanceMillimes = 2000,
            NewStatus = "Active",
            Actor = "AUDITOR",
            CreatedAt = DateTimeOffset.UtcNow
        };
        migrationDb.CardAuditLogs.Add(audit);
        await migrationDb.SaveChangesAsync();

        var auditId = audit.Id;

        // Partie A : Sous le rôle de migration
        var updateEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await migrationDb.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CardAuditLogs\" SET \"Reason\" = 'tampered' WHERE \"Id\" = {auditId}");
        });
        Assert.Equal("23000", updateEx.SqlState);
        Assert.Contains("append-only", updateEx.MessageText);

        var deleteEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await migrationDb.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CardAuditLogs\" WHERE \"Id\" = {auditId}");
        });
        Assert.Equal("23000", deleteEx.SqlState);
        Assert.Contains("append-only", deleteEx.MessageText);

        var truncateEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await migrationDb.Database.ExecuteSqlRawAsync("TRUNCATE TABLE \"CardAuditLogs\";");
        });
        Assert.Equal("23000", truncateEx.SqlState);
        Assert.Contains("append-only", truncateEx.MessageText);

        // Partie B : Sous un rôle propriétaire strictement NON-SUPERUTILISATEUR (NOSUPERUSER)
        // Exécuté dans une transaction isolée avec SAVEPOINTs pour garantir un nettoyage atomique
        await using var conn = (NpgsqlConnection)migrationDb.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
        {
            await conn.OpenAsync();
        }

        await using var ownerTx = await conn.BeginTransactionAsync();
        const string nonSuperOwnerRole = "janus_test_nonsuper_owner";
        try
        {
            await using (var setupCmd = conn.CreateCommand())
            {
                setupCmd.Transaction = ownerTx;
                setupCmd.CommandText = $@"
                    {ProvisioningLock.AcquireSql}
                    DROP ROLE IF EXISTS {nonSuperOwnerRole};
                    CREATE ROLE {nonSuperOwnerRole} WITH NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
                    GRANT USAGE ON SCHEMA public TO {nonSuperOwnerRole};
                    ALTER TABLE ""CardAuditLogs"" OWNER TO {nonSuperOwnerRole};
                    ALTER SEQUENCE ""CardAuditLogs_Id_seq"" OWNER TO {nonSuperOwnerRole};
                    SET LOCAL ROLE {nonSuperOwnerRole};";
                await setupCmd.ExecuteNonQueryAsync();
            }

            await using (var checkSuperCmd = conn.CreateCommand())
            {
                checkSuperCmd.Transaction = ownerTx;
                checkSuperCmd.CommandText = "SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user;";
                var isSuper = (bool)(await checkSuperCmd.ExecuteScalarAsync())!;
                Assert.False(isSuper, "Test owner role must be strictly non-superuser.");
            }

            // 1. Tentative d'UPDATE par le propriétaire non-superutilisateur -> bloqué par le trigger (23000)
            await ownerTx.SaveAsync("sp_owner_update");
            var ownerUpdateEx = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = ownerTx;
                cmd.CommandText = $"UPDATE \"CardAuditLogs\" SET \"Reason\" = 'owner_tamper' WHERE \"Id\" = {auditId};";
                await cmd.ExecuteNonQueryAsync();
            });
            Assert.Equal("23000", ownerUpdateEx.SqlState);
            await ownerTx.RollbackAsync("sp_owner_update");

            // 2. Tentative de DELETE par le propriétaire non-superutilisateur -> bloqué par le trigger (23000)
            await ownerTx.SaveAsync("sp_owner_delete");
            var ownerDeleteEx = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = ownerTx;
                cmd.CommandText = $"DELETE FROM \"CardAuditLogs\" WHERE \"Id\" = {auditId};";
                await cmd.ExecuteNonQueryAsync();
            });
            Assert.Equal("23000", ownerDeleteEx.SqlState);
            await ownerTx.RollbackAsync("sp_owner_delete");

            // 3. Tentative de TRUNCATE par le propriétaire non-superutilisateur -> bloqué par le trigger statement-level (23000)
            await ownerTx.SaveAsync("sp_owner_truncate");
            var ownerTruncateEx = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = ownerTx;
                cmd.CommandText = "TRUNCATE TABLE \"CardAuditLogs\";";
                await cmd.ExecuteNonQueryAsync();
            });
            Assert.Equal("23000", ownerTruncateEx.SqlState);
            Assert.Contains("append-only", ownerTruncateEx.MessageText);
            await ownerTx.RollbackAsync("sp_owner_truncate");
        }
        finally
        {
            await ownerTx.RollbackAsync();
        }

        // Vérification finale : l'enregistrement d'audit est toujours intact
        using var verifyDb = _factory.CreateDbContext();
        var untouched = await verifyDb.CardAuditLogs.SingleAsync(a => a.Id == auditId);
        Assert.Equal("TRIGGER_TEST", untouched.Action);
    }

    [Fact]
    public async Task SEC_PRV_LOCK_TestTruncateLock_IsTheProvisioningLock_AndProvisioningWaitsForIt()
    {
        // Les tests de trigger prennent ProvisioningLock avant leurs TRUNCATE … CASCADE du propriétaire. Ce test vérifie
        // que c'est bien le verrou du provisionnement : tant qu'un test le tient, EnsureProvisionedAsync attend.
        await using var conn = new NpgsqlConnection(_factory.MigrationConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ProvisioningLock.AcquireAsync(conn, tx);

        var provisioning = Task.Run(async () =>
        {
            await using var migrationDb = _factory.CreateMigrationDbContext();
            await PostgresLeastPrivilegeProvisioner.EnsureProvisionedAsync(
                migrationDb, _factory.RuntimeConnectionString, _factory.MigrationConnectionString);
        });

        await using (var probe = new NpgsqlConnection(_factory.MigrationConnectionString))
        {
            await probe.OpenAsync();
            await using var waiting = new NpgsqlCommand(
                "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND classid = @c AND objid = @o AND objsubid = 2", probe);
            waiting.Parameters.AddWithValue("c", ProvisioningLock.ClassId);
            waiting.Parameters.AddWithValue("o", ProvisioningLock.ObjectId);
            var deadline = Stopwatch.StartNew();
            while ((long)(await waiting.ExecuteScalarAsync())! == 0)
            {
                Assert.False(provisioning.IsCompleted, "provisioning finished while the test held ProvisioningLock: the keys differ");
                Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(30), "provisioning never waited for ProvisioningLock");
                await Task.Delay(50);
            }
        }

        Assert.False(provisioning.IsCompleted);
        await tx.RollbackAsync();
        await provisioning.WaitAsync(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task SEC_LOT2B_05_RuntimeRole_CannotDeleteOrMutateFinancialLedgerTables()
    {
        // Vérifie que le rôle runtime ne peut supprimer aucune ligne de Cards, Validations, FareTransactions ou WalletLedgerEntries,
        // ni modifier (UPDATE) Validations et les tables figées du porte-monnaie (lot 7.3b).
        using var db = _factory.CreateDbContext();

        var uid = $"04DEL{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        var card = new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = uid, Status = CardStatus.Active, Label = "Immutable Card" };
        db.Cards.Add(card);
        await db.SaveChangesAsync();

        foreach (var sql in new[]
        {
            "DELETE FROM \"Validations\";",
            "UPDATE \"Validations\" SET \"Reason\" = 'TAMPERED';",
            "DELETE FROM \"FareTransactions\";",
            "UPDATE \"FareTransactions\" SET \"AmountMillimes\" = 0;",
            "DELETE FROM \"WalletLedgerEntries\";",
            "UPDATE \"WalletLedgerEntries\" SET \"AmountMillimes\" = 0;",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
            Assert.Equal("42501", ex.SqlState);
        }

        var deleteCardsEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"Cards\" WHERE \"Uid\" = {uid}");
        });
        Assert.Equal("42501", deleteCardsEx.SqlState);
    }

    /// <summary>Insertions directes dans les deux tables figées (SQL fixe, identifiants de carte existants).</summary>
    private static string[] LegacyWalletInserts(int cardId, string uid) =>
    [
        "INSERT INTO \"WalletLedgerEntries\" (\"OrganizationId\", \"CardId\", \"CardUid\", \"EntryType\", \"AmountMillimes\", \"BalanceAfterMillimes\", \"IdempotencyKey\", \"Actor\", \"CreatedAt\") "
            + $"VALUES (1, {cardId}, '{uid}', 'ADMIN_CREDIT', 1000, 1000, 'credit:{Guid.NewGuid()}', 'TEST', now())",
        "INSERT INTO \"FareTransactions\" (\"OrganizationId\", \"CardId\", \"CardUid\", \"TerminalId\", \"EventId\", \"AmountMillimes\", \"BalanceAfterMillimes\", \"CreatedAt\") "
            + $"VALUES (1, {cardId}, '{uid}', 'TERM-TEST-01', '{Guid.NewGuid()}', 1500, 0, now())",
    ];

    private async Task<(int Id, string Uid)> CreateZeroBalanceCardAsync(string prefix)
    {
        using var db = _factory.CreateDbContext();
        return await CreateZeroBalanceCardAsync(prefix, db);
    }

    private static async Task<(int Id, string Uid)> CreateZeroBalanceCardAsync(string prefix, JanusDbContext db)
    {
        var uid = $"{prefix}{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        var card = new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = uid, Status = CardStatus.Active, Label = "Carte " + uid };
        db.Cards.Add(card);
        await db.SaveChangesAsync();
        return (card.Id, uid);
    }

    /// <summary>Droits de janus_runtime sur le porte-monnaie figé : lecture seule, solde non modifiable.</summary>
    private static async Task AssertLegacyWalletReadOnlyForRuntimeAsync(string migrationConnectionString, string runtimeConnectionString)
    {
        var runtimeUser = new NpgsqlConnectionStringBuilder(runtimeConnectionString).Username!;
        await using var conn = new NpgsqlConnection(migrationConnectionString);
        await conn.OpenAsync();
        foreach (var table in new[] { "WalletLedgerEntries", "FareTransactions" })
        {
            Assert.True(await HasTablePrivilegeAsync(conn, runtimeUser, table, "SELECT"), table);
            foreach (var privilege in new[] { "INSERT", "UPDATE", "DELETE", "TRUNCATE" })
            {
                Assert.False(await HasTablePrivilegeAsync(conn, runtimeUser, table, privilege), $"{table} {privilege}");
            }
        }
        await using (var column = new NpgsqlCommand("SELECT has_column_privilege(@role, 'public.\"Cards\"', 'BalanceMillimes', 'UPDATE')", conn))
        {
            column.Parameters.AddWithValue("role", runtimeUser);
            Assert.False((bool)(await column.ExecuteScalarAsync())!, "Cards.BalanceMillimes UPDATE");
        }

        // Et en pratique : le runtime ne peut ni écrire dans les tables figées ni changer un solde (42501 avant tout déclencheur).
        using var db = new JanusDbContext(new DbContextOptionsBuilder<JanusDbContext>().UseNpgsql(runtimeConnectionString).Options);
        var (cardId, uid) = await CreateZeroBalanceCardAsync("04RO", db);
        foreach (var sql in LegacyWalletInserts(cardId, uid))
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
            Assert.Equal("42501", ex.SqlState);
        }
        var balanceEx = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Cards\" SET \"BalanceMillimes\" = 1000 WHERE \"Id\" = {cardId}"));
        Assert.Equal("42501", balanceEx.SqlState);
    }

    private static async Task<bool> HasTablePrivilegeAsync(NpgsqlConnection conn, string role, string table, string privilege)
    {
        await using var cmd = new NpgsqlCommand("SELECT has_table_privilege(@role, format('public.%I', @table::text), @privilege)", conn);
        cmd.Parameters.AddWithValue("role", role);
        cmd.Parameters.AddWithValue("table", table);
        cmd.Parameters.AddWithValue("privilege", privilege);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task SEC_LOT7_3B_06_LegacyWallet_IsReadOnlyForTheRuntimeRole()
    {
        await AssertLegacyWalletReadOnlyForRuntimeAsync(_factory.MigrationConnectionString, _factory.RuntimeConnectionString);
    }

    [Fact]
    public async Task SEC_LOT7_3B_07_LegacyWallet_RemainsReadOnly_AfterTheProvisionerRunsAgainAtRestart()
    {
        // Dérive volontaire des droits (un GRANT manuel, une ancienne version du provisionneur...), puis redémarrage de l'API :
        // le provisionneur, rejoué à chaque démarrage, doit rendre les deux tables figées de nouveau en lecture seule et
        // retirer l'UPDATE du solde. Sans la liste v_read_only_tables, sa boucle redonnerait SELECT, INSERT à toutes les tables.
        // Base propre à ce test : la dérive y reste visible jusqu'au redémarrage, et un test parallèle qui vérifie les droits
        // de la base partagée la lirait (PRV03, CI de main après la PR #71).
        var tempDbName = $"janus_sec_73b_{Guid.NewGuid():N}"[..27];
        using var adminDb = _factory.CreateMigrationDbContext();
#pragma warning disable EF1002 // Nom de base généré par le test, jamais issu d'une entrée.
        await adminDb.Database.ExecuteSqlRawAsync($"CREATE DATABASE \"{tempDbName}\";");
#pragma warning restore EF1002
        var migration = new NpgsqlConnectionStringBuilder(_factory.MigrationConnectionString) { Database = tempDbName }.ConnectionString;
        var runtime = new NpgsqlConnectionStringBuilder(_factory.RuntimeConnectionString) { Database = tempDbName }.ConnectionString;
        var runtimeUser = new NpgsqlConnectionStringBuilder(runtime).Username!;
        try
        {
            await StartApiAsync(migration, runtime);
            await AssertLegacyWalletReadOnlyForRuntimeAsync(migration, runtime);

            await using (var conn = new NpgsqlConnection(migration))
            {
                await conn.OpenAsync();
                // Texte SQL constant : le rôle passe en paramètre et n'est cité qu'en SQL (format %I).
                await using (var role = new NpgsqlCommand("SELECT set_config('janus.test_runtime_role', @role, false)", conn))
                {
                    role.Parameters.AddWithValue("role", runtimeUser);
                    await role.ExecuteScalarAsync();
                }
                await using var grant = new NpgsqlCommand(
                    """
                    DO $$
                    DECLARE r text := current_setting('janus.test_runtime_role');
                    BEGIN
                        EXECUTE format('GRANT INSERT ON TABLE public."WalletLedgerEntries", public."FareTransactions" TO %I', r);
                        EXECUTE format('GRANT UPDATE ("BalanceMillimes") ON TABLE public."Cards" TO %I', r);
                    END $$;
                    """, conn);
                await grant.ExecuteNonQueryAsync();
                Assert.True(await HasTablePrivilegeAsync(conn, runtimeUser, "WalletLedgerEntries", "INSERT"), "the drift must be real");
            }

            await StartApiAsync(migration, runtime);
            await AssertLegacyWalletReadOnlyForRuntimeAsync(migration, runtime);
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

    /// <summary>Démarrage complet de l'API sur une base : migrations puis provisionnement des droits (DatabaseMigrationRunner).</summary>
    private static async Task StartApiAsync(string migrationConnectionString, string runtimeConnectionString)
    {
        await using var api = new JanusApiFactory();
        api.ExtraSettings["ConnectionStrings:MigrationDb"] = migrationConnectionString;
        api.ExtraSettings["ConnectionStrings:JanusDb"] = runtimeConnectionString;
        using var client = api.CreateClient();
        using var health = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task SEC_LOT7_3B_08_FreezeTriggers_BlockTheOwnerToo()
    {
        // Les déclencheurs de FreezeLegacyWallet protègent contre l'erreur et l'accident, y compris via janus_app (propriétaire).
        // La base de test n'a aucune ligne historique : UPDATE et DELETE ligne à ligne sur les tables figées sont vérifiés par
        // FreezeLegacyWalletMigrationTests, sur une base qui en contient.
        var (cardId, uid) = await CreateZeroBalanceCardAsync("04FZ");
        using var owner = _factory.CreateMigrationDbContext();

        var statements = new List<string>(LegacyWalletInserts(cardId, uid))
        {
            $"UPDATE \"Cards\" SET \"BalanceMillimes\" = 1000 WHERE \"Id\" = {cardId};",
            $"UPDATE \"Cards\" SET \"BalanceMillimes\" = -100 WHERE \"Id\" = {cardId};",
            $"INSERT INTO \"Cards\" (\"OrganizationId\", \"Uid\", \"Status\", \"Label\", \"BalanceMillimes\") VALUES (1, '{uid}X', 0, 'Carte à solde', 500);",
        };

        foreach (var sql in statements)
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => owner.Database.ExecuteSqlRawAsync(sql));
            Assert.True(ex.SqlState == "23000", $"{sql} -> {ex.SqlState} {ex.MessageText}");
        }

        // TRUNCATE (déclencheur d'instruction) : sous le verrou du provisionnement, comme tout TRUNCATE du propriétaire (ProvisioningLock).
        await using (var tx = await owner.Database.BeginTransactionAsync())
        {
            await ProvisioningLock.AcquireAsync(owner.Database);
            var truncateEx = await Assert.ThrowsAsync<PostgresException>(() => owner.Database.ExecuteSqlRawAsync("TRUNCATE \"FareTransactions\";"));
            Assert.Equal("23000", truncateEx.SqlState);
        }

        // Une carte sans solde se crée et son statut ou son libellé changent toujours.
        var zeroUid = uid + "Z";
        await owner.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"Cards\" (\"OrganizationId\", \"Uid\", \"Status\", \"Label\", \"BalanceMillimes\") VALUES (1, {zeroUid}, 0, 'Carte sans solde', 0);");
        Assert.Equal(1, await owner.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Cards\" SET \"Label\" = 'Renommée', \"Status\" = 1 WHERE \"Id\" = {cardId};"));
    }

    [Fact]
    public async Task SEC_LOT2B_08_MigrationRole_CanApplyMigrationsAndAccessHistoryTable_WhileRuntimeIsIsolated()
    {
        // Vérifie que le rôle de migration peut lire et écrire la table __EFMigrationsHistory
        using var migrationDb = _factory.CreateMigrationDbContext();
        var historyRows = await migrationDb.Database.SqlQueryRaw<string>("SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\"").ToListAsync();
        Assert.Contains(historyRows, m => m.Contains("AddCardAuditLogsProtectionTrigger"));

        // Vérifie que le rôle runtime ne peut ni lire, ni modifier, ni supprimer la table __EFMigrationsHistory
        using var runtimeDb = _factory.CreateDbContext();
        var selectEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await runtimeDb.Database.SqlQueryRaw<string>("SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\"").ToListAsync();
        });
        Assert.Equal("42501", selectEx.SqlState);

        var dropEx = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await runtimeDb.Database.ExecuteSqlRawAsync("DROP TABLE \"__EFMigrationsHistory\";");
        });
        Assert.Equal("42501", dropEx.SqlState);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // ADR-012 : les migrations tournent sous un rôle propriétaire qui n'administre rien.
    public async Task SEC_LOT2B1_09_InitScript_And_Migrations_WorkOnFreshEmptyDb_And_ExistingMigratedDb_Idempotently(bool separateOwner)
    {
        // Teste de bout en bout (sans altérer la base principale ni aucun volume utilisateur) :
        // 1. L'exécution de init-postgres-least-privilege.sh sur une base PostgreSQL vierge (0 table)
        // 2. L'application des migrations EF Core et du provisionnement sur cette base vierge
        // 3. La ré-exécution idempotente de init-postgres-least-privilege.sh sur la base désormais migrée
        // 4. L'application effective des privilèges DML et des triggers sous le rôle runtime
        var suffix = Guid.NewGuid().ToString("N")[..8].ToLowerInvariant();
        var tempDbName = $"janus_fresh_2b1_{suffix}";
        var tempRuntimeRole = $"janus_rt_{suffix}";
        var tempRuntimePass = $"test-rt-pass-{suffix}-secure!";
        var scriptPath = FindRepoFile("scripts/init-postgres-least-privilege.sh");

        var migBuilder = new NpgsqlConnectionStringBuilder(_factory.MigrationConnectionString);
        (string User, string Password)? owner = separateOwner ? ($"janus_owner_{suffix}", $"test-owner-pass-{suffix}-secure!") : null;

        using var adminDb = _factory.CreateMigrationDbContext();
#pragma warning disable EF1002
        await adminDb.Database.ExecuteSqlRawAsync($"CREATE DATABASE \"{tempDbName}\";");
#pragma warning restore EF1002

        try
        {
            // Étape 1 : Exécution du script sur la base VIERGE (avant toute migration EF Core)
            var (exitCode1, output1) = await RunInitScriptAsync(
                scriptPath,
                tempDbName,
                migBuilder.Username!,
                migBuilder.Password!,
                tempRuntimeRole,
                tempRuntimePass,
                owner: owner);

            Assert.True(exitCode1 == 0, $"Init script failed on fresh empty database (exit {exitCode1}): {output1}");
            Assert.DoesNotContain(tempRuntimePass, output1, StringComparison.Ordinal);
            Assert.DoesNotContain(migBuilder.Password!, output1, StringComparison.Ordinal);

            // Étape 2 : Exécution des migrations EF Core et du provisionnement sur la base initialisée
            var tempMigConn = new NpgsqlConnectionStringBuilder(_factory.MigrationConnectionString)
            {
                Database = tempDbName,
                Username = owner?.User ?? migBuilder.Username,
                Password = owner?.Password ?? migBuilder.Password
            }.ConnectionString;
            var tempRtConn = new NpgsqlConnectionStringBuilder(_factory.RuntimeConnectionString)
            {
                Database = tempDbName,
                Username = tempRuntimeRole,
                Password = tempRuntimePass
            }.ConnectionString;

            var tempMigOptions = new DbContextOptionsBuilder<JanusDbContext>().UseNpgsql(tempMigConn).Options;
            await using (var tempMigDb = new JanusDbContext(tempMigOptions))
            {
                await tempMigDb.Database.MigrateAsync();
                await PostgresLeastPrivilegeProvisioner.EnsureProvisionedAsync(tempMigDb, tempRtConn, tempMigConn);
                if (owner is not null)
                {
                    // Le rôle des migrations ne crée ni rôle ni base, et refuse un rôle d'API que personne n'a créé.
                    foreach (var sql in new[] { $"CREATE ROLE other_{suffix}", $"CREATE DATABASE other_{suffix}", $"ALTER ROLE {tempRuntimeRole} WITH SUPERUSER" })
                        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => tempMigDb.Database.ExecuteSqlRawAsync(sql))).SqlState);
                    var unknownRole = new NpgsqlConnectionStringBuilder(tempRtConn) { Username = $"janus_unknown_{suffix}" }.ConnectionString;
                    var missing = await Assert.ThrowsAsync<PostgresException>(() => PostgresLeastPrivilegeProvisioner.EnsureProvisionedAsync(tempMigDb, unknownRole, tempMigConn));
                    Assert.Contains("init-postgres-least-privilege.sh", missing.MessageText, StringComparison.Ordinal);
                }
            }

            // Étape 3 : Exécution du script sur la base DÉJÀ MIGRÉE + ré-exécution idempotente
            var (exitCode2, output2) = await RunInitScriptAsync(
                scriptPath,
                tempDbName,
                migBuilder.Username!,
                migBuilder.Password!,
                tempRuntimeRole,
                tempRuntimePass,
                owner: owner);
            Assert.True(exitCode2 == 0, $"Init script failed on migrated database (exit {exitCode2}): {output2}");

            var (exitCode3, output3) = await RunInitScriptAsync(
                scriptPath,
                tempDbName,
                migBuilder.Username!,
                migBuilder.Password!,
                tempRuntimeRole,
                tempRuntimePass,
                owner: owner);
            Assert.True(exitCode3 == 0, $"Init script failed on idempotent re-run (exit {exitCode3}): {output3}");

            // Étape 4 : Vérification des opérations légitimes et des blocages sous le rôle runtime dans cette nouvelle base
            var tempRtOptions = new DbContextOptionsBuilder<JanusDbContext>().UseNpgsql(tempRtConn).Options;
            await using (var tempRtDb = new JanusDbContext(tempRtOptions))
            {
                var card = new TransitCard { OrganizationId = OrganizationDefaults.DemoOrganizationId, Uid = "04FRESH001", Status = CardStatus.Active, Label = "Fresh DB Card" };
                tempRtDb.Cards.Add(card);
                tempRtDb.CardAuditLogs.Add(new CardAuditLog
                {
                    OrganizationId = OrganizationDefaults.DemoOrganizationId,
                    CardUid = "04FRESH001",
                    Action = "FRESH_INIT",
                    NewBalanceMillimes = 0,
                    NewStatus = "Active",
                    Actor = "SYSTEM",
                    CreatedAt = DateTimeOffset.UtcNow
                });
                await tempRtDb.SaveChangesAsync();

                var delEx = await Assert.ThrowsAsync<PostgresException>(async () =>
                {
                    await tempRtDb.Database.ExecuteSqlRawAsync("DELETE FROM \"CardAuditLogs\";");
                });
                Assert.Equal("42501", delEx.SqlState);

                // Lot 7.3b : après le script d'initialisation rejoué sur la base migrée, le porte-monnaie reste figé pour le runtime.
                foreach (var sql in LegacyWalletInserts(card.Id, card.Uid))
                {
                    var roEx = await Assert.ThrowsAsync<PostgresException>(() => tempRtDb.Database.ExecuteSqlRawAsync(sql));
                    Assert.Equal("42501", roEx.SqlState);
                }
                var balanceEx = await Assert.ThrowsAsync<PostgresException>(() =>
                    tempRtDb.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Cards\" SET \"BalanceMillimes\" = 1 WHERE \"Id\" = {card.Id}"));
                Assert.Equal("42501", balanceEx.SqlState);
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await adminDb.Database.ExecuteSqlAsync($@"
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = {tempDbName} AND pid <> pg_backend_pid();");
#pragma warning disable EF1002
            await adminDb.Database.ExecuteSqlRawAsync($"DROP DATABASE IF EXISTS \"{tempDbName}\";");
            await adminDb.Database.ExecuteSqlRawAsync($"DROP ROLE IF EXISTS \"{tempRuntimeRole}\";");
            await adminDb.Database.ExecuteSqlRawAsync($"DROP ROLE IF EXISTS \"janus_owner_{suffix}\";");
#pragma warning restore EF1002
        }
    }

    [Fact]
    public async Task SEC_LOT2B1_10_CardAuditLogs_Migration_DownAndUp_RestoresAllTriggers()
    {
        // Vérifie sur une base isolée le contrat de réversibilité Down() puis ré-application Up()
        // de la migration AddCardAuditLogsProtectionTrigger sans perturber les tests concurrents
        var tempDbName = $"janus_mig_2b1_{Guid.NewGuid():N}"[..26].ToLowerInvariant();
        using var adminDb = _factory.CreateMigrationDbContext();
#pragma warning disable EF1002
        await adminDb.Database.ExecuteSqlRawAsync($"CREATE DATABASE \"{tempDbName}\";");
#pragma warning restore EF1002

        try
        {
            var tempMigConn = new NpgsqlConnectionStringBuilder(_factory.MigrationConnectionString) { Database = tempDbName }.ConnectionString;
            var tempRtConn = new NpgsqlConnectionStringBuilder(_factory.RuntimeConnectionString) { Database = tempDbName }.ConnectionString;
            var tempMigOptions = new DbContextOptionsBuilder<JanusDbContext>().UseNpgsql(tempMigConn).Options;

            await using var migrationDb = new JanusDbContext(tempMigOptions);
            await migrationDb.Database.MigrateAsync();

            var migrator = migrationDb.GetService<IMigrator>();

            // 1. Génère et vérifie le script Down de AddCardAuditLogsProtectionTrigger
            var downScript = migrator.GenerateScript(
                fromMigration: "20261019215017_AddCardAuditLogsProtectionTrigger",
                toMigration: "20261016182125_AddCheckConstraintBalanceNonNegative");
            Assert.Contains("DROP TRIGGER IF EXISTS trg_protect_card_audit_logs_truncate", downScript);
            Assert.Contains("DROP TRIGGER IF EXISTS trg_protect_card_audit_logs", downScript);
            Assert.Contains("DROP FUNCTION IF EXISTS prevent_card_audit_logs_tampering", downScript);

            // Exécute Down() (retour à la migration précédente)
            await migrator.MigrateAsync("20261016182125_AddCheckConstraintBalanceNonNegative");

            // 2. Ré-applique la migration Up() et le provisionnement
            await migrator.MigrateAsync("20261019215017_AddCardAuditLogsProtectionTrigger");
            await PostgresLeastPrivilegeProvisioner.EnsureProvisionedAsync(
                migrationDb,
                tempRtConn,
                tempMigConn);

            // 3. Vérifie que les deux triggers (row-level et statement-level) sont de nouveau actifs.
            // SQL brut : à ce stade le schéma est celui de 2026-10-19 (sans les colonnes ajoutées par les migrations suivantes,
            // dont OrganizationId au Lot 5A), le modèle EF courant ne peut donc pas être utilisé pour l'insertion.
            await migrationDb.Database.ExecuteSqlRawAsync(@"
                INSERT INTO ""CardAuditLogs"" (""CardUid"", ""Action"", ""NewBalanceMillimes"", ""NewStatus"", ""Actor"", ""CreatedAt"")
                VALUES ('04DOWNUP01', 'MIG_TEST', 1000, 'Active', 'ADMIN', now());");

            var updateEx = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await migrationDb.Database.ExecuteSqlRawAsync("UPDATE \"CardAuditLogs\" SET \"Reason\" = 'tampered';");
            });
            Assert.Equal("23000", updateEx.SqlState);

            var truncateEx = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await migrationDb.Database.ExecuteSqlRawAsync("TRUNCATE TABLE \"CardAuditLogs\";");
            });
            Assert.Equal("23000", truncateEx.SqlState);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await adminDb.Database.ExecuteSqlAsync($@"
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = {tempDbName} AND pid <> pg_backend_pid();");
#pragma warning disable EF1002
            await adminDb.Database.ExecuteSqlRawAsync($"DROP DATABASE IF EXISTS \"{tempDbName}\";");
#pragma warning restore EF1002
        }
    }

    [Fact]
    public void SEC_LOT2B1_11_ProductionStartup_RejectsKnownDevDatabasePasswords_WithoutLeakingSecrets()
    {
        var strongTerm1 = "prod-t1-" + Guid.NewGuid().ToString("N");
        var strongTerm2 = "prod-t2-" + Guid.NewGuid().ToString("N");
        var strongAdmin = "prod-adm-" + Guid.NewGuid().ToString("N");
        var strongScrape = "prod-scr-" + Guid.NewGuid().ToString("N");
        var strongMigPass = "prod-mig-db-" + Guid.NewGuid().ToString("N");
        var strongRtPass = "prod-rt-db-" + Guid.NewGuid().ToString("N");

        // Cas 1 : Mot de passe runtime par défaut connu en Production -> rejeté sans fuite du secret
        using var badRuntimePassFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:SkipMigration"] = "true",
                    ["ConnectionStrings:JanusDb"] = "Host=localhost;Port=5433;Database=janus_db;Username=janus_runtime;Password=local-dev-runtime-password-change-me",
                    ["ConnectionStrings:MigrationDb"] = $"Host=localhost;Port=5433;Database=janus_db;Username=janus_app;Password={strongMigPass}",
                    ["TerminalAuth:DemoToken"] = strongTerm1,
                    ["TerminalAuth:Terminal2Token"] = strongTerm2,
                    ["AdminAuth:DemoToken"] = strongAdmin,
                    ["Accounts:SecretKey"] = JanusApiFactory.AccountsSecretKey,
                    ["EquipmentTls:Required"] = "false",
                    ["MetricsAuth:ScrapeToken"] = strongScrape
                });
            });
        });

        var exRt = Assert.ThrowsAny<Exception>(() => badRuntimePassFactory.CreateClient());
        Assert.Contains("ConnectionStrings:JanusDb", exRt.ToString());
        Assert.DoesNotContain("local-dev-runtime-password-change-me", exRt.ToString());

        // Cas 2 : Mot de passe de migration par défaut connu en Staging -> rejeté sans fuite du secret
        using var badMigrationPassFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Staging");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:SkipMigration"] = "false",
                    ["ConnectionStrings:JanusDb"] = $"Host=localhost;Port=5433;Database=janus_db;Username=janus_runtime;Password={strongRtPass}",
                    ["ConnectionStrings:MigrationDb"] = "Host=localhost;Port=5433;Database=janus_db;Username=janus_app;Password=local-dev-db-password-change-me",
                    ["TerminalAuth:DemoToken"] = strongTerm1,
                    ["TerminalAuth:Terminal2Token"] = strongTerm2,
                    ["AdminAuth:DemoToken"] = strongAdmin,
                    ["Accounts:SecretKey"] = JanusApiFactory.AccountsSecretKey,
                    ["EquipmentTls:Required"] = "false",
                    ["MetricsAuth:ScrapeToken"] = strongScrape
                });
            });
        });

        var exMig = Assert.ThrowsAny<Exception>(() => badMigrationPassFactory.CreateClient());
        Assert.Contains("ConnectionStrings:MigrationDb", exMig.ToString());
        Assert.DoesNotContain("local-dev-db-password-change-me", exMig.ToString());

        // Cas 3 : Placeholder 'change_me_runtime_only' en Production -> explicitement rejeté sans fuite du secret
        Assert.True(PostgresLeastPrivilegeProvisioner.IsKnownDevelopmentPassword("change_me_runtime_only"));
        using var badChangeMeRuntimeOnlyFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:SkipMigration"] = "true",
                    ["ConnectionStrings:JanusDb"] = "Host=localhost;Port=5433;Database=janus_db;Username=janus_runtime;Password=change_me_runtime_only",
                    ["ConnectionStrings:MigrationDb"] = "",
                    ["TerminalAuth:DemoToken"] = strongTerm1,
                    ["TerminalAuth:Terminal2Token"] = strongTerm2,
                    ["AdminAuth:DemoToken"] = strongAdmin,
                    ["Accounts:SecretKey"] = JanusApiFactory.AccountsSecretKey,
                    ["EquipmentTls:Required"] = "false",
                    ["MetricsAuth:ScrapeToken"] = strongScrape
                });
            });
        });

        var exChangeMe = Assert.ThrowsAny<Exception>(() => badChangeMeRuntimeOnlyFactory.CreateClient());
        Assert.Contains("ConnectionStrings:JanusDb", exChangeMe.ToString());
        Assert.DoesNotContain("change_me_runtime_only", exChangeMe.ToString());
    }

    [Fact]
    public void SEC_LOT2B1_12_ProductionStartup_EnforcesRoleSeparation_And_SupportsSkipMigrationWithoutMigrationSecret()
    {
        var strongTerm1 = "prod-t1-" + Guid.NewGuid().ToString("N");
        var strongTerm2 = "prod-t2-" + Guid.NewGuid().ToString("N");
        var strongAdmin = "prod-adm-" + Guid.NewGuid().ToString("N");
        var strongScrape = "prod-scr-" + Guid.NewGuid().ToString("N");
        var strongRtPass = "prod-rt-db-" + Guid.NewGuid().ToString("N");
        var strongMigPass = "prod-mig-db-" + Guid.NewGuid().ToString("N");

        // Cas 1 : Même utilisateur PostgreSQL pour JanusDb et MigrationDb -> rejeté
        using var sameUserFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:SkipMigration"] = "true",
                    ["ConnectionStrings:JanusDb"] = $"Host=localhost;Port=5433;Database=janus_db;Username=janus_app;Password={strongRtPass}",
                    ["ConnectionStrings:MigrationDb"] = $"Host=localhost;Port=5433;Database=janus_db;Username=janus_app;Password={strongMigPass}",
                    ["TerminalAuth:DemoToken"] = strongTerm1,
                    ["TerminalAuth:Terminal2Token"] = strongTerm2,
                    ["AdminAuth:DemoToken"] = strongAdmin,
                    ["Accounts:SecretKey"] = JanusApiFactory.AccountsSecretKey,
                    ["EquipmentTls:Required"] = "false",
                    ["MetricsAuth:ScrapeToken"] = strongScrape
                });
            });
        });

        var exSameUser = Assert.ThrowsAny<Exception>(() => sameUserFactory.CreateClient());
        Assert.Contains("distinct PostgreSQL roles", exSameUser.ToString());

        // Cas 2 : SkipMigration=false mais MigrationDb absent -> rejeté
        using var missingMigFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:SkipMigration"] = "false",
                    ["ConnectionStrings:JanusDb"] = $"Host=localhost;Port=5433;Database=janus_db;Username=janus_runtime;Password={strongRtPass}",
                    ["ConnectionStrings:MigrationDb"] = "",
                    ["TerminalAuth:DemoToken"] = strongTerm1,
                    ["TerminalAuth:Terminal2Token"] = strongTerm2,
                    ["AdminAuth:DemoToken"] = strongAdmin,
                    ["Accounts:SecretKey"] = JanusApiFactory.AccountsSecretKey,
                    ["EquipmentTls:Required"] = "false",
                    ["MetricsAuth:ScrapeToken"] = strongScrape
                });
            });
        });

        var exMissingMig = Assert.ThrowsAny<Exception>(() => missingMigFactory.CreateClient());
        Assert.Contains("ConnectionStrings:MigrationDb", exMissingMig.ToString());

        // Cas 3 : SkipMigration=true et MigrationDb omis -> accepté (permet de ne pas exposer le secret de migration au conteneur runtime)
        using var isolatedRuntimeFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:SkipMigration"] = "true",
                    ["ConnectionStrings:JanusDb"] = $"Host=localhost;Port=5433;Database=janus_db;Username=janus_runtime;Password={strongRtPass}",
                    ["ConnectionStrings:MigrationDb"] = "",
                    ["TerminalAuth:DemoToken"] = strongTerm1,
                    ["TerminalAuth:Terminal2Token"] = strongTerm2,
                    ["AdminAuth:DemoToken"] = strongAdmin,
                    ["Accounts:SecretKey"] = JanusApiFactory.AccountsSecretKey,
                    ["EquipmentTls:Required"] = "false",
                    ["MetricsAuth:ScrapeToken"] = strongScrape
                });
            });
        });

        using var client = isolatedRuntimeFactory.CreateClient();
        Assert.NotNull(client);
    }

    /// <summary>ADR-012 : hors Development, une base jointe par le réseau l'est en TLS, serveur vérifié.</summary>
    [Theory]
    [InlineData("Host=db", false)]
    [InlineData("Host=db;SSL Mode=Require", false)]
    [InlineData("Host=db;SSL Mode=VerifyCA", false)]
    [InlineData("Host=localhost,db", false)]
    [InlineData("Host=localhost.example.com", false)]
    [InlineData("Host=db;SSL Mode=VerifyFull", true)]
    [InlineData("Host=localhost:5433", true)]
    [InlineData("Host=127.0.0.1", true)]
    [InlineData("Host=/var/run/postgresql", true)]
    public void SEC_TLS_01_ProductionDatabaseOverTheNetwork_NeedsAVerifiedServer(string target, bool accepted)
    {
        string For(string user) => $"{target};Database=janus_db;Username={user};Password=A-long-enough-secret";
        const string Local = "Host=localhost;Database=janus_db;Password=A-long-enough-secret;Username=";
        void Check(string runtime, string migration) => PostgresLeastPrivilegeProvisioner.ValidateProductionDatabaseConfiguration(runtime, migration, skipMigration: false);
        if (accepted)
        {
            Check(For("janus_runtime"), For("janus_app"));
            return;
        }
        Assert.Contains("JanusDb", Assert.Throws<InvalidOperationException>(() => Check(For("janus_runtime"), Local + "janus_app")).Message, StringComparison.Ordinal);
        Assert.Contains("MigrationDb", Assert.Throws<InvalidOperationException>(() => Check(Local + "janus_runtime", For("janus_app"))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SEC_LOT2C_13_InitScript_InProductionEnvironment_RejectsKnownDevPasswords_WithNonZeroExitCode()
    {
        var scriptPath = FindRepoFile("scripts/init-postgres-least-privilege.sh");

        // Cas 1 : Mot de passe admin de développement en environnement Production -> rejeté (exit 1) sans fuite du secret
        var (exitCodeAdminDev, outputAdminDev) = await RunInitScriptAsync(
            scriptPath,
            "janus_db",
            "janus_app",
            "local-dev-db-password-change-me",
            "janus_runtime",
            "StrongRuntimePass_999999!",
            environmentMode: "Production");

        Assert.NotEqual(0, exitCodeAdminDev);
        Assert.Contains("POSTGRES_PASSWORD must be a strong non-default secret", outputAdminDev);
        Assert.DoesNotContain("local-dev-db-password-change-me", outputAdminDev);
        Assert.DoesNotContain("StrongRuntimePass_999999!", outputAdminDev);

        // Cas 2 : Mot de passe runtime de développement en environnement Production -> rejeté (exit 1) sans fuite du secret
        var (exitCodeRuntimeDev, outputRuntimeDev) = await RunInitScriptAsync(
            scriptPath,
            "janus_db",
            "janus_app",
            "StrongAdminPass_999999!",
            "janus_runtime",
            "local-dev-runtime-password-change-me",
            environmentMode: "Production");

        Assert.NotEqual(0, exitCodeRuntimeDev);
        Assert.Contains("POSTGRES_RUNTIME_PASSWORD must be a strong non-default secret", outputRuntimeDev);
        Assert.DoesNotContain("local-dev-runtime-password-change-me", outputRuntimeDev);
        Assert.DoesNotContain("StrongAdminPass_999999!", outputRuntimeDev);

        // Cas 3 : Placeholder 'change_me_runtime_only' en environnement Production -> rejeté (exit 1) sans fuite du secret
        var (exitCodeChangeMeRuntime, outputChangeMeRuntime) = await RunInitScriptAsync(
            scriptPath,
            "janus_db",
            "janus_app",
            "StrongAdminPass_999999!",
            "janus_runtime",
            "change_me_runtime_only",
            environmentMode: "Production");

        Assert.NotEqual(0, exitCodeChangeMeRuntime);
        Assert.Contains("POSTGRES_RUNTIME_PASSWORD must be a strong non-default secret", outputChangeMeRuntime);
        Assert.DoesNotContain("change_me_runtime_only", outputChangeMeRuntime);

        // Cas 4 (ADR-012) : rôle de migration séparé, avec un mot de passe de développement ou sans mot de passe -> rejeté
        foreach (var (password, message) in new[] { ("local-dev-db-password-change-me", "POSTGRES_MIGRATION_PASSWORD must be a strong"), ("", "POSTGRES_MIGRATION_PASSWORD must be set") })
        {
            var (exitCode, output) = await RunInitScriptAsync(scriptPath, "janus_db", "postgres", "StrongAdminPass_999999!", "janus_runtime", "StrongRuntimePass_999999!",
                environmentMode: "Production", owner: ("janus_app", password));
            Assert.NotEqual(0, exitCode);
            Assert.Contains(message, output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SEC_LOT2C_14_MigrateOnlyMode_RejectsContradictoryOrMissingMigrationConfiguration()
    {
        // Cas 1 : MigrateOnly=true et SkipMigration=true simultanément -> rejeté au démarrage
        using var contradictoryFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:MigrateOnly"] = "true",
                    ["Database:SkipMigration"] = "true",
                    ["ConnectionStrings:JanusDb"] = _factory.RuntimeConnectionString,
                    ["ConnectionStrings:MigrationDb"] = _factory.MigrationConnectionString
                });
            });
        });

        var exContradictory = Assert.ThrowsAny<Exception>(() => contradictoryFactory.CreateClient());
        Assert.Contains("Database:MigrateOnly", exContradictory.ToString());

        // Cas 2 : MigrateOnly=true sans ConnectionStrings:MigrationDb -> rejeté au démarrage
        using var missingMigConnFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:MigrateOnly"] = "true",
                    ["Database:SkipMigration"] = "false",
                    ["ConnectionStrings:JanusDb"] = _factory.RuntimeConnectionString,
                    ["ConnectionStrings:MigrationDb"] = ""
                });
            });
        });

        var exMissingConn = Assert.ThrowsAny<Exception>(() => missingMigConnFactory.CreateClient());
        Assert.Contains("ConnectionStrings:MigrationDb", exMissingConn.ToString());
    }

    [Fact]
    public async Task SEC_LOT2C_15_MigrateOnlyProcess_WhenAuthenticationFailsWith28P01_ExitsCleanlyWithCode1AndDiagnosticLog()
    {
        var apiAssemblyPath = typeof(Program).Assembly.Location;
        Assert.True(File.Exists(apiAssemblyPath), $"Expected Janus.Api assembly at '{apiAssemblyPath}'.");

        var invalidMigBuilder = new NpgsqlConnectionStringBuilder(_factory.MigrationConnectionString)
        {
            Password = "invalid_migrator_password_test_28p01"
        };

        var psi = new ProcessStartInfo("dotnet", [apiAssemblyPath, "--migrate-only"])
        {
            WorkingDirectory = Path.GetDirectoryName(apiAssemblyPath)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        psi.Environment["Database__MigrateOnly"] = "true";
        psi.Environment["Database__SkipMigration"] = "false";
        psi.Environment["Database__MigrationMaxRetries"] = "2";
        psi.Environment["ConnectionStrings__JanusDb"] = _factory.RuntimeConnectionString;
        psi.Environment["ConnectionStrings__MigrationDb"] = invalidMigBuilder.ConnectionString;

        var sw = Stopwatch.StartNew();
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet --migrate-only process.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        sw.Stop();

        var combinedOutput = await stdoutTask + "\n" + await stderrTask;

        // Le processus doit terminer proprement avec le code 1 (et non 0, 134 SIGABRT ou 139 SIGSEGV) sans boucler sur les retries
        Assert.Equal(1, proc.ExitCode);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"Expected fail-fast on 28P01 without retry loop, but took {sw.Elapsed.TotalSeconds:F2}s.");
        Assert.Contains("Database migration or least-privilege provisioning failed", combinedOutput);
        Assert.Contains("sqlState=28P01", combinedOutput);
        Assert.DoesNotContain("invalid_migrator_password_test_28p01", combinedOutput);
    }

    private static string FindRepoFile(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate repository file '{relativePath}' starting from '{AppContext.BaseDirectory}'.");
    }

    private static async Task<(int ExitCode, string Output)> RunInitScriptAsync(
        string scriptPath,
        string dbName,
        string adminUser,
        string adminPassword,
        string runtimeUser,
        string runtimePassword,
        string environmentMode = "Development",
        (string User, string Password)? owner = null)
    {
        var psi = new ProcessStartInfo("bash", [scriptPath])
        {
            WorkingDirectory = Path.GetDirectoryName(Path.GetDirectoryName(scriptPath))!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        psi.Environment["ASPNETCORE_ENVIRONMENT"] = environmentMode;
        psi.Environment["POSTGRES_DB"] = dbName;
        psi.Environment["POSTGRES_USER"] = adminUser;
        psi.Environment["POSTGRES_PASSWORD"] = adminPassword;
        psi.Environment["POSTGRES_MIGRATION_USER"] = owner?.User;
        psi.Environment["POSTGRES_MIGRATION_PASSWORD"] = owner?.Password;
        psi.Environment["POSTGRES_RUNTIME_USER"] = runtimeUser;
        psi.Environment["POSTGRES_RUNTIME_PASSWORD"] = runtimePassword;

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start bash process.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        var output = await stdoutTask + "\n" + await stderrTask;
        return (proc.ExitCode, output);
    }
}
