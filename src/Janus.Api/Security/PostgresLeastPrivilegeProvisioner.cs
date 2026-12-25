using Janus.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Janus.Api.Security;

public static class PostgresLeastPrivilegeProvisioner
{
    private static readonly SemaphoreSlim ProvisionSemaphore = new(1, 1);

    private static readonly string[] KnownDevDatabasePasswords =
    [
        "local-dev-db-password-change-me",
        "local-dev-runtime-password-change-me",
        "change_me_runtime_only",
        "postgres",
        "password",
        "admin",
        "change-me",
        "change_me"
    ];

    public static bool IsKnownDevelopmentPassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return true;
        }

        var trimmed = password.Trim();
        if (trimmed.Contains("change-me", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("change_me", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return KnownDevDatabasePasswords.Any(candidate => string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase));
    }

    public static void ValidateProductionDatabaseConfiguration(
        string? runtimeConnectionString,
        string? migrationConnectionString,
        bool skipMigration)
    {
        if (string.IsNullOrWhiteSpace(runtimeConnectionString))
        {
            throw new InvalidOperationException(
                "Production configuration error: 'ConnectionStrings:JanusDb' must be configured in non-development environments.");
        }

        NpgsqlConnectionStringBuilder runtimeBuilder;
        try
        {
            runtimeBuilder = new NpgsqlConnectionStringBuilder(runtimeConnectionString);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            throw new InvalidOperationException(
                "Production configuration error: 'ConnectionStrings:JanusDb' format is invalid.", ex);
        }

        if (string.IsNullOrWhiteSpace(runtimeBuilder.Host) ||
            string.IsNullOrWhiteSpace(runtimeBuilder.Database) ||
            string.IsNullOrWhiteSpace(runtimeBuilder.Username) ||
            string.IsNullOrWhiteSpace(runtimeBuilder.Password))
        {
            throw new InvalidOperationException(
                "Production configuration error: 'ConnectionStrings:JanusDb' must specify Host, Database, Username, and Password in non-development environments.");
        }

        if (string.Equals(runtimeBuilder.Username.Trim(), "postgres", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Production configuration error: 'ConnectionStrings:JanusDb' cannot use the 'postgres' superuser role.");
        }

        if (runtimeBuilder.Password.Length < 12 || IsKnownDevelopmentPassword(runtimeBuilder.Password))
        {
            throw new InvalidOperationException(
                "Production configuration error: 'ConnectionStrings:JanusDb' must use a non-default database password (minimum 12 characters) in non-development environments.");
        }

        EnsureVerifiedTls(runtimeBuilder, "ConnectionStrings:JanusDb");

        if (!skipMigration && string.IsNullOrWhiteSpace(migrationConnectionString))
        {
            throw new InvalidOperationException(
                "Production configuration error: 'ConnectionStrings:MigrationDb' must be configured when 'Database:SkipMigration' is false in non-development environments.");
        }

        if (!string.IsNullOrWhiteSpace(migrationConnectionString))
        {
            NpgsqlConnectionStringBuilder migrationBuilder;
            try
            {
                migrationBuilder = new NpgsqlConnectionStringBuilder(migrationConnectionString);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                throw new InvalidOperationException(
                    "Production configuration error: 'ConnectionStrings:MigrationDb' format is invalid.", ex);
            }

            if (string.IsNullOrWhiteSpace(migrationBuilder.Host) ||
                string.IsNullOrWhiteSpace(migrationBuilder.Database) ||
                string.IsNullOrWhiteSpace(migrationBuilder.Username) ||
                string.IsNullOrWhiteSpace(migrationBuilder.Password))
            {
                throw new InvalidOperationException(
                    "Production configuration error: 'ConnectionStrings:MigrationDb' must specify Host, Database, Username, and Password in non-development environments.");
            }

            if (migrationBuilder.Password.Length < 12 || IsKnownDevelopmentPassword(migrationBuilder.Password))
            {
                throw new InvalidOperationException(
                    "Production configuration error: 'ConnectionStrings:MigrationDb' must use a non-default database password (minimum 12 characters) in non-development environments.");
            }

            EnsureVerifiedTls(migrationBuilder, "ConnectionStrings:MigrationDb");

            if (string.Equals(runtimeBuilder.Username.Trim(), migrationBuilder.Username.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Production configuration error: 'ConnectionStrings:JanusDb' (runtime role) and 'ConnectionStrings:MigrationDb' (migration role) must use distinct PostgreSQL roles.");
            }

            if (!string.Equals(runtimeBuilder.Database.Trim(), migrationBuilder.Database.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Production configuration error: 'ConnectionStrings:JanusDb' and 'ConnectionStrings:MigrationDb' must target the same database.");
            }
        }
    }

    /// <summary>
    /// ADR-012 : hors Development, une base jointe par le réseau l'est en TLS, avec un serveur dont le certificat et le nom sont vérifiés.
    /// Une base sur la même machine (boucle locale ou socket) n'est pas concernée.
    /// </summary>
    private static void EnsureVerifiedTls(NpgsqlConnectionStringBuilder builder, string settingName)
    {
        var overNetwork = builder.Host!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(host => !host.StartsWith('/') && !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase))
                && !(System.Net.IPAddress.TryParse(host, out var address) && System.Net.IPAddress.IsLoopback(address)));
        if (overNetwork && builder.SslMode != SslMode.VerifyFull)
        {
            throw new InvalidOperationException(
                $"Production configuration error: '{settingName}' must use 'SSL Mode=VerifyFull' to reach a database over the network in non-development environments.");
        }
    }

    public static async Task EnsureProvisionedAsync(
        JanusDbContext migrationDb,
        string? runtimeConnectionString,
        string? migrationConnectionString,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(migrationDb);

        await ProvisionSemaphore.WaitAsync(cancellationToken);
        try
        {
            await using var tx = await migrationDb.Database.BeginTransactionAsync(cancellationToken);

            // Verrou consultatif transactionnel PostgreSQL pour sérialiser les démarrages concurrents
            // (évite l'erreur catalogue XX000 'tuple concurrently updated' lorsque plusieurs hôtes démarrent en parallèle)
            await migrationDb.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(20261019, 2);", cancellationToken);

            // 1. Garantie idempotente des triggers d'immuabilité d'audit (UPDATE, DELETE et TRUNCATE)
            // même sur une base où la migration initiale 20261019215017 avait déjà été appliquée avant le Lot 2B.1
            const string ensureTriggersSql = @"
CREATE OR REPLACE FUNCTION prevent_card_audit_logs_tampering()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION 'CardAuditLogs is an append-only audit trail. Modifications and deletions are strictly prohibited.'
        USING ERRCODE = 'integrity_constraint_violation';
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_protect_card_audit_logs ON ""CardAuditLogs"";
CREATE TRIGGER trg_protect_card_audit_logs
BEFORE UPDATE OR DELETE ON ""CardAuditLogs""
FOR EACH ROW
EXECUTE FUNCTION prevent_card_audit_logs_tampering();

DROP TRIGGER IF EXISTS trg_protect_card_audit_logs_truncate ON ""CardAuditLogs"";
CREATE TRIGGER trg_protect_card_audit_logs_truncate
BEFORE TRUNCATE ON ""CardAuditLogs""
FOR EACH STATEMENT
EXECUTE FUNCTION prevent_card_audit_logs_tampering();
";
            await migrationDb.Database.ExecuteSqlRawAsync(ensureTriggersSql, cancellationToken);

            if (string.IsNullOrWhiteSpace(runtimeConnectionString) || string.IsNullOrWhiteSpace(migrationConnectionString))
            {
                await tx.CommitAsync(cancellationToken);
                return;
            }

            var runtimeBuilder = new NpgsqlConnectionStringBuilder(runtimeConnectionString);
            var migrationBuilder = new NpgsqlConnectionStringBuilder(migrationConnectionString);

            var runtimeUser = runtimeBuilder.Username?.Trim();
            var runtimePassword = runtimeBuilder.Password;
            var migrationUser = migrationBuilder.Username?.Trim();

            if (string.IsNullOrWhiteSpace(runtimeUser) ||
                string.IsNullOrWhiteSpace(runtimePassword) ||
                string.IsNullOrWhiteSpace(migrationUser) ||
                string.Equals(runtimeUser, migrationUser, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(runtimeUser, "postgres", StringComparison.OrdinalIgnoreCase))
            {
                await tx.CommitAsync(cancellationToken);
                return;
            }

            // REV-2B1-02 / Lot 2C: Réduction de surface dans les journaux PostgreSQL pendant le provisionnement du rôle.
            // Note de sécurité : log_statement et log_min_duration_statement sont des paramètres de contexte SUSET dans PostgreSQL.
            // Cette instruction prend effet lorsque le rôle de migration dispose de l'attribut superuser (ex: conteneur postgres:18)
            // et est ignorée sans erreur (insufficient_privilege) sous un rôle propriétaire non-superutilisateur.
            // Elle constitue une défense en profondeur locale à la transaction et non une garantie universelle contre un audit externe.
            const string suppressStatementLoggingSql = @"
DO $$
BEGIN
    EXECUTE 'SET LOCAL log_statement = ''none''';
    EXECUTE 'SET LOCAL log_min_duration_statement = -1';
EXCEPTION
    WHEN insufficient_privilege THEN
        NULL;
END $$;";
            await migrationDb.Database.ExecuteSqlRawAsync(suppressStatementLoggingSql, cancellationToken);

            // Injection paramétrée des identifiants en variables de transaction locales (is_local = true)
            // sans aucune interpolation de chaîne SQL non fiable
            var pRuntimeUser = new NpgsqlParameter("runtimeUser", runtimeUser);
            var pRuntimePass = new NpgsqlParameter("runtimePass", runtimePassword);
            var pMigrationUser = new NpgsqlParameter("migrationUser", migrationUser);

            await migrationDb.Database.ExecuteSqlRawAsync(
                "SELECT set_config('janus.runtime_user', @runtimeUser, true), set_config('janus.runtime_password', @runtimePass, true), set_config('janus.admin_user', @migrationUser, true);",
                [pRuntimeUser, pRuntimePass, pMigrationUser],
                cancellationToken);

            const string provisionRoleAndGrantsSql = @"
DO $$
DECLARE
    v_runtime_user text := current_setting('janus.runtime_user', true);
    v_runtime_password text := current_setting('janus.runtime_password', true);
    v_admin_user text := current_setting('janus.admin_user', true);
    v_table text;
    v_seq text;
    v_pair text[];
    -- Règle unique (Lot 4, affinée au Lot 5A) : toute table métier est append-only pour le runtime (SELECT, INSERT).
    -- Seules les colonnes listées ici reçoivent UPDATE (droits par colonne) : aucune table n'a d'UPDATE global,
    -- les colonnes d'identité (Uid, OrganizationId, TokenHash...) restent immuables pour le runtime.
    -- Aucun DELETE / TRUNCATE / DDL n'est jamais accordé. Toute modification : ici ET dans l'autre fichier, avec un test.
    v_column_updates text[] := ARRAY[
        ['Cards', 'Status'], ['Cards', 'Label'], ['Organizations', 'Status'],
        ['Terminals', 'Status'], ['Terminals', 'RevokedAt'], ['Terminals', 'RevokedBy'], ['Terminals', 'RevocationReason'],
        ['Holders', 'LastName'], ['Holders', 'FirstName'], ['Holders', 'BirthDate'], ['Holders', 'IdentityRevision'],
        ['Holders', 'ErasedAt'], ['Holders', 'ErasedBy'], ['HolderProofs', 'DocumentReference'], ['HolderProofs', 'Issuer'],
        ['Accounts', 'Status'], ['Accounts', 'CounterId'], ['Accounts', 'PasswordHash'], ['Accounts', 'PasswordChangedAt'],
        ['Accounts', 'MustChangePassword'], ['Accounts', 'SecondFactorSecret'], ['Accounts', 'SecondFactorEnabledAt'],
        ['Accounts', 'SecondFactorLastStep'], ['Accounts', 'FailedAttempts'], ['Accounts', 'LockedUntil'],
        ['Accounts', 'AccessGivenAt'], ['AccountDevices', 'FailedAttempts'], ['AccountDevices', 'LockedUntil'],
        ['AccountSessions', 'LastSeenAt'], ['AccountSessions', 'RevokedAt'], ['AccountSessions', 'EndReason'],
        ['BankMatches', 'CancelledAt'], ['BankMatches', 'CancelledBy'], ['BankMatches', 'CancelReason'],
        ['SubscriptionApplications', 'ProductId'], ['SubscriptionApplications', 'ProfileId'], ['SubscriptionApplications', 'RequestedFirstDay'],
        ['SubscriptionApplications', 'GuardianName'], ['SubscriptionApplications', 'Status'], ['SubscriptionApplications', 'PriceMillimes'],
        ['SubscriptionApplications', 'GridVersion'], ['SubscriptionApplications', 'SubmittedAt'], ['SubscriptionApplications', 'DecidedAt'],
        ['SubscriptionApplications', 'DecidedBy'], ['SubscriptionApplications', 'DecisionReason'], ['SubscriptionApplications', 'ProofId'],
        ['ApplicationFiles', 'Content'], ['ApplicationFiles', 'ErasedAt'],
        ['OnlinePayments', 'Status'], ['OnlinePayments', 'Method'], ['OnlinePayments', 'SettledAt'], ['OnlinePayments', 'RefundedAt'], ['OnlinePayments', 'RefundedBy'],
        ['DigitalPasses', 'BlockedAt'], ['DigitalPasses', 'BlockedBy'], ['DigitalPasses', 'BlockReason'],
        ['PassCredentials', 'ExpiresAt'], ['PassCredentials', 'RevokedAt'], ['Vehicles', 'LineCode']
    ];
    -- Lot 7.3b (ADR-010, R4) : tables figées du porte-monnaie retiré, en lecture seule pour le runtime (SELECT seul,
    -- ni INSERT ni colonne modifiable). Exception unique à la règle append-only ci-dessus ; mêmes listes dans l'autre fichier.
    v_read_only_tables text[] := ARRAY['WalletLedgerEntries', 'FareTransactions'];
BEGIN
    IF NOT (SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user) THEN
        -- ADR-012 : le rôle de migration n'administre pas les rôles ; celui de l'API est créé par init-postgres-least-privilege.sh.
        IF NOT EXISTS (
            SELECT 1 FROM pg_catalog.pg_roles
            WHERE rolname = v_runtime_user AND rolcanlogin
              AND NOT (rolsuper OR rolcreatedb OR rolcreaterole OR rolbypassrls OR rolreplication)
        ) THEN
            RAISE EXCEPTION 'The runtime role % must first be created, without any administrative attribute, by scripts/init-postgres-least-privilege.sh.', v_runtime_user
                USING ERRCODE = 'invalid_authorization_specification';
        END IF;
    ELSIF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format(
            'CREATE ROLE %I WITH LOGIN PASSWORD %L NOINHERIT NOCREATEDB NOCREATEROLE NOSUPERUSER NOBYPASSRLS NOREPLICATION',
            v_runtime_user,
            v_runtime_password
        );
    ELSE
        EXECUTE format(
            'ALTER ROLE %I WITH LOGIN PASSWORD %L NOINHERIT NOCREATEDB NOCREATEROLE NOSUPERUSER NOBYPASSRLS NOREPLICATION',
            v_runtime_user,
            v_runtime_password
        );
    END IF;

    -- Effacement immédiat du secret de la configuration de transaction
    PERFORM set_config('janus.runtime_password', '', true);

    EXECUTE format('REVOKE ALL ON DATABASE %I FROM PUBLIC', current_database());
    EXECUTE 'REVOKE ALL ON SCHEMA public FROM PUBLIC';
    EXECUTE format('REVOKE CREATE ON SCHEMA public FROM %I', v_runtime_user);

    EXECUTE format('GRANT CONNECT ON DATABASE %I TO %I', current_database(), v_runtime_user);
    EXECUTE format('GRANT USAGE ON SCHEMA public TO %I', v_runtime_user);

    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA public REVOKE ALL ON TABLES FROM PUBLIC', v_admin_user);
    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA public REVOKE ALL ON SEQUENCES FROM PUBLIC', v_admin_user);
    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA public REVOKE ALL ON FUNCTIONS FROM PUBLIC', v_admin_user);
    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO %I', v_admin_user, v_runtime_user);

    IF to_regclass('public.""__EFMigrationsHistory""') IS NOT NULL THEN
        EXECUTE 'REVOKE ALL ON TABLE public.""__EFMigrationsHistory"" FROM PUBLIC';
        EXECUTE format('REVOKE ALL ON TABLE public.""__EFMigrationsHistory"" FROM %I', v_runtime_user);
    END IF;

    FOR v_table IN
        SELECT c.relname
        FROM pg_catalog.pg_class c
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p') AND c.relname <> '__EFMigrationsHistory'
    LOOP
        EXECUTE format('REVOKE ALL ON TABLE public.%I FROM PUBLIC', v_table);
        EXECUTE format('REVOKE ALL ON TABLE public.%I FROM %I', v_table, v_runtime_user);
        IF v_table = ANY(v_read_only_tables) THEN
            EXECUTE format('GRANT SELECT ON TABLE public.%I TO %I', v_table, v_runtime_user);
        ELSE
            EXECUTE format('GRANT SELECT, INSERT ON TABLE public.%I TO %I', v_table, v_runtime_user);
        END IF;
    END LOOP;

    FOREACH v_pair SLICE 1 IN ARRAY v_column_updates
    LOOP
        IF EXISTS (
            SELECT 1
            FROM pg_catalog.pg_attribute a
            JOIN pg_catalog.pg_class c ON c.oid = a.attrelid
            JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relname = v_pair[1] AND a.attname = v_pair[2] AND NOT a.attisdropped
        ) THEN
            EXECUTE format('GRANT UPDATE (%I) ON TABLE public.%I TO %I', v_pair[2], v_pair[1], v_runtime_user);
        END IF;
    END LOOP;

    FOR v_seq IN
        SELECT c.relname
        FROM pg_catalog.pg_class c
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'S'
    LOOP
        EXECUTE format('REVOKE ALL ON SEQUENCE public.%I FROM PUBLIC', v_seq);
        EXECUTE format('REVOKE ALL ON SEQUENCE public.%I FROM %I', v_seq, v_runtime_user);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE public.%I TO %I', v_seq, v_runtime_user);
    END LOOP;
END $$;
";
            await migrationDb.Database.ExecuteSqlRawAsync(provisionRoleAndGrantsSql, cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        finally
        {
            ProvisionSemaphore.Release();
        }
    }
}
