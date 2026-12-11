using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCountersAndSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgeSettlements_Shape",
                table: "EdgeSettlements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgeAnomalies_Type",
                table: "EdgeAnomalies");

            migrationBuilder.AddColumn<string>(
                name: "EquipmentType",
                table: "Terminals",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "TERMINAL");

            // Les équipements déjà enrôlés sont des bornes ; le DEFAULT ne sert qu'à remplir la colonne (jamais d'UPDATE,
            // le trigger d'identité reste actif) : chaque nouvel équipement donne son type explicitement.
            migrationBuilder.Sql(@"ALTER TABLE ""Terminals"" ALTER COLUMN ""EquipmentType"" DROP DEFAULT;");

            migrationBuilder.AddColumn<string>(
                name: "JournalPublicKey",
                table: "Terminals",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SaleId",
                table: "EdgeSettlements",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Terminals_Id_OrganizationId",
                table: "Terminals",
                columns: new[] { "Id", "OrganizationId" });

            migrationBuilder.CreateTable(
                name: "SaleBatches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CounterId = table.Column<int>(type: "integer", nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    SaleCount = table.Column<int>(type: "integer", nullable: false),
                    ResultsJson = table.Column<string>(type: "jsonb", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SaleBatches", x => x.Id);
                    table.CheckConstraint("CK_SaleBatches_SaleCount", "\"SaleCount\" >= 1");
                    table.ForeignKey(
                        name: "FK_SaleBatches_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SaleBatches_Terminals_CounterId_OrganizationId",
                        columns: x => new { x.CounterId, x.OrganizationId },
                        principalTable: "Terminals",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CounterId = table.Column<int>(type: "integer", nullable: false),
                    CounterCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    SaleNumber = table.Column<long>(type: "bigint", nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SoldAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    CardUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CardId = table.Column<int>(type: "integer", nullable: true),
                    HolderId = table.Column<long>(type: "bigint", nullable: true),
                    ProofId = table.Column<long>(type: "bigint", nullable: true),
                    ProfileCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    ProfileLastServiceDay = table.Column<DateOnly>(type: "date", nullable: true),
                    CardLastServiceDay = table.Column<DateOnly>(type: "date", nullable: true),
                    ProductCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    ContractIndex = table.Column<short>(type: "smallint", nullable: true),
                    FirstServiceDay = table.Column<DateOnly>(type: "date", nullable: true),
                    LastServiceDay = table.Column<DateOnly>(type: "date", nullable: true),
                    OriginalSaleCounterCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    OriginalSaleNumber = table.Column<long>(type: "bigint", nullable: true),
                    OriginalSaleId = table.Column<long>(type: "bigint", nullable: true),
                    ReplacedCardUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    AmountMillimes = table.Column<int>(type: "integer", nullable: false),
                    GridVersion = table.Column<int>(type: "integer", nullable: true),
                    CardCounter = table.Column<long>(type: "bigint", nullable: true),
                    CardSeal = table.Column<string>(type: "character(16)", fixedLength: true, maxLength: 16, nullable: true),
                    KeyVersion = table.Column<short>(type: "smallint", nullable: true),
                    CardSealStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PreviousHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    LineHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Line = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    Signature = table.Column<string>(type: "character(128)", fixedLength: true, maxLength: 128, nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Result = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sales", x => x.Id);
                    table.UniqueConstraint("AK_Sales_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_Sales_Amount", "\"AmountMillimes\" BETWEEN 0 AND 1000000");
                    table.CheckConstraint("CK_Sales_CardSealStatus", "\"CardSealStatus\" IN ('ABSENT', 'VALID', 'INVALID')");
                    table.CheckConstraint("CK_Sales_CardWrite", "(\"Type\" IN ('SUBSCRIPTION', 'PROFILE_RENEWAL', 'RECONSTITUTION')) = (\"CardCounter\" >= 1 AND \"CardSeal\" ~ '^[0-9A-F]{16}$' AND \"KeyVersion\" BETWEEN 0 AND 255 AND \"CardSealStatus\" IN ('VALID', 'INVALID'))");
                    table.CheckConstraint("CK_Sales_Contract", "(\"Type\" IN ('SUBSCRIPTION', 'RECONSTITUTION')) = (\"ProductCode\" IS NOT NULL AND \"ContractIndex\" BETWEEN 0 AND 3 AND \"FirstServiceDay\" IS NOT NULL AND \"LastServiceDay\" >= \"FirstServiceDay\")");
                    table.CheckConstraint("CK_Sales_Hashes", "\"PreviousHash\" ~ '^[0-9A-F]{64}$' AND \"LineHash\" ~ '^[0-9A-F]{64}$'");
                    table.CheckConstraint("CK_Sales_Original", "(\"Type\" = 'RECONSTITUTION') = (\"OriginalSaleCounterCode\" IS NOT NULL AND \"OriginalSaleNumber\" >= 1)");
                    table.CheckConstraint("CK_Sales_Result", "\"Result\" IN ('RECORDED', 'ANOMALY')");
                    table.CheckConstraint("CK_Sales_SaleNumber", "\"SaleNumber\" >= 1");
                    table.CheckConstraint("CK_Sales_Signature", "\"Signature\" ~ '^[0-9A-F]{128}$'");
                    table.CheckConstraint("CK_Sales_Type", "\"Type\" IN ('SUBSCRIPTION', 'CARD_ISSUE', 'PROFILE_RENEWAL', 'RECONSTITUTION', 'NEW_CARD_FEE')");
                    table.ForeignKey(
                        name: "FK_Sales_Cards_CardId_OrganizationId",
                        columns: x => new { x.CardId, x.OrganizationId },
                        principalTable: "Cards",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Sales_HolderProofs_ProofId_OrganizationId",
                        columns: x => new { x.ProofId, x.OrganizationId },
                        principalTable: "HolderProofs",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Sales_Holders_HolderId_OrganizationId",
                        columns: x => new { x.HolderId, x.OrganizationId },
                        principalTable: "Holders",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Sales_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Sales_Sales_OriginalSaleId_OrganizationId",
                        columns: x => new { x.OriginalSaleId, x.OrganizationId },
                        principalTable: "Sales",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Sales_Terminals_CounterId_OrganizationId",
                        columns: x => new { x.CounterId, x.OrganizationId },
                        principalTable: "Terminals",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CardHolders",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CardId = table.Column<int>(type: "integer", nullable: false),
                    HolderId = table.Column<long>(type: "bigint", nullable: false),
                    SaleId = table.Column<long>(type: "bigint", nullable: false),
                    LinkedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardHolders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CardHolders_Cards_CardId_OrganizationId",
                        columns: x => new { x.CardId, x.OrganizationId },
                        principalTable: "Cards",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CardHolders_Holders_HolderId_OrganizationId",
                        columns: x => new { x.HolderId, x.OrganizationId },
                        principalTable: "Holders",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CardHolders_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CardHolders_Sales_SaleId_OrganizationId",
                        columns: x => new { x.SaleId, x.OrganizationId },
                        principalTable: "Sales",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SaleAnomalies",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CounterId = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SaleId = table.Column<long>(type: "bigint", nullable: true),
                    SaleNumber = table.Column<long>(type: "bigint", nullable: true),
                    CardUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Detail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    DetectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SaleAnomalies", x => x.Id);
                    table.CheckConstraint("CK_SaleAnomalies_Type", "\"Type\" IN ('SALE_MALFORMED', 'SALE_SIGNATURE_INVALID', 'SALE_CHAIN_BROKEN', 'SALE_OTHER_ORGANIZATION', 'SALE_NUMBER_CONFLICT', 'SALE_SEQUENCE_GAP', 'SALE_PRICE_MISMATCH', 'SALE_NOT_IN_GRID', 'SALE_START_OUT_OF_RANGE', 'SALE_TERM_MISMATCH', 'SALE_PROOF_MISSING', 'SALE_HOLDER_REQUIRED', 'SALE_HOLDER_MISMATCH', 'SALE_SLOT_IN_USE', 'SALE_CARD_UNKNOWN', 'SALE_CARD_ALREADY_ISSUED', 'SALE_CARD_SEAL_INVALID', 'SALE_ORIGINAL_NOT_FOUND', 'SALE_FEE_WITHOUT_LOSS')");
                    table.ForeignKey(
                        name: "FK_SaleAnomalies_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SaleAnomalies_Sales_SaleId_OrganizationId",
                        columns: x => new { x.SaleId, x.OrganizationId },
                        principalTable: "Sales",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SaleAnomalies_Terminals_CounterId_OrganizationId",
                        columns: x => new { x.CounterId, x.OrganizationId },
                        principalTable: "Terminals",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Terminals_EquipmentType",
                table: "Terminals",
                sql: "\"EquipmentType\" IN ('TERMINAL', 'COUNTER')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Terminals_JournalPublicKey",
                table: "Terminals",
                sql: "(\"EquipmentType\" = 'COUNTER') = (\"JournalPublicKey\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_EdgeSettlements_SaleId",
                table: "EdgeSettlements",
                column: "SaleId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EdgeSettlements_SaleId_OrganizationId",
                table: "EdgeSettlements",
                columns: new[] { "SaleId", "OrganizationId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgeSettlements_Shape",
                table: "EdgeSettlements",
                sql: "(\"Outcome\" = 'GAP_CLOSED') = (\"EdgePassageId\" IS NULL AND \"SaleId\" IS NULL AND \"GapFromCounter\" IS NOT NULL AND \"GapFromCounter\" <= \"Counter\")");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgeSettlements_Source",
                table: "EdgeSettlements",
                sql: "\"Outcome\" = 'GAP_CLOSED' OR ((\"EdgePassageId\" IS NULL) <> (\"SaleId\" IS NULL))");

            migrationBuilder.CreateIndex(
                name: "IX_EdgeAnomalies_ContractWithoutSale",
                table: "EdgeAnomalies",
                columns: new[] { "OrganizationId", "Detail" },
                unique: true,
                filter: "\"Type\" = 'CONTRACT_WITHOUT_SALE'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgeAnomalies_Type",
                table: "EdgeAnomalies",
                sql: "\"Type\" IN ('CARD_COUNTER_GAP', 'CARD_COUNTER_REWIND', 'CARD_MAC_INVALID', 'MIRROR_MISMATCH', 'CLOCK_SKEW', 'STALE_EVENT', 'OPPOSED_AT_EVENT_TIME', 'UNKNOWN_CARD_ACCEPTED', 'LISTS_STALE', 'TERMINAL_SEQUENCE_GAP', 'ZONE_DEFAULTED', 'FARE_NOT_FOUND', 'CARD_DATA_INVALID', 'SERVICE_DAY_MISMATCH', 'SECTION_DEFAULTED', 'CONTRACT_WITHOUT_SALE')");

            migrationBuilder.CreateIndex(
                name: "IX_CardHolders_CardId",
                table: "CardHolders",
                column: "CardId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CardHolders_CardId_OrganizationId",
                table: "CardHolders",
                columns: new[] { "CardId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_CardHolders_HolderId_OrganizationId",
                table: "CardHolders",
                columns: new[] { "HolderId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_CardHolders_OrganizationId_HolderId",
                table: "CardHolders",
                columns: new[] { "OrganizationId", "HolderId" });

            migrationBuilder.CreateIndex(
                name: "IX_CardHolders_SaleId_OrganizationId",
                table: "CardHolders",
                columns: new[] { "SaleId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_SaleAnomalies_CounterId_OrganizationId",
                table: "SaleAnomalies",
                columns: new[] { "CounterId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_SaleAnomalies_OrganizationId_Id",
                table: "SaleAnomalies",
                columns: new[] { "OrganizationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SaleAnomalies_OrganizationId_Type_Id",
                table: "SaleAnomalies",
                columns: new[] { "OrganizationId", "Type", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SaleAnomalies_SaleId",
                table: "SaleAnomalies",
                column: "SaleId");

            migrationBuilder.CreateIndex(
                name: "IX_SaleAnomalies_SaleId_OrganizationId",
                table: "SaleAnomalies",
                columns: new[] { "SaleId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_SaleBatches_CounterId_BatchId",
                table: "SaleBatches",
                columns: new[] { "CounterId", "BatchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SaleBatches_CounterId_OrganizationId",
                table: "SaleBatches",
                columns: new[] { "CounterId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_SaleBatches_OrganizationId",
                table: "SaleBatches",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Sales_CardId_Id",
                table: "Sales",
                columns: new[] { "CardId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_CardId_OrganizationId",
                table: "Sales",
                columns: new[] { "CardId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_CounterId_OrganizationId",
                table: "Sales",
                columns: new[] { "CounterId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_CounterId_SaleNumber",
                table: "Sales",
                columns: new[] { "CounterId", "SaleNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sales_HolderId_OrganizationId",
                table: "Sales",
                columns: new[] { "HolderId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_OrganizationId_CounterCode_SaleNumber",
                table: "Sales",
                columns: new[] { "OrganizationId", "CounterCode", "SaleNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_OrganizationId_Id",
                table: "Sales",
                columns: new[] { "OrganizationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_OrganizationId_ServiceDay",
                table: "Sales",
                columns: new[] { "OrganizationId", "ServiceDay" });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_OriginalSaleId_OrganizationId",
                table: "Sales",
                columns: new[] { "OriginalSaleId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_ProofId_OrganizationId",
                table: "Sales",
                columns: new[] { "ProofId", "OrganizationId" });

            migrationBuilder.AddForeignKey(
                name: "FK_EdgeSettlements_Sales_SaleId_OrganizationId",
                table: "EdgeSettlements",
                columns: new[] { "SaleId", "OrganizationId" },
                principalTable: "Sales",
                principalColumns: new[] { "Id", "OrganizationId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(ProtectionAndGrantsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_protect_card_holders_truncate ON ""CardHolders"";
DROP TRIGGER IF EXISTS trg_protect_card_holders ON ""CardHolders"";
DROP TRIGGER IF EXISTS trg_protect_sale_anomalies_truncate ON ""SaleAnomalies"";
DROP TRIGGER IF EXISTS trg_protect_sale_anomalies ON ""SaleAnomalies"";
DROP TRIGGER IF EXISTS trg_protect_sale_batches_truncate ON ""SaleBatches"";
DROP TRIGGER IF EXISTS trg_protect_sale_batches ON ""SaleBatches"";
DROP TRIGGER IF EXISTS trg_protect_sales_truncate ON ""Sales"";
DROP TRIGGER IF EXISTS trg_protect_sales ON ""Sales"";
DROP FUNCTION IF EXISTS prevent_sales_tampering();
" + TerminalIdentityV1Sql);

            migrationBuilder.DropForeignKey(
                name: "FK_EdgeSettlements_Sales_SaleId_OrganizationId",
                table: "EdgeSettlements");

            migrationBuilder.DropTable(
                name: "CardHolders");

            migrationBuilder.DropTable(
                name: "SaleAnomalies");

            migrationBuilder.DropTable(
                name: "SaleBatches");

            migrationBuilder.DropTable(
                name: "Sales");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Terminals_Id_OrganizationId",
                table: "Terminals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Terminals_EquipmentType",
                table: "Terminals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Terminals_JournalPublicKey",
                table: "Terminals");

            migrationBuilder.DropIndex(
                name: "IX_EdgeSettlements_SaleId",
                table: "EdgeSettlements");

            migrationBuilder.DropIndex(
                name: "IX_EdgeSettlements_SaleId_OrganizationId",
                table: "EdgeSettlements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgeSettlements_Shape",
                table: "EdgeSettlements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgeSettlements_Source",
                table: "EdgeSettlements");

            migrationBuilder.DropIndex(
                name: "IX_EdgeAnomalies_ContractWithoutSale",
                table: "EdgeAnomalies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgeAnomalies_Type",
                table: "EdgeAnomalies");

            migrationBuilder.DropColumn(
                name: "EquipmentType",
                table: "Terminals");

            migrationBuilder.DropColumn(
                name: "JournalPublicKey",
                table: "Terminals");

            migrationBuilder.DropColumn(
                name: "SaleId",
                table: "EdgeSettlements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgeSettlements_Shape",
                table: "EdgeSettlements",
                sql: "(\"Outcome\" = 'GAP_CLOSED') = (\"EdgePassageId\" IS NULL AND \"GapFromCounter\" IS NOT NULL AND \"GapFromCounter\" <= \"Counter\")");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgeAnomalies_Type",
                table: "EdgeAnomalies",
                sql: "\"Type\" IN ('CARD_COUNTER_GAP', 'CARD_COUNTER_REWIND', 'CARD_MAC_INVALID', 'MIRROR_MISMATCH', 'CLOCK_SKEW', 'STALE_EVENT', 'OPPOSED_AT_EVENT_TIME', 'UNKNOWN_CARD_ACCEPTED', 'LISTS_STALE', 'TERMINAL_SEQUENCE_GAP', 'ZONE_DEFAULTED', 'FARE_NOT_FOUND', 'CARD_DATA_INVALID', 'SERVICE_DAY_MISMATCH', 'SECTION_DEFAULTED')");
        }

        // LOT-7.2a : le type d'équipement et la clé du journal d'un guichet sont des colonnes d'identité (G2, G3) : fixées à
        // l'enrôlement, jamais modifiées. Ventes, lots, anomalies et liens carte-porteur sont des pièces d'audit (recette,
        // fraude) : en ajout seul. Protection contre l'erreur et l'accident (y compris via janus_app), pas contre un
        // propriétaire ou un superutilisateur malveillant qui désactiverait les triggers. Droits de janus_runtime : SELECT et
        // INSERT seulement, aucune colonne modifiable (rien dans v_column_updates).
        private const string ProtectionAndGrantsSql = @"
CREATE OR REPLACE FUNCTION protect_terminal_identity()
RETURNS TRIGGER AS $$
BEGIN
    IF OLD.""Status"" = 1 THEN
        RAISE EXCEPTION 'Terminal revocation is irreversible.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.""Id"" IS DISTINCT FROM OLD.""Id"" OR NEW.""OrganizationId"" IS DISTINCT FROM OLD.""OrganizationId""
       OR NEW.""Code"" IS DISTINCT FROM OLD.""Code"" OR NEW.""TokenHash"" IS DISTINCT FROM OLD.""TokenHash""
       OR NEW.""ExpiresAt"" IS DISTINCT FROM OLD.""ExpiresAt"" OR NEW.""CreatedAt"" IS DISTINCT FROM OLD.""CreatedAt""
       OR NEW.""CreatedBy"" IS DISTINCT FROM OLD.""CreatedBy""
       OR NEW.""EquipmentType"" IS DISTINCT FROM OLD.""EquipmentType""
       OR NEW.""JournalPublicKey"" IS DISTINCT FROM OLD.""JournalPublicKey"" THEN
        RAISE EXCEPTION 'Terminal identity columns are immutable.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION prevent_sales_tampering()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION '% is append-only sales evidence. Modifications and deletions are strictly prohibited.', TG_TABLE_NAME
        USING ERRCODE = 'integrity_constraint_violation';
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_sales BEFORE UPDATE OR DELETE ON ""Sales"" FOR EACH ROW EXECUTE FUNCTION prevent_sales_tampering();
CREATE TRIGGER trg_protect_sales_truncate BEFORE TRUNCATE ON ""Sales"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_sales_tampering();
CREATE TRIGGER trg_protect_sale_batches BEFORE UPDATE OR DELETE ON ""SaleBatches"" FOR EACH ROW EXECUTE FUNCTION prevent_sales_tampering();
CREATE TRIGGER trg_protect_sale_batches_truncate BEFORE TRUNCATE ON ""SaleBatches"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_sales_tampering();
CREATE TRIGGER trg_protect_sale_anomalies BEFORE UPDATE OR DELETE ON ""SaleAnomalies"" FOR EACH ROW EXECUTE FUNCTION prevent_sales_tampering();
CREATE TRIGGER trg_protect_sale_anomalies_truncate BEFORE TRUNCATE ON ""SaleAnomalies"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_sales_tampering();
CREATE TRIGGER trg_protect_card_holders BEFORE UPDATE OR DELETE ON ""CardHolders"" FOR EACH ROW EXECUTE FUNCTION prevent_sales_tampering();
CREATE TRIGGER trg_protect_card_holders_truncate BEFORE TRUNCATE ON ""CardHolders"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_sales_tampering();

DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    EXECUTE 'REVOKE ALL ON TABLE public.""Sales"", public.""SaleBatches"", public.""SaleAnomalies"", public.""CardHolders"" FROM PUBLIC';
    EXECUTE 'REVOKE ALL ON SEQUENCE public.""Sales_Id_seq"", public.""SaleBatches_Id_seq"", public.""SaleAnomalies_Id_seq"", public.""CardHolders_Id_seq"" FROM PUBLIC';
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT SELECT, INSERT ON TABLE public.""Sales"", public.""SaleBatches"", public.""SaleAnomalies"", public.""CardHolders"" TO %I', v_runtime_user);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE public.""Sales_Id_seq"", public.""SaleBatches_Id_seq"", public.""SaleAnomalies_Id_seq"", public.""CardHolders_Id_seq"" TO %I', v_runtime_user);
    END IF;
END $$;
";

        // Fonction d'identité des bornes telle que créée par AddOrganizationsAndTerminals (retour arrière).
        private const string TerminalIdentityV1Sql = @"
CREATE OR REPLACE FUNCTION protect_terminal_identity()
RETURNS TRIGGER AS $$
BEGIN
    IF OLD.""Status"" = 1 THEN
        RAISE EXCEPTION 'Terminal revocation is irreversible.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.""Id"" IS DISTINCT FROM OLD.""Id"" OR NEW.""OrganizationId"" IS DISTINCT FROM OLD.""OrganizationId""
       OR NEW.""Code"" IS DISTINCT FROM OLD.""Code"" OR NEW.""TokenHash"" IS DISTINCT FROM OLD.""TokenHash""
       OR NEW.""ExpiresAt"" IS DISTINCT FROM OLD.""ExpiresAt"" OR NEW.""CreatedAt"" IS DISTINCT FROM OLD.""CreatedAt""
       OR NEW.""CreatedBy"" IS DISTINCT FROM OLD.""CreatedBy"" THEN
        RAISE EXCEPTION 'Terminal identity columns are immutable.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;
";
    }
}
