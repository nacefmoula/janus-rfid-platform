using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Accounts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: true),
                    Login = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CounterId = table.Column<int>(type: "integer", nullable: true),
                    HolderId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PasswordChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    MustChangePassword = table.Column<bool>(type: "boolean", nullable: false),
                    SecondFactorSecret = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    SecondFactorEnabledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SecondFactorLastStep = table.Column<long>(type: "bigint", nullable: true),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false),
                    LockedUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Accounts", x => x.Id);
                    table.CheckConstraint("CK_Accounts_Counter", "\"CounterId\" IS NULL OR \"Role\" = 'COUNTER_CLERK'");
                    table.CheckConstraint("CK_Accounts_DisplayName", "(\"Role\" = 'TRAVELLER') = (\"DisplayName\" IS NULL)");
                    table.CheckConstraint("CK_Accounts_FailedAttempts", "\"FailedAttempts\" >= 0");
                    table.CheckConstraint("CK_Accounts_Holder", "(\"Role\" = 'TRAVELLER') = (\"HolderId\" IS NOT NULL)");
                    table.CheckConstraint("CK_Accounts_Login", "\"Login\" ~ '^[a-z0-9][a-z0-9._-]{1,62}[a-z0-9]$'");
                    table.CheckConstraint("CK_Accounts_Organization", "(\"Role\" = 'PLATFORM') = (\"OrganizationId\" IS NULL)");
                    table.CheckConstraint("CK_Accounts_Role", "\"Role\" IN ('MANAGER', 'COUNTER_CLERK', 'INSPECTOR', 'ACCOUNTANT', 'TRAVELLER', 'PLATFORM')");
                    table.CheckConstraint("CK_Accounts_SecondFactor", "\"SecondFactorSecret\" IS NOT NULL OR (\"SecondFactorEnabledAt\" IS NULL AND \"SecondFactorLastStep\" IS NULL)");
                    table.CheckConstraint("CK_Accounts_Status", "\"Status\" IN (0, 1)");
                    table.ForeignKey(
                        name: "FK_Accounts_Holders_HolderId_OrganizationId",
                        columns: x => new { x.HolderId, x.OrganizationId },
                        principalTable: "Holders",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Accounts_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Accounts_Terminals_CounterId_OrganizationId",
                        columns: x => new { x.CounterId, x.OrganizationId },
                        principalTable: "Terminals",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AccountAuditLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    Action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Actor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountAuditLogs", x => x.Id);
                    table.CheckConstraint("CK_AccountAuditLogs_Action", "\"Action\" IN ('ACCOUNT_CREATED', 'LOGIN_SUCCEEDED', 'LOGIN_LOCKED', 'PASSWORD_CHANGED', 'ACCESS_RESET', 'SECOND_FACTOR_ENABLED', 'ACCOUNT_DISABLED', 'ACCOUNT_ENABLED', 'COUNTER_ASSIGNED')");
                    table.ForeignKey(
                        name: "FK_AccountAuditLogs_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AccountAuditLogs_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AccountSessions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndReason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountSessions", x => x.Id);
                    table.CheckConstraint("CK_AccountSessions_End", "(\"RevokedAt\" IS NULL) = (\"EndReason\" IS NULL) AND (\"EndReason\" IS NULL OR \"EndReason\" IN ('LOGGED_OUT', 'PASSWORD_CHANGED', 'ACCESS_RESET', 'ACCOUNT_DISABLED'))");
                    table.CheckConstraint("CK_AccountSessions_ExpiresAfterCreation", "\"ExpiresAt\" > \"CreatedAt\"");
                    table.CheckConstraint("CK_AccountSessions_TokenHash", "\"TokenHash\" ~ '^[0-9A-F]{64}$'");
                    table.ForeignKey(
                        name: "FK_AccountSessions_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountAuditLogs_AccountId_Id",
                table: "AccountAuditLogs",
                columns: new[] { "AccountId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountAuditLogs_OrganizationId_Id",
                table: "AccountAuditLogs",
                columns: new[] { "OrganizationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_CounterId_OrganizationId",
                table: "Accounts",
                columns: new[] { "CounterId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_HolderId",
                table: "Accounts",
                column: "HolderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_HolderId_OrganizationId",
                table: "Accounts",
                columns: new[] { "HolderId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_Login",
                table: "Accounts",
                column: "Login",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_OrganizationId_Id",
                table: "Accounts",
                columns: new[] { "OrganizationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountSessions_AccountId",
                table: "AccountSessions",
                column: "AccountId",
                filter: "\"RevokedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccountSessions_TokenHash",
                table: "AccountSessions",
                column: "TokenHash",
                unique: true);

            // ADR-011 : identité d'un compte immuable, session fermée jamais rouverte, journal en ajout seul, aucune suppression.
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION protect_accounts()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP <> 'UPDATE' THEN
        RAISE EXCEPTION 'Accounts cannot be deleted: disable them instead.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.""Id"" IS DISTINCT FROM OLD.""Id"" OR NEW.""OrganizationId"" IS DISTINCT FROM OLD.""OrganizationId""
       OR NEW.""Login"" IS DISTINCT FROM OLD.""Login"" OR NEW.""DisplayName"" IS DISTINCT FROM OLD.""DisplayName""
       OR NEW.""Role"" IS DISTINCT FROM OLD.""Role"" OR NEW.""HolderId"" IS DISTINCT FROM OLD.""HolderId""
       OR NEW.""CreatedAt"" IS DISTINCT FROM OLD.""CreatedAt"" OR NEW.""CreatedBy"" IS DISTINCT FROM OLD.""CreatedBy"" THEN
        RAISE EXCEPTION 'Account identity columns are immutable.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_accounts BEFORE UPDATE OR DELETE ON ""Accounts"" FOR EACH ROW EXECUTE FUNCTION protect_accounts();
CREATE TRIGGER trg_protect_accounts_truncate BEFORE TRUNCATE ON ""Accounts"" FOR EACH STATEMENT EXECUTE FUNCTION protect_accounts();

CREATE OR REPLACE FUNCTION protect_account_sessions()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP <> 'UPDATE' THEN
        RAISE EXCEPTION 'Account sessions cannot be deleted: revoke them instead.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF OLD.""RevokedAt"" IS NOT NULL THEN
        RAISE EXCEPTION 'A closed session cannot change.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.""Id"" IS DISTINCT FROM OLD.""Id"" OR NEW.""AccountId"" IS DISTINCT FROM OLD.""AccountId""
       OR NEW.""TokenHash"" IS DISTINCT FROM OLD.""TokenHash"" OR NEW.""CreatedAt"" IS DISTINCT FROM OLD.""CreatedAt""
       OR NEW.""ExpiresAt"" IS DISTINCT FROM OLD.""ExpiresAt"" OR NEW.""LastSeenAt"" < OLD.""LastSeenAt"" THEN
        RAISE EXCEPTION 'Session identity and lifetime are immutable.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_account_sessions BEFORE UPDATE OR DELETE ON ""AccountSessions"" FOR EACH ROW EXECUTE FUNCTION protect_account_sessions();
CREATE TRIGGER trg_protect_account_sessions_truncate BEFORE TRUNCATE ON ""AccountSessions"" FOR EACH STATEMENT EXECUTE FUNCTION protect_account_sessions();

CREATE OR REPLACE FUNCTION prevent_append_only_tampering()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION '% is append-only: modifications and deletions are strictly prohibited.', TG_TABLE_NAME
        USING ERRCODE = 'integrity_constraint_violation';
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_account_audit_logs BEFORE UPDATE OR DELETE ON ""AccountAuditLogs"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_account_audit_logs_truncate BEFORE TRUNCATE ON ""AccountAuditLogs"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();

DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    EXECUTE 'REVOKE ALL ON TABLE public.""Accounts"", public.""AccountSessions"", public.""AccountAuditLogs"" FROM PUBLIC';
    EXECUTE 'REVOKE ALL ON SEQUENCE public.""Accounts_Id_seq"", public.""AccountSessions_Id_seq"", public.""AccountAuditLogs_Id_seq"" FROM PUBLIC';
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT SELECT, INSERT ON TABLE public.""Accounts"", public.""AccountSessions"", public.""AccountAuditLogs"" TO %I', v_runtime_user);
        EXECUTE format('GRANT UPDATE (""Status"", ""CounterId"", ""PasswordHash"", ""PasswordChangedAt"", ""MustChangePassword"", ""SecondFactorSecret"", ""SecondFactorEnabledAt"", ""SecondFactorLastStep"", ""FailedAttempts"", ""LockedUntil"") ON TABLE public.""Accounts"" TO %I', v_runtime_user);
        EXECUTE format('GRANT UPDATE (""LastSeenAt"", ""RevokedAt"", ""EndReason"") ON TABLE public.""AccountSessions"" TO %I', v_runtime_user);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE public.""Accounts_Id_seq"", public.""AccountSessions_Id_seq"", public.""AccountAuditLogs_Id_seq"" TO %I', v_runtime_user);
    END IF;
END $$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountAuditLogs");

            migrationBuilder.DropTable(
                name: "AccountSessions");

            migrationBuilder.DropTable(
                name: "Accounts");

            migrationBuilder.Sql(@"
DROP FUNCTION IF EXISTS protect_accounts();
DROP FUNCTION IF EXISTS protect_account_sessions();
DROP FUNCTION IF EXISTS prevent_append_only_tampering();
");
        }
    }
}
