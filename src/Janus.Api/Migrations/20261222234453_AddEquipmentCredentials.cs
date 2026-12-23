using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddEquipmentCredentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TerminalAuditLogs_Action",
                table: "TerminalAuditLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TerminalAuditLogs_RevocationReason",
                table: "TerminalAuditLogs");

            migrationBuilder.CreateTable(
                name: "EquipmentCredentials",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    TerminalId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CertificateThumbprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CertificateSerial = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    CertificateExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IssuedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquipmentCredentials", x => x.Id);
                    table.CheckConstraint("CK_EquipmentCredentials_Certificate", "(\"Kind\" = 'RENEWED') = (\"CertificateThumbprint\" IS NOT NULL) AND (\"CertificateThumbprint\" IS NULL) = (\"CertificateSerial\" IS NULL) AND (\"CertificateThumbprint\" IS NULL) = (\"CertificateExpiresAt\" IS NULL)");
                    table.CheckConstraint("CK_EquipmentCredentials_ExpiresAfterIssue", "\"ExpiresAt\" > \"IssuedAt\"");
                    table.CheckConstraint("CK_EquipmentCredentials_Kind", "\"Kind\" IN ('RENEWED', 'RESET')");
                    table.CheckConstraint("CK_EquipmentCredentials_Thumbprint", "\"CertificateThumbprint\" ~ '^[0-9A-F]{64}$'");
                    table.CheckConstraint("CK_EquipmentCredentials_TokenHash", "\"TokenHash\" ~ '^[0-9A-F]{64}$'");
                    table.ForeignKey(
                        name: "FK_EquipmentCredentials_Terminals_TerminalId_OrganizationId",
                        columns: x => new { x.TerminalId, x.OrganizationId },
                        principalTable: "Terminals",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TerminalAuditLogs_Action",
                table: "TerminalAuditLogs",
                sql: "\"Action\" IN ('TERMINAL_ENROLLED', 'TERMINAL_REVOKED', 'TERMINAL_CREDENTIALS_RENEWED', 'TERMINAL_CREDENTIALS_RESET')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TerminalAuditLogs_RevocationReason",
                table: "TerminalAuditLogs",
                sql: "\"Action\" NOT IN ('TERMINAL_REVOKED', 'TERMINAL_CREDENTIALS_RESET') OR \"Reason\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentCredentials_CertificateThumbprint",
                table: "EquipmentCredentials",
                column: "CertificateThumbprint",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentCredentials_TerminalId_Id",
                table: "EquipmentCredentials",
                columns: new[] { "TerminalId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentCredentials_TerminalId_OrganizationId",
                table: "EquipmentCredentials",
                columns: new[] { "TerminalId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentCredentials_TokenHash",
                table: "EquipmentCredentials",
                column: "TokenHash",
                unique: true);

            // Table en ajout seul (ADR-012) : la fonction existe depuis la migration AddAccounts.
            migrationBuilder.Sql(@"
CREATE TRIGGER trg_protect_equipment_credentials BEFORE UPDATE OR DELETE ON ""EquipmentCredentials"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_equipment_credentials_truncate BEFORE TRUNCATE ON ""EquipmentCredentials"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EquipmentCredentials");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TerminalAuditLogs_Action",
                table: "TerminalAuditLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TerminalAuditLogs_RevocationReason",
                table: "TerminalAuditLogs");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TerminalAuditLogs_Action",
                table: "TerminalAuditLogs",
                sql: "\"Action\" IN ('TERMINAL_ENROLLED', 'TERMINAL_REVOKED')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TerminalAuditLogs_RevocationReason",
                table: "TerminalAuditLogs",
                sql: "\"Action\" <> 'TERMINAL_REVOKED' OR \"Reason\" IS NOT NULL");
        }
    }
}
