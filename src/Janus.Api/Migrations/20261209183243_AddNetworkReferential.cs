using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddNetworkReferential : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NetworkLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NetworkLines", x => x.Id);
                    table.UniqueConstraint("AK_NetworkLines_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_NetworkLines_Code", "\"Code\" ~ '^[A-Z0-9][A-Z0-9-]{0,15}$'");
                    table.ForeignKey(
                        name: "FK_NetworkLines_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PublicHolidayEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    MovedFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicHolidayEvents", x => x.Id);
                    table.CheckConstraint("CK_PublicHolidayEvents_Action", "\"Action\" IN ('ADDED', 'REMOVED')");
                    table.CheckConstraint("CK_PublicHolidayEvents_MovedFrom", "\"MovedFrom\" IS NULL OR (\"Action\" = 'ADDED' AND \"MovedFrom\" <> \"Day\")");
                    table.ForeignKey(
                        name: "FK_PublicHolidayEvents_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "NetworkLineVersions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    LineId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NetworkLineVersions", x => x.Id);
                    table.UniqueConstraint("AK_NetworkLineVersions_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_NetworkLineVersions_Status", "\"Status\" IN ('ACTIVE', 'INACTIVE')");
                    table.CheckConstraint("CK_NetworkLineVersions_Version", "\"Version\" >= 1");
                    table.ForeignKey(
                        name: "FK_NetworkLineVersions_NetworkLines_LineId_OrganizationId",
                        columns: x => new { x.LineId, x.OrganizationId },
                        principalTable: "NetworkLines",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NetworkLineVersions_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "NetworkSections",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    LineVersionId = table.Column<int>(type: "integer", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NetworkSections", x => x.Id);
                    table.CheckConstraint("CK_NetworkSections_Code", "\"Code\" ~ '^[A-Z0-9][A-Z0-9-]{0,15}$'");
                    table.CheckConstraint("CK_NetworkSections_Position", "\"Position\" >= 1");
                    table.ForeignKey(
                        name: "FK_NetworkSections_NetworkLineVersions_LineVersionId_Organizat~",
                        columns: x => new { x.LineVersionId, x.OrganizationId },
                        principalTable: "NetworkLineVersions",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NetworkSections_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NetworkLines_OrganizationId_Code",
                table: "NetworkLines",
                columns: new[] { "OrganizationId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NetworkLineVersions_LineId_OrganizationId",
                table: "NetworkLineVersions",
                columns: new[] { "LineId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_NetworkLineVersions_LineId_Version",
                table: "NetworkLineVersions",
                columns: new[] { "LineId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NetworkLineVersions_OrganizationId_EffectiveFrom",
                table: "NetworkLineVersions",
                columns: new[] { "OrganizationId", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_NetworkSections_LineVersionId_Code",
                table: "NetworkSections",
                columns: new[] { "LineVersionId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NetworkSections_LineVersionId_OrganizationId",
                table: "NetworkSections",
                columns: new[] { "LineVersionId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_NetworkSections_LineVersionId_Position",
                table: "NetworkSections",
                columns: new[] { "LineVersionId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NetworkSections_OrganizationId",
                table: "NetworkSections",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_PublicHolidayEvents_OrganizationId_Day_Id",
                table: "PublicHolidayEvents",
                columns: new[] { "OrganizationId", "Day", "Id" });

            // LOT-7.1a : le référentiel est versionné, jamais réécrit (prix et périmètres non rétroactifs, journal des fériés).
            // Tables en ajout seul pour tous, propriétaire compris : protection contre l'erreur et l'accident, pas contre
            // un propriétaire ou un superutilisateur malveillant. Aucune colonne n'entre dans v_column_updates.
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION prevent_referential_tampering()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION '% is an append-only referential: publish a new version instead. Modifications and deletions are strictly prohibited.', TG_TABLE_NAME
        USING ERRCODE = 'integrity_constraint_violation';
END;
$$ LANGUAGE plpgsql;
CREATE TRIGGER trg_protect_network_lines BEFORE UPDATE OR DELETE ON ""NetworkLines"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_network_lines_truncate BEFORE TRUNCATE ON ""NetworkLines"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_network_line_versions BEFORE UPDATE OR DELETE ON ""NetworkLineVersions"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_network_line_versions_truncate BEFORE TRUNCATE ON ""NetworkLineVersions"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_network_sections BEFORE UPDATE OR DELETE ON ""NetworkSections"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_network_sections_truncate BEFORE TRUNCATE ON ""NetworkSections"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_public_holiday_events BEFORE UPDATE OR DELETE ON ""PublicHolidayEvents"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_public_holiday_events_truncate BEFORE TRUNCATE ON ""PublicHolidayEvents"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    EXECUTE 'REVOKE ALL ON TABLE public.""NetworkLines"", public.""NetworkLineVersions"", public.""NetworkSections"", public.""PublicHolidayEvents"" FROM PUBLIC';
    EXECUTE 'REVOKE ALL ON SEQUENCE public.""NetworkLines_Id_seq"", public.""NetworkLineVersions_Id_seq"", public.""NetworkSections_Id_seq"", public.""PublicHolidayEvents_Id_seq"" FROM PUBLIC';
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT SELECT, INSERT ON TABLE public.""NetworkLines"", public.""NetworkLineVersions"", public.""NetworkSections"", public.""PublicHolidayEvents"" TO %I', v_runtime_user);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE public.""NetworkLines_Id_seq"", public.""NetworkLineVersions_Id_seq"", public.""NetworkSections_Id_seq"", public.""PublicHolidayEvents_Id_seq"" TO %I', v_runtime_user);
    END IF;
END $$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_protect_public_holiday_events_truncate ON ""PublicHolidayEvents"";
DROP TRIGGER IF EXISTS trg_protect_public_holiday_events ON ""PublicHolidayEvents"";
DROP TRIGGER IF EXISTS trg_protect_network_sections_truncate ON ""NetworkSections"";
DROP TRIGGER IF EXISTS trg_protect_network_sections ON ""NetworkSections"";
DROP TRIGGER IF EXISTS trg_protect_network_line_versions_truncate ON ""NetworkLineVersions"";
DROP TRIGGER IF EXISTS trg_protect_network_line_versions ON ""NetworkLineVersions"";
DROP TRIGGER IF EXISTS trg_protect_network_lines_truncate ON ""NetworkLines"";
DROP TRIGGER IF EXISTS trg_protect_network_lines ON ""NetworkLines"";
DROP FUNCTION IF EXISTS prevent_referential_tampering();
");
            migrationBuilder.DropTable(
                name: "NetworkSections");

            migrationBuilder.DropTable(
                name: "PublicHolidayEvents");

            migrationBuilder.DropTable(
                name: "NetworkLineVersions");

            migrationBuilder.DropTable(
                name: "NetworkLines");
        }
    }
}
