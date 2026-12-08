using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddEdgeSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_WalletLedgerEntries_EntryType",
                table: "WalletLedgerEntries");

            migrationBuilder.CreateTable(
                name: "EdgeSettlements",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CardId = table.Column<int>(type: "integer", nullable: false),
                    CardUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Outcome = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Counter = table.Column<long>(type: "bigint", nullable: false),
                    GapFromCounter = table.Column<long>(type: "bigint", nullable: true),
                    EdgePassageId = table.Column<long>(type: "bigint", nullable: true),
                    DebitMillimes = table.Column<int>(type: "integer", nullable: false),
                    CreditMillimes = table.Column<int>(type: "integer", nullable: false),
                    AdjustmentMillimes = table.Column<int>(type: "integer", nullable: false),
                    AdjustmentReason = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    MirrorBeforeMillimes = table.Column<int>(type: "integer", nullable: false),
                    MirrorAfterMillimes = table.Column<int>(type: "integer", nullable: false),
                    LedgerWatermark = table.Column<long>(type: "bigint", nullable: false),
                    SettledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EdgeSettlements", x => x.Id);
                    table.CheckConstraint("CK_EdgeSettlements_AdjustmentReason", "\"AdjustmentReason\" IS NULL OR \"AdjustmentReason\" IN ('ONLINE_CREDIT_NOT_ON_CARD', 'ONLINE_OPERATION_NOT_ON_CARD', 'CARD_MIRROR_DRIFT', 'INCOHERENT_AMOUNTS', 'COUNTER_GAP', 'LATE_AFTER_GAP')");
                    table.CheckConstraint("CK_EdgeSettlements_Amounts", "\"Counter\" >= 0 AND \"DebitMillimes\" >= 0 AND \"CreditMillimes\" >= 0 AND \"MirrorBeforeMillimes\" >= 0 AND \"MirrorAfterMillimes\" >= 0");
                    table.CheckConstraint("CK_EdgeSettlements_Outcome", "\"Outcome\" IN ('POSTED', 'REWIND_NOT_POSTED', 'GAP_CLOSED', 'LATE_AFTER_GAP')");
                    table.CheckConstraint("CK_EdgeSettlements_Shape", "(\"Outcome\" = 'GAP_CLOSED') = (\"EdgePassageId\" IS NULL AND \"GapFromCounter\" IS NOT NULL AND \"GapFromCounter\" <= \"Counter\")");
                    table.ForeignKey(
                        name: "FK_EdgeSettlements_Cards_CardId_OrganizationId",
                        columns: x => new { x.CardId, x.OrganizationId },
                        principalTable: "Cards",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EdgeSettlements_EdgePassages_EdgePassageId",
                        column: x => x.EdgePassageId,
                        principalTable: "EdgePassages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EdgeSettlements_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_WalletLedgerEntries_EntryType",
                table: "WalletLedgerEntries",
                sql: "\"EntryType\" IN ('OPENING_BALANCE', 'FARE_DEBIT', 'ADMIN_CREDIT', 'ADMIN_ADJUSTMENT', 'ACTION_CREDIT', 'RECONCILIATION_ADJUSTMENT')");

            migrationBuilder.CreateIndex(
                name: "IX_EdgeAnomalies_CardUid_Id",
                table: "EdgeAnomalies",
                columns: new[] { "CardUid", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_EdgeAnomalies_Type_Id",
                table: "EdgeAnomalies",
                columns: new[] { "Type", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_EdgeSettlements_CardId_Counter_Gap",
                table: "EdgeSettlements",
                columns: new[] { "CardId", "Counter" },
                unique: true,
                filter: "\"Outcome\" = 'GAP_CLOSED'");

            migrationBuilder.CreateIndex(
                name: "IX_EdgeSettlements_CardId_Counter_Passage",
                table: "EdgeSettlements",
                columns: new[] { "CardId", "Counter" },
                unique: true,
                filter: "\"Outcome\" IN ('POSTED', 'LATE_AFTER_GAP')");

            migrationBuilder.CreateIndex(
                name: "IX_EdgeSettlements_CardId_OrganizationId",
                table: "EdgeSettlements",
                columns: new[] { "CardId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_EdgeSettlements_EdgePassageId",
                table: "EdgeSettlements",
                column: "EdgePassageId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EdgeSettlements_OrganizationId",
                table: "EdgeSettlements",
                column: "OrganizationId");

            // LOT-6A.2 : les règlements sont des pièces comptables (rapprochement carte / miroir) : append-only,
            // comme les autres tables de la borne (fonction du lot 6A.1). Protection contre l'erreur et
            // l'accident, pas contre un propriétaire ou un superutilisateur malveillant.
            migrationBuilder.Sql(@"
CREATE TRIGGER trg_protect_edge_settlements BEFORE UPDATE OR DELETE ON ""EdgeSettlements"" FOR EACH ROW EXECUTE FUNCTION prevent_edge_sync_tampering();
CREATE TRIGGER trg_protect_edge_settlements_truncate BEFORE TRUNCATE ON ""EdgeSettlements"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_edge_sync_tampering();

DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    EXECUTE 'REVOKE ALL ON TABLE public.""EdgeSettlements"" FROM PUBLIC';
    EXECUTE 'REVOKE ALL ON SEQUENCE public.""EdgeSettlements_Id_seq"" FROM PUBLIC';
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT SELECT, INSERT ON TABLE public.""EdgeSettlements"" TO %I', v_runtime_user);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE public.""EdgeSettlements_Id_seq"" TO %I', v_runtime_user);
    END IF;
END $$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_protect_edge_settlements_truncate ON ""EdgeSettlements"";
DROP TRIGGER IF EXISTS trg_protect_edge_settlements ON ""EdgeSettlements"";
");

            migrationBuilder.DropTable(
                name: "EdgeSettlements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WalletLedgerEntries_EntryType",
                table: "WalletLedgerEntries");

            migrationBuilder.DropIndex(
                name: "IX_EdgeAnomalies_CardUid_Id",
                table: "EdgeAnomalies");

            migrationBuilder.DropIndex(
                name: "IX_EdgeAnomalies_Type_Id",
                table: "EdgeAnomalies");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WalletLedgerEntries_EntryType",
                table: "WalletLedgerEntries",
                sql: "\"EntryType\" IN ('OPENING_BALANCE', 'FARE_DEBIT', 'ADMIN_CREDIT', 'ADMIN_ADJUSTMENT')");
        }
    }
}
