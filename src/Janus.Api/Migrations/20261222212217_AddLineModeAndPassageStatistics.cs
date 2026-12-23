using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddLineModeAndPassageStatistics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Color",
                table: "NetworkLineVersions",
                type: "character varying(7)",
                maxLength: 7,
                nullable: false,
                defaultValue: "#3346A8");

            migrationBuilder.AddColumn<string>(
                name: "Mode",
                table: "NetworkLineVersions",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "BUS");

            migrationBuilder.AddCheckConstraint(
                name: "CK_NetworkLineVersions_Color",
                table: "NetworkLineVersions",
                sql: "\"Color\" ~ '^#[0-9A-F]{6}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_NetworkLineVersions_Mode",
                table: "NetworkLineVersions",
                sql: "\"Mode\" IN ('BUS', 'METRO', 'TRAIN')");

            migrationBuilder.CreateIndex(
                name: "IX_EdgePassages_OrganizationId_ServiceDay_LineId",
                table: "EdgePassages",
                columns: new[] { "OrganizationId", "ServiceDay", "LineId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_NetworkLineVersions_Color",
                table: "NetworkLineVersions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_NetworkLineVersions_Mode",
                table: "NetworkLineVersions");

            migrationBuilder.DropIndex(
                name: "IX_EdgePassages_OrganizationId_ServiceDay_LineId",
                table: "EdgePassages");

            migrationBuilder.DropColumn(
                name: "Color",
                table: "NetworkLineVersions");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "NetworkLineVersions");
        }
    }
}
