using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCardLossDeclarations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleAnomalies_Type",
                table: "SaleAnomalies");

            migrationBuilder.CreateTable(
                name: "CardLossDeclarations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CardId = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeclaredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    Actor = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardLossDeclarations", x => x.Id);
                    table.CheckConstraint("CK_CardLossDeclarations_Reason", "\"Reason\" IN ('LOST', 'STOLEN')");
                    table.ForeignKey(
                        name: "FK_CardLossDeclarations_Cards_CardId_OrganizationId",
                        columns: x => new { x.CardId, x.OrganizationId },
                        principalTable: "Cards",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CardLossDeclarations_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleAnomalies_Type",
                table: "SaleAnomalies",
                sql: "\"Type\" IN ('SALE_MALFORMED', 'SALE_SIGNATURE_INVALID', 'SALE_CHAIN_BROKEN', 'SALE_OTHER_ORGANIZATION', 'SALE_NUMBER_CONFLICT', 'SALE_SEQUENCE_GAP', 'SALE_PRICE_MISMATCH', 'SALE_NOT_IN_GRID', 'SALE_START_OUT_OF_RANGE', 'SALE_TERM_MISMATCH', 'SALE_PROOF_MISSING', 'SALE_HOLDER_REQUIRED', 'SALE_HOLDER_MISMATCH', 'SALE_SLOT_IN_USE', 'SALE_CARD_UNKNOWN', 'SALE_CARD_ALREADY_ISSUED', 'SALE_CARD_SEAL_INVALID', 'SALE_ORIGINAL_NOT_FOUND', 'SALE_FEE_WITHOUT_LOSS', 'SALE_REPLACEMENT_WITHOUT_LOSS', 'SALE_ALREADY_RECONSTITUTED', 'SALE_ORIGINAL_NOT_REPLACED')");

            migrationBuilder.CreateIndex(
                name: "IX_CardLossDeclarations_CardId",
                table: "CardLossDeclarations",
                column: "CardId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CardLossDeclarations_CardId_OrganizationId",
                table: "CardLossDeclarations",
                columns: new[] { "CardId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_CardLossDeclarations_OrganizationId_RequestId",
                table: "CardLossDeclarations",
                columns: new[] { "OrganizationId", "RequestId" },
                unique: true);

            migrationBuilder.Sql(ProtectionAndGrantsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_protect_declared_card ON ""Cards"";
DROP FUNCTION IF EXISTS protect_declared_card();
DROP TRIGGER IF EXISTS trg_protect_card_loss_declarations_truncate ON ""CardLossDeclarations"";
DROP TRIGGER IF EXISTS trg_protect_card_loss_declarations ON ""CardLossDeclarations"";
DROP FUNCTION IF EXISTS prevent_card_loss_declaration_tampering();
");

            migrationBuilder.DropTable(
                name: "CardLossDeclarations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleAnomalies_Type",
                table: "SaleAnomalies");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleAnomalies_Type",
                table: "SaleAnomalies",
                sql: "\"Type\" IN ('SALE_MALFORMED', 'SALE_SIGNATURE_INVALID', 'SALE_CHAIN_BROKEN', 'SALE_OTHER_ORGANIZATION', 'SALE_NUMBER_CONFLICT', 'SALE_SEQUENCE_GAP', 'SALE_PRICE_MISMATCH', 'SALE_NOT_IN_GRID', 'SALE_START_OUT_OF_RANGE', 'SALE_TERM_MISMATCH', 'SALE_PROOF_MISSING', 'SALE_HOLDER_REQUIRED', 'SALE_HOLDER_MISMATCH', 'SALE_SLOT_IN_USE', 'SALE_CARD_UNKNOWN', 'SALE_CARD_ALREADY_ISSUED', 'SALE_CARD_SEAL_INVALID', 'SALE_ORIGINAL_NOT_FOUND', 'SALE_FEE_WITHOUT_LOSS')");
        }

        // LOT-7.2b-2 (H8, H9) : une déclaration de perte ou de vol est une pièce d'audit en ajout seul, et elle rend
        // l'opposition de la carte irréversible : le statut d'une carte déclarée ne revient jamais à Active (0). Protection
        // contre l'erreur et l'accident (y compris via janus_app), pas contre un propriétaire ou un superutilisateur
        // malveillant qui désactiverait les triggers. Droits de janus_runtime : SELECT et INSERT seulement, aucune colonne
        // modifiable (rien dans v_column_updates). Aucun UPDATE de données, aucun trigger désactivé.
        private const string ProtectionAndGrantsSql = @"
CREATE OR REPLACE FUNCTION prevent_card_loss_declaration_tampering()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION '% is append-only. Modifications and deletions are strictly prohibited.', TG_TABLE_NAME
        USING ERRCODE = 'integrity_constraint_violation';
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_card_loss_declarations BEFORE UPDATE OR DELETE ON ""CardLossDeclarations""
    FOR EACH ROW EXECUTE FUNCTION prevent_card_loss_declaration_tampering();
CREATE TRIGGER trg_protect_card_loss_declarations_truncate BEFORE TRUNCATE ON ""CardLossDeclarations""
    FOR EACH STATEMENT EXECUTE FUNCTION prevent_card_loss_declaration_tampering();

CREATE OR REPLACE FUNCTION protect_declared_card()
RETURNS TRIGGER AS $$
BEGIN
    IF NEW.""Status"" <> 1 AND EXISTS (SELECT 1 FROM ""CardLossDeclarations"" d WHERE d.""CardId"" = OLD.""Id"") THEN
        RAISE EXCEPTION 'A card declared lost or stolen stays revoked.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_declared_card BEFORE UPDATE OF ""Status"" ON ""Cards""
    FOR EACH ROW EXECUTE FUNCTION protect_declared_card();

DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    EXECUTE 'REVOKE ALL ON TABLE public.""CardLossDeclarations"" FROM PUBLIC';
    EXECUTE 'REVOKE ALL ON SEQUENCE public.""CardLossDeclarations_Id_seq"" FROM PUBLIC';
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT SELECT, INSERT ON TABLE public.""CardLossDeclarations"" TO %I', v_runtime_user);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE public.""CardLossDeclarations_Id_seq"" TO %I', v_runtime_user);
    END IF;
END $$;
";
    }
}
