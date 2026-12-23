using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformAdministration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SoftwareVersion",
                table: "SaleBatches",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SoftwareVersion",
                table: "EdgeBatches",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OrganizationStatusChanges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    PreviousStatus = table.Column<int>(type: "integer", nullable: false),
                    NewStatus = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationStatusChanges", x => x.Id);
                    table.CheckConstraint("CK_OrganizationStatusChanges_Status", "\"NewStatus\" IN (0, 1) AND \"PreviousStatus\" IN (0, 1) AND \"NewStatus\" <> \"PreviousStatus\"");
                    table.ForeignKey(
                        name: "FK_OrganizationStatusChanges_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SaleBatches_CounterId_Id",
                table: "SaleBatches",
                columns: new[] { "CounterId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_EdgeBatches_TerminalId_Id",
                table: "EdgeBatches",
                columns: new[] { "TerminalId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationStatusChanges_OrganizationId_Id",
                table: "OrganizationStatusChanges",
                columns: new[] { "OrganizationId", "Id" });

            migrationBuilder.Sql(@"
CREATE TRIGGER trg_protect_organization_status_changes BEFORE UPDATE OR DELETE ON ""OrganizationStatusChanges"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_organization_status_changes_truncate BEFORE TRUNCATE ON ""OrganizationStatusChanges"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrganizationStatusChanges");

            migrationBuilder.DropIndex(
                name: "IX_SaleBatches_CounterId_Id",
                table: "SaleBatches");

            migrationBuilder.DropIndex(
                name: "IX_EdgeBatches_TerminalId_Id",
                table: "EdgeBatches");

            migrationBuilder.DropColumn(
                name: "SoftwareVersion",
                table: "SaleBatches");

            migrationBuilder.DropColumn(
                name: "SoftwareVersion",
                table: "EdgeBatches");
        }
    }
}
