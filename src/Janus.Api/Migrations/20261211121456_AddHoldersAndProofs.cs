using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddHoldersAndProofs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Holders",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FirstName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    BirthDate = table.Column<DateOnly>(type: "date", nullable: true),
                    IdentityRevision = table.Column<int>(type: "integer", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ErasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ErasedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Holders", x => x.Id);
                    table.UniqueConstraint("AK_Holders_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_Holders_BirthDate", "\"BirthDate\" IS NULL OR \"BirthDate\" >= DATE '1900-01-01'");
                    table.CheckConstraint("CK_Holders_Erasure", "(\"ErasedAt\" IS NULL AND \"ErasedBy\" IS NULL AND \"LastName\" IS NOT NULL AND \"FirstName\" IS NOT NULL AND \"BirthDate\" IS NOT NULL) OR (\"ErasedAt\" IS NOT NULL AND \"ErasedBy\" IS NOT NULL AND \"LastName\" IS NULL AND \"FirstName\" IS NULL AND \"BirthDate\" IS NULL)");
                    table.CheckConstraint("CK_Holders_IdentityRevision", "\"IdentityRevision\" >= 1");
                    table.CheckConstraint("CK_Holders_Names", "(\"LastName\" IS NULL OR char_length(\"LastName\") BETWEEN 1 AND 64) AND (\"FirstName\" IS NULL OR char_length(\"FirstName\") BETWEEN 1 AND 64)");
                    table.ForeignKey(
                        name: "FK_Holders_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "HolderProofs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    HolderId = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<int>(type: "integer", nullable: false),
                    DocumentReference = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Issuer = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    VerifiedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    LastValidDay = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HolderProofs", x => x.Id);
                    table.UniqueConstraint("AK_HolderProofs_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_HolderProofs_Days", "\"LastValidDay\" >= \"VerifiedOn\"");
                    table.CheckConstraint("CK_HolderProofs_DocumentReference", "\"DocumentReference\" IS NULL OR \"DocumentReference\" ~ '^[A-Z0-9][A-Z0-9/-]{0,31}$'");
                    table.CheckConstraint("CK_HolderProofs_Issuer", "(\"Issuer\" IS NULL OR (\"DocumentReference\" IS NOT NULL AND char_length(\"Issuer\") BETWEEN 1 AND 80))");
                    table.ForeignKey(
                        name: "FK_HolderProofs_Holders_HolderId_OrganizationId",
                        columns: x => new { x.HolderId, x.OrganizationId },
                        principalTable: "Holders",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HolderProofs_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HolderProofs_Profiles_ProfileId_OrganizationId",
                        columns: x => new { x.ProfileId, x.OrganizationId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "HolderAuditLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    HolderId = table.Column<long>(type: "bigint", nullable: false),
                    Action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ChangedFields = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ProofId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HolderAuditLogs", x => x.Id);
                    table.CheckConstraint("CK_HolderAuditLogs_Action", "\"Action\" IN ('CREATED', 'RECTIFIED', 'PROOF_ADDED', 'PROOF_WITHDRAWN', 'ERASED')");
                    table.CheckConstraint("CK_HolderAuditLogs_ChangedFields", "\"ChangedFields\" IS NULL OR \"ChangedFields\" ~ '^(lastName|firstName|birthDate|documentReference|issuer)(,(lastName|firstName|birthDate|documentReference|issuer))*$'");
                    table.CheckConstraint("CK_HolderAuditLogs_ReasonCode", "(\"ReasonCode\" IS NULL OR \"ReasonCode\" IN ('HOLDER_REQUEST', 'DATA_ENTRY_ERROR', 'DOCUMENT_INVALID', 'FRAUD_SUSPECTED', 'PURPOSE_ENDED')) AND ((\"Action\" IN ('RECTIFIED', 'PROOF_WITHDRAWN', 'ERASED')) = (\"ReasonCode\" IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_HolderAuditLogs_HolderProofs_ProofId_OrganizationId",
                        columns: x => new { x.ProofId, x.OrganizationId },
                        principalTable: "HolderProofs",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HolderAuditLogs_Holders_HolderId_OrganizationId",
                        columns: x => new { x.HolderId, x.OrganizationId },
                        principalTable: "Holders",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HolderAuditLogs_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "HolderProofWithdrawals",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    ProofId = table.Column<long>(type: "bigint", nullable: false),
                    WithdrawnOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HolderProofWithdrawals", x => x.Id);
                    table.CheckConstraint("CK_HolderProofWithdrawals_ReasonCode", "\"ReasonCode\" IN ('HOLDER_REQUEST', 'DATA_ENTRY_ERROR', 'DOCUMENT_INVALID', 'FRAUD_SUSPECTED', 'PURPOSE_ENDED')");
                    table.ForeignKey(
                        name: "FK_HolderProofWithdrawals_HolderProofs_ProofId_OrganizationId",
                        columns: x => new { x.ProofId, x.OrganizationId },
                        principalTable: "HolderProofs",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HolderProofWithdrawals_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HolderAuditLogs_HolderId_OrganizationId_Id",
                table: "HolderAuditLogs",
                columns: new[] { "HolderId", "OrganizationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_HolderAuditLogs_OrganizationId",
                table: "HolderAuditLogs",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_HolderAuditLogs_ProofId_OrganizationId",
                table: "HolderAuditLogs",
                columns: new[] { "ProofId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_HolderProofs_HolderId_OrganizationId",
                table: "HolderProofs",
                columns: new[] { "HolderId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_HolderProofs_OrganizationId_RequestId",
                table: "HolderProofs",
                columns: new[] { "OrganizationId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HolderProofs_ProfileId_OrganizationId",
                table: "HolderProofs",
                columns: new[] { "ProfileId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_HolderProofWithdrawals_OrganizationId",
                table: "HolderProofWithdrawals",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_HolderProofWithdrawals_ProofId",
                table: "HolderProofWithdrawals",
                column: "ProofId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HolderProofWithdrawals_ProofId_OrganizationId",
                table: "HolderProofWithdrawals",
                columns: new[] { "ProofId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Holders_OrganizationId_RequestId",
                table: "Holders",
                columns: new[] { "OrganizationId", "RequestId" },
                unique: true);

            // LOT-7.1c : porteurs et justificatifs. Données personnelles : la loi organique n° 2004-63 donne un droit de
            // rectification et impose de détruire les données quand le but est atteint. Seules la rectification et
            // l'effacement modifient donc un porteur (D1), par les colonnes listées dans v_column_updates ; les triggers
            // ci-dessous encadrent ces modifications. Protection contre l'erreur et l'accident, pas contre un propriétaire
            // ou un superutilisateur malveillant. Aucun DELETE, pour personne.
            migrationBuilder.Sql(@"
CREATE INDEX ""IX_Holders_OrganizationId_LastNameLower""
    ON ""Holders"" (""OrganizationId"", lower(""LastName"") text_pattern_ops) WHERE ""ErasedAt"" IS NULL;

CREATE OR REPLACE FUNCTION protect_holder_identity()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP <> 'UPDATE' THEN
        RAISE EXCEPTION 'Holders cannot be deleted: erase them instead.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF OLD.""ErasedAt"" IS NOT NULL THEN
        RAISE EXCEPTION 'An erased holder cannot change.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.""Id"" IS DISTINCT FROM OLD.""Id"" OR NEW.""OrganizationId"" IS DISTINCT FROM OLD.""OrganizationId""
       OR NEW.""RequestId"" IS DISTINCT FROM OLD.""RequestId"" OR NEW.""CreatedAt"" IS DISTINCT FROM OLD.""CreatedAt""
       OR NEW.""CreatedBy"" IS DISTINCT FROM OLD.""CreatedBy"" THEN
        RAISE EXCEPTION 'Holder identity columns are immutable.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.""IdentityRevision"" IS DISTINCT FROM OLD.""IdentityRevision"" + 1 THEN
        RAISE EXCEPTION 'Each holder change increments IdentityRevision by exactly one.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_holders BEFORE UPDATE OR DELETE ON ""Holders"" FOR EACH ROW EXECUTE FUNCTION protect_holder_identity();
CREATE TRIGGER trg_protect_holders_truncate BEFORE TRUNCATE ON ""Holders"" FOR EACH STATEMENT EXECUTE FUNCTION protect_holder_identity();

CREATE OR REPLACE FUNCTION protect_holder_proofs()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        IF EXISTS (SELECT 1 FROM ""Holders"" h WHERE h.""Id"" = NEW.""HolderId"" AND h.""ErasedAt"" IS NOT NULL) THEN
            RAISE EXCEPTION 'No proof can be added to an erased holder.'
                USING ERRCODE = 'integrity_constraint_violation';
        END IF;
        RETURN NEW;
    END IF;
    IF TG_OP <> 'UPDATE' THEN
        RAISE EXCEPTION 'Holder proofs cannot be deleted: withdraw them instead.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.""Id"" IS DISTINCT FROM OLD.""Id"" OR NEW.""OrganizationId"" IS DISTINCT FROM OLD.""OrganizationId""
       OR NEW.""HolderId"" IS DISTINCT FROM OLD.""HolderId"" OR NEW.""RequestId"" IS DISTINCT FROM OLD.""RequestId""
       OR NEW.""ProfileId"" IS DISTINCT FROM OLD.""ProfileId"" OR NEW.""VerifiedOn"" IS DISTINCT FROM OLD.""VerifiedOn""
       OR NEW.""LastValidDay"" IS DISTINCT FROM OLD.""LastValidDay"" OR NEW.""CreatedAt"" IS DISTINCT FROM OLD.""CreatedAt""
       OR NEW.""CreatedBy"" IS DISTINCT FROM OLD.""CreatedBy""
       OR NEW.""DocumentReference"" IS NOT NULL OR NEW.""Issuer"" IS NOT NULL THEN
        RAISE EXCEPTION 'A holder proof only changes when its holder is erased: reference and issuer are cleared.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM ""Holders"" h WHERE h.""Id"" = NEW.""HolderId"" AND h.""ErasedAt"" IS NOT NULL) THEN
        RAISE EXCEPTION 'A holder proof reference is cleared only after its holder is erased.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_holder_proofs BEFORE INSERT OR UPDATE OR DELETE ON ""HolderProofs"" FOR EACH ROW EXECUTE FUNCTION protect_holder_proofs();
CREATE TRIGGER trg_protect_holder_proofs_truncate BEFORE TRUNCATE ON ""HolderProofs"" FOR EACH STATEMENT EXECUTE FUNCTION protect_holder_proofs();

CREATE OR REPLACE FUNCTION prevent_holder_journal_tampering()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION '% is append-only: modifications and deletions are strictly prohibited.', TG_TABLE_NAME
        USING ERRCODE = 'integrity_constraint_violation';
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_protect_holder_proof_withdrawals BEFORE UPDATE OR DELETE ON ""HolderProofWithdrawals"" FOR EACH ROW EXECUTE FUNCTION prevent_holder_journal_tampering();
CREATE TRIGGER trg_protect_holder_proof_withdrawals_truncate BEFORE TRUNCATE ON ""HolderProofWithdrawals"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_holder_journal_tampering();
CREATE TRIGGER trg_protect_holder_audit_logs BEFORE UPDATE OR DELETE ON ""HolderAuditLogs"" FOR EACH ROW EXECUTE FUNCTION prevent_holder_journal_tampering();
CREATE TRIGGER trg_protect_holder_audit_logs_truncate BEFORE TRUNCATE ON ""HolderAuditLogs"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_holder_journal_tampering();

DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    EXECUTE 'REVOKE ALL ON TABLE public.""Holders"", public.""HolderProofs"", public.""HolderProofWithdrawals"", public.""HolderAuditLogs"" FROM PUBLIC';
    EXECUTE 'REVOKE ALL ON SEQUENCE public.""Holders_Id_seq"", public.""HolderProofs_Id_seq"", public.""HolderProofWithdrawals_Id_seq"", public.""HolderAuditLogs_Id_seq"" FROM PUBLIC';
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT SELECT, INSERT ON TABLE public.""Holders"", public.""HolderProofs"", public.""HolderProofWithdrawals"", public.""HolderAuditLogs"" TO %I', v_runtime_user);
        EXECUTE format('GRANT UPDATE (""LastName"", ""FirstName"", ""BirthDate"", ""IdentityRevision"", ""ErasedAt"", ""ErasedBy"") ON TABLE public.""Holders"" TO %I', v_runtime_user);
        EXECUTE format('GRANT UPDATE (""DocumentReference"", ""Issuer"") ON TABLE public.""HolderProofs"" TO %I', v_runtime_user);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE public.""Holders_Id_seq"", public.""HolderProofs_Id_seq"", public.""HolderProofWithdrawals_Id_seq"", public.""HolderAuditLogs_Id_seq"" TO %I', v_runtime_user);
    END IF;
END $$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_protect_holder_audit_logs_truncate ON ""HolderAuditLogs"";
DROP TRIGGER IF EXISTS trg_protect_holder_audit_logs ON ""HolderAuditLogs"";
DROP TRIGGER IF EXISTS trg_protect_holder_proof_withdrawals_truncate ON ""HolderProofWithdrawals"";
DROP TRIGGER IF EXISTS trg_protect_holder_proof_withdrawals ON ""HolderProofWithdrawals"";
DROP TRIGGER IF EXISTS trg_protect_holder_proofs_truncate ON ""HolderProofs"";
DROP TRIGGER IF EXISTS trg_protect_holder_proofs ON ""HolderProofs"";
DROP TRIGGER IF EXISTS trg_protect_holders_truncate ON ""Holders"";
DROP TRIGGER IF EXISTS trg_protect_holders ON ""Holders"";
DROP FUNCTION IF EXISTS prevent_holder_journal_tampering();
DROP FUNCTION IF EXISTS protect_holder_proofs();
DROP FUNCTION IF EXISTS protect_holder_identity();
DROP INDEX IF EXISTS ""IX_Holders_OrganizationId_LastNameLower"";
");
            migrationBuilder.DropTable(
                name: "HolderAuditLogs");

            migrationBuilder.DropTable(
                name: "HolderProofWithdrawals");

            migrationBuilder.DropTable(
                name: "HolderProofs");

            migrationBuilder.DropTable(
                name: "Holders");
        }
    }
}
