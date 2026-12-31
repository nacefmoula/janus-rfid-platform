using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCounterPassSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ApplicationEvents_Type",
                table: "ApplicationEvents");

            migrationBuilder.CreateTable(
                name: "CounterPassSales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CounterId = table.Column<int>(type: "integer", nullable: false),
                    CounterCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    OpeningId = table.Column<long>(type: "bigint", nullable: false),
                    PassId = table.Column<long>(type: "bigint", nullable: false),
                    AmountMillimes = table.Column<int>(type: "integer", nullable: false),
                    Method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SoldBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    SoldAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CounterPassSales", x => x.Id);
                    table.CheckConstraint("CK_CounterPassSales_Amount", "\"AmountMillimes\" >= 0 AND (\"AmountMillimes\" = 0) = (\"Method\" IS NULL)");
                    table.CheckConstraint("CK_CounterPassSales_Method", "\"Method\" IS NULL OR \"Method\" IN ('CASH', 'CARD')");
                    table.ForeignKey(
                        name: "FK_CounterPassSales_DigitalPasses_PassId_OrganizationId",
                        columns: x => new { x.PassId, x.OrganizationId },
                        principalTable: "DigitalPasses",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CounterPassSales_Terminals_CounterId_OrganizationId",
                        columns: x => new { x.CounterId, x.OrganizationId },
                        principalTable: "Terminals",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CounterPassSales_TillOpenings_OpeningId_OrganizationId",
                        columns: x => new { x.OpeningId, x.OrganizationId },
                        principalTable: "TillOpenings",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApplicationEvents_Type",
                table: "ApplicationEvents",
                sql: "\"Type\" IN ('CREATED', 'CHANGED', 'PHOTO_CHECKED', 'PHOTO_REUSED', 'PROOF_ADDED', 'PROOF_REMOVED', 'SUBMITTED', 'FILE_VIEWED', 'APPROVED', 'FIX_REQUESTED', 'REJECTED', 'CANCELLED', 'PAID', 'REFUND_NEEDED', 'REFUNDED', 'ISSUED', 'EXPIRED', 'PASS_BLOCKED', 'PAPER_PRINTED')");

            migrationBuilder.CreateIndex(
                name: "IX_CounterPassSales_CounterId_OrganizationId",
                table: "CounterPassSales",
                columns: new[] { "CounterId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_CounterPassSales_OpeningId_OrganizationId",
                table: "CounterPassSales",
                columns: new[] { "OpeningId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_CounterPassSales_PassId",
                table: "CounterPassSales",
                column: "PassId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CounterPassSales_PassId_OrganizationId",
                table: "CounterPassSales",
                columns: new[] { "PassId", "OrganizationId" });

            // ADR-020 : l'argent d'un titre vendu ne change plus.
            migrationBuilder.Sql(@"
CREATE TRIGGER trg_protect_counter_pass_sales BEFORE UPDATE OR DELETE ON ""CounterPassSales"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_counter_pass_sales_truncate BEFORE TRUNCATE ON ""CounterPassSales"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM ""CounterPassSales"") THEN
        RAISE EXCEPTION 'Titles were sold at a counter: this migration cannot be undone without losing the money trail.';
    END IF;
END $$;");

            migrationBuilder.DropTable(
                name: "CounterPassSales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ApplicationEvents_Type",
                table: "ApplicationEvents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApplicationEvents_Type",
                table: "ApplicationEvents",
                sql: "\"Type\" IN ('CREATED', 'CHANGED', 'PHOTO_CHECKED', 'PROOF_ADDED', 'PROOF_REMOVED', 'SUBMITTED', 'FILE_VIEWED', 'APPROVED', 'FIX_REQUESTED', 'REJECTED', 'CANCELLED', 'PAID', 'REFUND_NEEDED', 'REFUNDED', 'ISSUED', 'EXPIRED', 'PASS_BLOCKED', 'PAPER_PRINTED')");
        }
    }
}
