using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class ArabicNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ArabicNames",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Arabic = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArabicNames", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ArabicNames_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ArabicNames_OrganizationId_Name_Id",
                table: "ArabicNames",
                columns: new[] { "OrganizationId", "Name", "Id" });

            migrationBuilder.Sql(@"
CREATE TRIGGER trg_protect_arabic_names BEFORE UPDATE OR DELETE ON ""ArabicNames"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_arabic_names_truncate BEFORE TRUNCATE ON ""ArabicNames"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ArabicNames");
        }
    }
}
