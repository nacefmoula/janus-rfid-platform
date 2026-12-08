using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddEdgeBatchReception : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EdgeBatches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    TerminalId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    EventCount = table.Column<int>(type: "integer", nullable: false),
                    ResultsJson = table.Column<string>(type: "jsonb", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EdgeBatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EdgeBatches_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EdgePassages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    ValidationId = table.Column<long>(type: "bigint", nullable: false),
                    TerminalId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CardId = table.Column<int>(type: "integer", nullable: true),
                    CardUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DecisionHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    EdgeDecision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    EdgeReason = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Usage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ContractIndex = table.Column<int>(type: "integer", nullable: true),
                    FareMillimes = table.Column<int>(type: "integer", nullable: true),
                    FareGridVersion = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    DebitMillimes = table.Column<int>(type: "integer", nullable: false),
                    CardCounterRead = table.Column<long>(type: "bigint", nullable: true),
                    LastKnownCardCounter = table.Column<long>(type: "bigint", nullable: true),
                    CardTransactionCounter = table.Column<long>(type: "bigint", nullable: true),
                    TransactionMac = table.Column<string>(type: "character(16)", fixedLength: true, maxLength: 16, nullable: true),
                    KeyVersion = table.Column<short>(type: "smallint", nullable: true),
                    WalletBeforeMillimes = table.Column<int>(type: "integer", nullable: true),
                    WalletAfterMillimes = table.Column<int>(type: "integer", nullable: true),
                    AppliedActionNumbers = table.Column<long[]>(type: "bigint[]", nullable: false),
                    AppliedActionNumber = table.Column<long>(type: "bigint", nullable: true),
                    Markers = table.Column<int>(type: "integer", nullable: false),
                    ListVersion = table.Column<long>(type: "bigint", nullable: false),
                    LineId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ZoneId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ZoneSource = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AbortReason = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    MacStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CorrectedOccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClockOffsetMs = table.Column<long>(type: "bigint", nullable: true),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Result = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EdgePassages", x => x.Id);
                    table.CheckConstraint("CK_EdgePassages_Amounts", "\"DebitMillimes\" >= 0 AND (\"WalletBeforeMillimes\" IS NULL OR \"WalletBeforeMillimes\" >= 0) AND (\"WalletAfterMillimes\" IS NULL OR \"WalletAfterMillimes\" >= 0)");
                    table.CheckConstraint("CK_EdgePassages_Kind", "\"Kind\" IN ('VALIDATION', 'ACTION_APPLIED', 'CARD_WRITE_ABORTED')");
                    table.CheckConstraint("CK_EdgePassages_MacStatus", "\"MacStatus\" IN ('ABSENT', 'VALID', 'INVALID')");
                    table.CheckConstraint("CK_EdgePassages_Proof", "(\"Status\" = 'CONFIRMED') = (\"CardTransactionCounter\" IS NOT NULL AND \"TransactionMac\" IS NOT NULL AND \"KeyVersion\" IS NOT NULL)");
                    table.CheckConstraint("CK_EdgePassages_Result", "\"Result\" IN ('RECORDED', 'ANOMALY')");
                    table.CheckConstraint("CK_EdgePassages_Status", "\"Status\" IN ('FINAL', 'CONFIRMED', 'ABORTED')");
                    table.ForeignKey(
                        name: "FK_EdgePassages_Cards_CardId_OrganizationId",
                        columns: x => new { x.CardId, x.OrganizationId },
                        principalTable: "Cards",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EdgePassages_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EdgePassages_Validations_ValidationId",
                        column: x => x.ValidationId,
                        principalTable: "Validations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EdgeAnomalies",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    TerminalId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    EdgePassageId = table.Column<long>(type: "bigint", nullable: true),
                    EventId = table.Column<Guid>(type: "uuid", nullable: true),
                    CardUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Detail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    DetectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EdgeAnomalies", x => x.Id);
                    table.CheckConstraint("CK_EdgeAnomalies_Type", "\"Type\" IN ('CARD_COUNTER_GAP', 'CARD_COUNTER_REWIND', 'CARD_MAC_INVALID', 'MIRROR_MISMATCH', 'CLOCK_SKEW', 'STALE_EVENT', 'OPPOSED_AT_EVENT_TIME', 'UNKNOWN_CARD_ACCEPTED', 'LISTS_STALE', 'TERMINAL_SEQUENCE_GAP', 'ZONE_DEFAULTED', 'FARE_NOT_FOUND')");
                    table.ForeignKey(
                        name: "FK_EdgeAnomalies_EdgePassages_EdgePassageId",
                        column: x => x.EdgePassageId,
                        principalTable: "EdgePassages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EdgeAnomalies_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EdgeAnomalies_EdgePassageId",
                table: "EdgeAnomalies",
                column: "EdgePassageId");

            migrationBuilder.CreateIndex(
                name: "IX_EdgeAnomalies_OrganizationId_Id",
                table: "EdgeAnomalies",
                columns: new[] { "OrganizationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_EdgeBatches_OrganizationId",
                table: "EdgeBatches",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EdgeBatches_TerminalId_BatchId",
                table: "EdgeBatches",
                columns: new[] { "TerminalId", "BatchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EdgePassages_CardId_OrganizationId",
                table: "EdgePassages",
                columns: new[] { "CardId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_EdgePassages_OrganizationId_CardUid_CardTransactionCounter",
                table: "EdgePassages",
                columns: new[] { "OrganizationId", "CardUid", "CardTransactionCounter" });

            migrationBuilder.CreateIndex(
                name: "IX_EdgePassages_TerminalId_Sequence",
                table: "EdgePassages",
                columns: new[] { "TerminalId", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_EdgePassages_ValidationId",
                table: "EdgePassages",
                column: "ValidationId",
                unique: true);

            // LOT-6A.1 : passages remontés, anomalies et lots sont des pièces d'audit (fraude, rapprochement) :
            // append-only, comme le journal comptable. Protection contre l'erreur et l'accident, pas contre un
            // propriétaire ou un superutilisateur malveillant.
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION prevent_edge_sync_tampering()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION '% is append-only edge evidence. Modifications and deletions are strictly prohibited.', TG_TABLE_NAME
        USING ERRCODE = 'integrity_constraint_violation';
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_edge_passages BEFORE UPDATE OR DELETE ON ""EdgePassages"" FOR EACH ROW EXECUTE FUNCTION prevent_edge_sync_tampering();
CREATE TRIGGER trg_protect_edge_passages_truncate BEFORE TRUNCATE ON ""EdgePassages"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_edge_sync_tampering();
CREATE TRIGGER trg_protect_edge_anomalies BEFORE UPDATE OR DELETE ON ""EdgeAnomalies"" FOR EACH ROW EXECUTE FUNCTION prevent_edge_sync_tampering();
CREATE TRIGGER trg_protect_edge_anomalies_truncate BEFORE TRUNCATE ON ""EdgeAnomalies"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_edge_sync_tampering();
CREATE TRIGGER trg_protect_edge_batches BEFORE UPDATE OR DELETE ON ""EdgeBatches"" FOR EACH ROW EXECUTE FUNCTION prevent_edge_sync_tampering();
CREATE TRIGGER trg_protect_edge_batches_truncate BEFORE TRUNCATE ON ""EdgeBatches"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_edge_sync_tampering();

DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    EXECUTE 'REVOKE ALL ON TABLE public.""EdgePassages"", public.""EdgeAnomalies"", public.""EdgeBatches"" FROM PUBLIC';
    EXECUTE 'REVOKE ALL ON SEQUENCE public.""EdgePassages_Id_seq"", public.""EdgeAnomalies_Id_seq"", public.""EdgeBatches_Id_seq"" FROM PUBLIC';

    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT SELECT, INSERT ON TABLE public.""EdgePassages"", public.""EdgeAnomalies"", public.""EdgeBatches"" TO %I', v_runtime_user);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE public.""EdgePassages_Id_seq"", public.""EdgeAnomalies_Id_seq"", public.""EdgeBatches_Id_seq"" TO %I', v_runtime_user);
    END IF;
END $$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_protect_edge_batches_truncate ON ""EdgeBatches"";
DROP TRIGGER IF EXISTS trg_protect_edge_batches ON ""EdgeBatches"";
DROP TRIGGER IF EXISTS trg_protect_edge_anomalies_truncate ON ""EdgeAnomalies"";
DROP TRIGGER IF EXISTS trg_protect_edge_anomalies ON ""EdgeAnomalies"";
DROP TRIGGER IF EXISTS trg_protect_edge_passages_truncate ON ""EdgePassages"";
DROP TRIGGER IF EXISTS trg_protect_edge_passages ON ""EdgePassages"";
DROP FUNCTION IF EXISTS prevent_edge_sync_tampering();
");

            migrationBuilder.DropTable(
                name: "EdgeAnomalies");

            migrationBuilder.DropTable(
                name: "EdgeBatches");

            migrationBuilder.DropTable(
                name: "EdgePassages");
        }
    }
}
