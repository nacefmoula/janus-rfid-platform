using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSaleCardBlockedAnomaly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleAnomalies_Type",
                table: "SaleAnomalies");

            migrationBuilder.CreateIndex(
                name: "IX_Sales_OrganizationId_ReplacedCardUid",
                table: "Sales",
                columns: new[] { "OrganizationId", "ReplacedCardUid" },
                filter: "\"ReplacedCardUid\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleAnomalies_Type",
                table: "SaleAnomalies",
                sql: "\"Type\" IN ('SALE_MALFORMED', 'SALE_SIGNATURE_INVALID', 'SALE_CHAIN_BROKEN', 'SALE_OTHER_ORGANIZATION', 'SALE_NUMBER_CONFLICT', 'SALE_SEQUENCE_GAP', 'SALE_PRICE_MISMATCH', 'SALE_NOT_IN_GRID', 'SALE_START_OUT_OF_RANGE', 'SALE_TERM_MISMATCH', 'SALE_PROOF_MISSING', 'SALE_HOLDER_REQUIRED', 'SALE_HOLDER_MISMATCH', 'SALE_SLOT_IN_USE', 'SALE_CARD_UNKNOWN', 'SALE_CARD_ALREADY_ISSUED', 'SALE_CARD_SEAL_INVALID', 'SALE_ORIGINAL_NOT_FOUND', 'SALE_FEE_WITHOUT_LOSS', 'SALE_REPLACEMENT_WITHOUT_LOSS', 'SALE_ALREADY_RECONSTITUTED', 'SALE_ORIGINAL_NOT_REPLACED', 'SALE_CARD_BLOCKED')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Sales_OrganizationId_ReplacedCardUid",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleAnomalies_Type",
                table: "SaleAnomalies");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleAnomalies_Type",
                table: "SaleAnomalies",
                sql: "\"Type\" IN ('SALE_MALFORMED', 'SALE_SIGNATURE_INVALID', 'SALE_CHAIN_BROKEN', 'SALE_OTHER_ORGANIZATION', 'SALE_NUMBER_CONFLICT', 'SALE_SEQUENCE_GAP', 'SALE_PRICE_MISMATCH', 'SALE_NOT_IN_GRID', 'SALE_START_OUT_OF_RANGE', 'SALE_TERM_MISMATCH', 'SALE_PROOF_MISSING', 'SALE_HOLDER_REQUIRED', 'SALE_HOLDER_MISMATCH', 'SALE_SLOT_IN_USE', 'SALE_CARD_UNKNOWN', 'SALE_CARD_ALREADY_ISSUED', 'SALE_CARD_SEAL_INVALID', 'SALE_ORIGINAL_NOT_FOUND', 'SALE_FEE_WITHOUT_LOSS', 'SALE_REPLACEMENT_WITHOUT_LOSS', 'SALE_ALREADY_RECONSTITUTED', 'SALE_ORIGINAL_NOT_REPLACED')");
        }
    }
}
