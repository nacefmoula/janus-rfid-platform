using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPassPassages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PassPassages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    TerminalId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    PassId = table.Column<long>(type: "bigint", nullable: true),
                    CredentialCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Accepted = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    LineCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SectionCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SectionSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ListVersion = table.Column<long>(type: "bigint", nullable: false),
                    ListsStale = table.Column<bool>(type: "boolean", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Flag = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PassPassages", x => x.Id);
                    table.CheckConstraint("CK_PassPassages_Accepted", "\"Accepted\" = (\"Reason\" = 'VALID')");
                    table.CheckConstraint("CK_PassPassages_Flag", "\"Flag\" IS NULL OR \"Flag\" IN ('UNKNOWN_PASS', 'CLOCK_SKEW', 'BLOCKED_PASS')");
                    table.CheckConstraint("CK_PassPassages_Reason", "\"Reason\" IN ('VALID', 'UNREADABLE', 'OTHER_ORGANIZATION', 'FORGED', 'BLOCKED', 'CREDENTIAL_EXPIRED', 'WRONG_DEVICE', 'STALE', 'NOT_STARTED', 'EXPIRED', 'DAY_NOT_COVERED', 'PLACE_NOT_COVERED', 'ALREADY_USED')");
                    table.ForeignKey(
                        name: "FK_PassPassages_DigitalPasses_PassId_OrganizationId",
                        columns: x => new { x.PassId, x.OrganizationId },
                        principalTable: "DigitalPasses",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PassPassages_OrganizationId_ServiceDay",
                table: "PassPassages",
                columns: new[] { "OrganizationId", "ServiceDay" });

            migrationBuilder.CreateIndex(
                name: "IX_PassPassages_PassId_OccurredAt",
                table: "PassPassages",
                columns: new[] { "PassId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PassPassages_PassId_OrganizationId",
                table: "PassPassages",
                columns: new[] { "PassId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_PassPassages_TerminalId_EventId",
                table: "PassPassages",
                columns: new[] { "TerminalId", "EventId" },
                unique: true);

            // ADR-022 : un passage devant une borne ne se réécrit pas.
            migrationBuilder.Sql(@"
CREATE TRIGGER trg_protect_pass_passages BEFORE UPDATE OR DELETE ON ""PassPassages"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_pass_passages_truncate BEFORE TRUNCATE ON ""PassPassages"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PassPassages");
        }
    }
}
