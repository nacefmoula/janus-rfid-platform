using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddMobileSessions : Migration
    {
        // La clé et le nom du téléphone font partie de l'identité de la session : la base refuse de les changer (ADR-014).
        private const string ProtectSessionsWithDevice = @"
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
       OR NEW.""ExpiresAt"" IS DISTINCT FROM OLD.""ExpiresAt"" OR NEW.""LastSeenAt"" < OLD.""LastSeenAt""
       OR NEW.""Client"" IS DISTINCT FROM OLD.""Client"" OR NEW.""DeviceName"" IS DISTINCT FROM OLD.""DeviceName""
       OR NEW.""DeviceKeyThumbprint"" IS DISTINCT FROM OLD.""DeviceKeyThumbprint"" THEN
        RAISE EXCEPTION 'Session identity and lifetime are immutable.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;";

        private const string ProtectSessions = @"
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
$$ LANGUAGE plpgsql;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountSessions_End",
                table: "AccountSessions");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReceivedAt",
                table: "InspectionChecks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReceivedAt",
                table: "FieldReports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Client",
                table: "AccountSessions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "WEB");

            migrationBuilder.AddColumn<string>(
                name: "DeviceKeyThumbprint",
                table: "AccountSessions",
                type: "character varying(43)",
                maxLength: 43,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeviceName",
                table: "AccountSessions",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountSessions_Client",
                table: "AccountSessions",
                sql: "\"Client\" IN ('WEB', 'CONTROLE', 'VOYAGEUR') AND (\"Client\" = 'WEB') = (\"DeviceKeyThumbprint\" IS NULL) AND (\"Client\" = 'WEB') = (\"DeviceName\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountSessions_End",
                table: "AccountSessions",
                sql: "(\"RevokedAt\" IS NULL) = (\"EndReason\" IS NULL) AND (\"EndReason\" IS NULL OR \"EndReason\" IN ('LOGGED_OUT', 'PASSWORD_CHANGED', 'ACCESS_RESET', 'ACCOUNT_DISABLED', 'DEVICE_REMOVED'))");

            migrationBuilder.Sql(ProtectSessionsWithDevice);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Une session mobile ne peut pas exister sans la clé de son téléphone : on ne revient en arrière que si aucune n'a été ouverte.
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM ""AccountSessions"" WHERE ""Client"" <> 'WEB' OR ""EndReason"" = 'DEVICE_REMOVED')
       OR EXISTS (SELECT 1 FROM ""InspectionChecks"" WHERE ""ReceivedAt"" IS NOT NULL)
       OR EXISTS (SELECT 1 FROM ""FieldReports"" WHERE ""ReceivedAt"" IS NOT NULL) THEN
        RAISE EXCEPTION 'Mobile sessions or deferred inspections exist: this migration cannot be undone without losing evidence.';
    END IF;
END $$;");
            migrationBuilder.Sql(ProtectSessions);

            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountSessions_Client",
                table: "AccountSessions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountSessions_End",
                table: "AccountSessions");

            migrationBuilder.DropColumn(
                name: "ReceivedAt",
                table: "InspectionChecks");

            migrationBuilder.DropColumn(
                name: "ReceivedAt",
                table: "FieldReports");

            migrationBuilder.DropColumn(
                name: "Client",
                table: "AccountSessions");

            migrationBuilder.DropColumn(
                name: "DeviceKeyThumbprint",
                table: "AccountSessions");

            migrationBuilder.DropColumn(
                name: "DeviceName",
                table: "AccountSessions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountSessions_End",
                table: "AccountSessions",
                sql: "(\"RevokedAt\" IS NULL) = (\"EndReason\" IS NULL) AND (\"EndReason\" IS NULL OR \"EndReason\" IN ('LOGGED_OUT', 'PASSWORD_CHANGED', 'ACCESS_RESET', 'ACCOUNT_DISABLED'))");
        }
    }
}
