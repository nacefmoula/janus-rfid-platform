using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class HardenAccessAndInspections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountAuditLogs_Action",
                table: "AccountAuditLogs");

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "InspectionChecks",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AccessGivenAt",
                table: "Accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AccountDevices",
                columns: table => new
                {
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    DeviceHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false),
                    LockedUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountDevices", x => new { x.AccountId, x.DeviceHash });
                    table.CheckConstraint("CK_AccountDevices_DeviceHash", "\"DeviceHash\" ~ '^[0-9A-F]{64}$'");
                    table.CheckConstraint("CK_AccountDevices_FailedAttempts", "\"FailedAttempts\" >= 0");
                    table.ForeignKey(
                        name: "FK_AccountDevices_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InspectionChecks_CardUid_ServiceDay",
                table: "InspectionChecks",
                columns: new[] { "CardUid", "ServiceDay" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_InspectionChecks_Source",
                table: "InspectionChecks",
                sql: "\"Source\" IS NULL OR \"Source\" IN ('READER', 'TYPED')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountAuditLogs_Action",
                table: "AccountAuditLogs",
                sql: "\"Action\" IN ('ACCOUNT_CREATED', 'LOGIN_SUCCEEDED', 'LOGIN_LOCKED', 'LOGIN_REFUSED', 'PASSWORD_CHANGED', 'ACCESS_RESET', 'SECOND_FACTOR_ENABLED', 'ACCOUNT_DISABLED', 'ACCOUNT_ENABLED', 'COUNTER_ASSIGNED')");

            // Aucun droit de suppression : l'API ne peut pas faire oublier un appareil ni ses échecs.
            migrationBuilder.Sql(@"
DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    EXECUTE 'REVOKE ALL ON TABLE public.""AccountDevices"" FROM PUBLIC';
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT SELECT, INSERT ON TABLE public.""AccountDevices"" TO %I', v_runtime_user);
        EXECUTE format('GRANT UPDATE (""FailedAttempts"", ""LockedUntil"") ON TABLE public.""AccountDevices"" TO %I', v_runtime_user);
        EXECUTE format('GRANT UPDATE (""AccessGivenAt"") ON TABLE public.""Accounts"" TO %I', v_runtime_user);
    END IF;
END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Le journal est en ajout seul : une ligne que l'ancienne version ne connaît pas empêche de revenir en arrière.
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM ""AccountAuditLogs"" WHERE ""Action"" = 'LOGIN_REFUSED')
       OR EXISTS (SELECT 1 FROM ""InspectionChecks"" WHERE ""Source"" IS NOT NULL)
       OR EXISTS (SELECT 1 FROM ""Accounts"" WHERE ""AccessGivenAt"" IS NOT NULL) THEN
        RAISE EXCEPTION 'Refused logins, inspection sources or given accesses exist: this migration cannot be undone without losing evidence.';
    END IF;
END $$;");

            migrationBuilder.DropTable(
                name: "AccountDevices");

            migrationBuilder.DropIndex(
                name: "IX_InspectionChecks_CardUid_ServiceDay",
                table: "InspectionChecks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InspectionChecks_Source",
                table: "InspectionChecks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountAuditLogs_Action",
                table: "AccountAuditLogs");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "InspectionChecks");

            migrationBuilder.DropColumn(
                name: "AccessGivenAt",
                table: "Accounts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountAuditLogs_Action",
                table: "AccountAuditLogs",
                sql: "\"Action\" IN ('ACCOUNT_CREATED', 'LOGIN_SUCCEEDED', 'LOGIN_LOCKED', 'PASSWORD_CHANGED', 'ACCESS_RESET', 'SECOND_FACTOR_ENABLED', 'ACCOUNT_DISABLED', 'ACCOUNT_ENABLED', 'COUNTER_ASSIGNED')");
        }
    }
}
