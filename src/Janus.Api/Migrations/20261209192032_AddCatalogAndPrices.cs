using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCatalogAndPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PriceGrids",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    NewCardFeeMillimes = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriceGrids", x => x.Id);
                    table.UniqueConstraint("AK_PriceGrids_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_PriceGrids_NewCardFee", "\"NewCardFeeMillimes\" BETWEEN 0 AND 1000000");
                    table.CheckConstraint("CK_PriceGrids_Version", "\"Version\" >= 1");
                    table.ForeignKey(
                        name: "FK_PriceGrids_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Products",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    DurationDays = table.Column<int>(type: "integer", nullable: false),
                    Variant = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    WholeNetwork = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Products", x => x.Id);
                    table.UniqueConstraint("AK_Products_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_Products_Code", "\"Code\" ~ '^[A-Z0-9][A-Z0-9-]{0,15}$'");
                    table.CheckConstraint("CK_Products_Duration", "\"DurationDays\" IN (7, 30, 182, 365)");
                    table.CheckConstraint("CK_Products_Variant", "\"Variant\" IN ('ALL_DAYS', 'SUNDAYS_AND_HOLIDAYS')");
                    table.ForeignKey(
                        name: "FK_Products_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Profiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Nature = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Profiles", x => x.Id);
                    table.UniqueConstraint("AK_Profiles_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_Profiles_Code", "\"Code\" ~ '^[A-Z0-9][A-Z0-9-]{0,15}$'");
                    table.CheckConstraint("CK_Profiles_Nature", "\"Nature\" IN ('CIVIL', 'SCHOOL', 'UNIVERSITY', 'FREE')");
                    table.ForeignKey(
                        name: "FK_Profiles_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProductSections",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    LineCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SectionCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductSections", x => x.Id);
                    table.CheckConstraint("CK_ProductSections_LineCode", "\"LineCode\" ~ '^[A-Z0-9][A-Z0-9-]{0,15}$'");
                    table.CheckConstraint("CK_ProductSections_SectionCode", "\"SectionCode\" ~ '^[A-Z0-9][A-Z0-9-]{0,15}$'");
                    table.ForeignKey(
                        name: "FK_ProductSections_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductSections_Products_ProductId_OrganizationId",
                        columns: x => new { x.ProductId, x.OrganizationId },
                        principalTable: "Products",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PriceGridEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    PriceGridId = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    ProfileId = table.Column<int>(type: "integer", nullable: false),
                    PriceMillimes = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriceGridEntries", x => x.Id);
                    table.CheckConstraint("CK_PriceGridEntries_Price", "\"PriceMillimes\" BETWEEN 0 AND 1000000");
                    table.ForeignKey(
                        name: "FK_PriceGridEntries_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PriceGridEntries_PriceGrids_PriceGridId_OrganizationId",
                        columns: x => new { x.PriceGridId, x.OrganizationId },
                        principalTable: "PriceGrids",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PriceGridEntries_Products_ProductId_OrganizationId",
                        columns: x => new { x.ProductId, x.OrganizationId },
                        principalTable: "Products",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PriceGridEntries_Profiles_ProfileId_OrganizationId",
                        columns: x => new { x.ProfileId, x.OrganizationId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProfileVersions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    ProfileId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    EndOfYearMonth = table.Column<int>(type: "integer", nullable: true),
                    EndOfYearDay = table.Column<int>(type: "integer", nullable: true),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileVersions", x => x.Id);
                    table.CheckConstraint("CK_ProfileVersions_EndOfYear", "(\"EndOfYearMonth\" IS NULL AND \"EndOfYearDay\" IS NULL) OR (\"EndOfYearMonth\" BETWEEN 1 AND 12 AND \"EndOfYearDay\" BETWEEN 1 AND 31 AND NOT (\"EndOfYearMonth\" = 2 AND \"EndOfYearDay\" > 28) AND NOT (\"EndOfYearMonth\" IN (4, 6, 9, 11) AND \"EndOfYearDay\" = 31))");
                    table.CheckConstraint("CK_ProfileVersions_Status", "\"Status\" IN ('ACTIVE', 'INACTIVE')");
                    table.CheckConstraint("CK_ProfileVersions_Version", "\"Version\" >= 1");
                    table.ForeignKey(
                        name: "FK_ProfileVersions_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProfileVersions_Profiles_ProfileId_OrganizationId",
                        columns: x => new { x.ProfileId, x.OrganizationId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PriceGridEntries_OrganizationId",
                table: "PriceGridEntries",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_PriceGridEntries_PriceGridId_OrganizationId",
                table: "PriceGridEntries",
                columns: new[] { "PriceGridId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_PriceGridEntries_PriceGridId_ProductId_ProfileId",
                table: "PriceGridEntries",
                columns: new[] { "PriceGridId", "ProductId", "ProfileId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PriceGridEntries_ProductId_OrganizationId",
                table: "PriceGridEntries",
                columns: new[] { "ProductId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_PriceGridEntries_ProfileId_OrganizationId",
                table: "PriceGridEntries",
                columns: new[] { "ProfileId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_PriceGrids_OrganizationId_Version",
                table: "PriceGrids",
                columns: new[] { "OrganizationId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Products_OrganizationId_Code",
                table: "Products",
                columns: new[] { "OrganizationId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductSections_OrganizationId",
                table: "ProductSections",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductSections_ProductId_LineCode_SectionCode",
                table: "ProductSections",
                columns: new[] { "ProductId", "LineCode", "SectionCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductSections_ProductId_OrganizationId",
                table: "ProductSections",
                columns: new[] { "ProductId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Profiles_OrganizationId_Code",
                table: "Profiles",
                columns: new[] { "OrganizationId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProfileVersions_OrganizationId",
                table: "ProfileVersions",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileVersions_ProfileId_OrganizationId",
                table: "ProfileVersions",
                columns: new[] { "ProfileId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProfileVersions_ProfileId_Version",
                table: "ProfileVersions",
                columns: new[] { "ProfileId", "Version" },
                unique: true);

            // LOT-7.1b : catalogue versionné, jamais réécrit (prix sans modification rétroactive). Même fonction que le
            // référentiel du réseau (lot 7.1a) ; protection contre l'erreur et l'accident, pas contre un propriétaire ou un
            // superutilisateur malveillant. Aucune colonne n'entre dans v_column_updates.
            migrationBuilder.Sql(@"
CREATE TRIGGER trg_protect_profiles BEFORE UPDATE OR DELETE ON ""Profiles"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_profiles_truncate BEFORE TRUNCATE ON ""Profiles"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_profile_versions BEFORE UPDATE OR DELETE ON ""ProfileVersions"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_profile_versions_truncate BEFORE TRUNCATE ON ""ProfileVersions"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_products BEFORE UPDATE OR DELETE ON ""Products"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_products_truncate BEFORE TRUNCATE ON ""Products"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_product_sections BEFORE UPDATE OR DELETE ON ""ProductSections"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_product_sections_truncate BEFORE TRUNCATE ON ""ProductSections"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_price_grids BEFORE UPDATE OR DELETE ON ""PriceGrids"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_price_grids_truncate BEFORE TRUNCATE ON ""PriceGrids"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_price_grid_entries BEFORE UPDATE OR DELETE ON ""PriceGridEntries"" FOR EACH ROW EXECUTE FUNCTION prevent_referential_tampering();
CREATE TRIGGER trg_protect_price_grid_entries_truncate BEFORE TRUNCATE ON ""PriceGridEntries"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_referential_tampering();
DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    EXECUTE 'REVOKE ALL ON TABLE public.""Profiles"", public.""ProfileVersions"", public.""Products"", public.""ProductSections"", public.""PriceGrids"", public.""PriceGridEntries"" FROM PUBLIC';
    EXECUTE 'REVOKE ALL ON SEQUENCE public.""Profiles_Id_seq"", public.""ProfileVersions_Id_seq"", public.""Products_Id_seq"", public.""ProductSections_Id_seq"", public.""PriceGrids_Id_seq"", public.""PriceGridEntries_Id_seq"" FROM PUBLIC';
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT SELECT, INSERT ON TABLE public.""Profiles"", public.""ProfileVersions"", public.""Products"", public.""ProductSections"", public.""PriceGrids"", public.""PriceGridEntries"" TO %I', v_runtime_user);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE public.""Profiles_Id_seq"", public.""ProfileVersions_Id_seq"", public.""Products_Id_seq"", public.""ProductSections_Id_seq"", public.""PriceGrids_Id_seq"", public.""PriceGridEntries_Id_seq"" TO %I', v_runtime_user);
    END IF;
END $$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_protect_price_grid_entries_truncate ON ""PriceGridEntries"";
DROP TRIGGER IF EXISTS trg_protect_price_grid_entries ON ""PriceGridEntries"";
DROP TRIGGER IF EXISTS trg_protect_price_grids_truncate ON ""PriceGrids"";
DROP TRIGGER IF EXISTS trg_protect_price_grids ON ""PriceGrids"";
DROP TRIGGER IF EXISTS trg_protect_product_sections_truncate ON ""ProductSections"";
DROP TRIGGER IF EXISTS trg_protect_product_sections ON ""ProductSections"";
DROP TRIGGER IF EXISTS trg_protect_products_truncate ON ""Products"";
DROP TRIGGER IF EXISTS trg_protect_products ON ""Products"";
DROP TRIGGER IF EXISTS trg_protect_profile_versions_truncate ON ""ProfileVersions"";
DROP TRIGGER IF EXISTS trg_protect_profile_versions ON ""ProfileVersions"";
DROP TRIGGER IF EXISTS trg_protect_profiles_truncate ON ""Profiles"";
DROP TRIGGER IF EXISTS trg_protect_profiles ON ""Profiles"";
");
            migrationBuilder.DropTable(
                name: "PriceGridEntries");

            migrationBuilder.DropTable(
                name: "ProductSections");

            migrationBuilder.DropTable(
                name: "ProfileVersions");

            migrationBuilder.DropTable(
                name: "PriceGrids");

            migrationBuilder.DropTable(
                name: "Products");

            migrationBuilder.DropTable(
                name: "Profiles");
        }
    }
}
