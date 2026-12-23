using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddFieldTillsAndAccounting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccountingMonths",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    SettingsVersion = table.Column<int>(type: "integer", nullable: false),
                    VatPermille = table.Column<int>(type: "integer", nullable: false),
                    LastSaleId = table.Column<long>(type: "bigint", nullable: false),
                    EntryCount = table.Column<int>(type: "integer", nullable: false),
                    TotalMillimes = table.Column<long>(type: "bigint", nullable: false),
                    EntriesHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ClosedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountingMonths", x => x.Id);
                    table.UniqueConstraint("AK_AccountingMonths_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_AccountingMonths_Month", "EXTRACT(DAY FROM \"Month\") = 1");
                    table.ForeignKey(
                        name: "FK_AccountingMonths_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AccountingSettings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CashAccount = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    BankAccount = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    CardAccount = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    SalesAccount = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    DeferredAccount = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    VatAccount = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    DifferenceAccount = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    VatPermille = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountingSettings", x => x.Id);
                    table.CheckConstraint("CK_AccountingSettings_Vat", "\"VatPermille\" BETWEEN 0 AND 300");
                    table.CheckConstraint("CK_AccountingSettings_Version", "\"Version\" >= 1");
                    table.ForeignKey(
                        name: "FK_AccountingSettings_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BankDeposits",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountMillimes = table.Column<long>(type: "bigint", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankDeposits", x => x.Id);
                    table.UniqueConstraint("AK_BankDeposits_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_BankDeposits_Amount", "\"AmountMillimes\" > 0");
                    table.ForeignKey(
                        name: "FK_BankDeposits_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BankLines",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Label = table.Column<string>(type: "character varying(140)", maxLength: 140, nullable: false),
                    Reference = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AmountMillimes = table.Column<long>(type: "bigint", nullable: false),
                    ImportedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ImportedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankLines", x => x.Id);
                    table.UniqueConstraint("AK_BankLines_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_BankLines_Amount", "\"AmountMillimes\" <> 0");
                    table.ForeignKey(
                        name: "FK_BankLines_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FieldMessages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FieldMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FieldMessages_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InspectionChecks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    LineCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SectionCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CardUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Accepted = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InspectionChecks", x => x.Id);
                    table.UniqueConstraint("AK_InspectionChecks_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.ForeignKey(
                        name: "FK_InspectionChecks_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InspectionChecks_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SalePayments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CounterId = table.Column<int>(type: "integer", nullable: false),
                    SaleNumber = table.Column<long>(type: "bigint", nullable: false),
                    Method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RecordedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalePayments", x => x.Id);
                    table.CheckConstraint("CK_SalePayments_Method", "\"Method\" IN ('CASH', 'CARD')");
                    table.CheckConstraint("CK_SalePayments_SaleNumber", "\"SaleNumber\" >= 1");
                    table.ForeignKey(
                        name: "FK_SalePayments_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalePayments_Terminals_CounterId_OrganizationId",
                        columns: x => new { x.CounterId, x.OrganizationId },
                        principalTable: "Terminals",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TillOpenings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CounterId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    ServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    FloatMillimes = table.Column<long>(type: "bigint", nullable: false),
                    OpenedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TillOpenings", x => x.Id);
                    table.UniqueConstraint("AK_TillOpenings_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_TillOpenings_Float", "\"FloatMillimes\" >= 0");
                    table.ForeignKey(
                        name: "FK_TillOpenings_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TillOpenings_Terminals_CounterId_OrganizationId",
                        columns: x => new { x.CounterId, x.OrganizationId },
                        principalTable: "Terminals",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AccountingEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    MonthId = table.Column<long>(type: "bigint", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Journal = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    Account = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Label = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    DebitMillimes = table.Column<long>(type: "bigint", nullable: false),
                    CreditMillimes = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountingEntries", x => x.Id);
                    table.CheckConstraint("CK_AccountingEntries_Side", "(\"DebitMillimes\" > 0 AND \"CreditMillimes\" = 0) OR (\"DebitMillimes\" = 0 AND \"CreditMillimes\" > 0)");
                    table.ForeignKey(
                        name: "FK_AccountingEntries_AccountingMonths_MonthId_OrganizationId",
                        columns: x => new { x.MonthId, x.OrganizationId },
                        principalTable: "AccountingMonths",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BankMatches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    BankLineId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DepositId = table.Column<long>(type: "bigint", nullable: true),
                    CardDay = table.Column<DateOnly>(type: "date", nullable: true),
                    ExpectedMillimes = table.Column<long>(type: "bigint", nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    MatchedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    MatchedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankMatches", x => x.Id);
                    table.CheckConstraint("CK_BankMatches_Cancelled", "(\"CancelledAt\" IS NULL) = (\"CancelledBy\" IS NULL) AND (\"CancelledAt\" IS NULL) = (\"CancelReason\" IS NULL)");
                    table.CheckConstraint("CK_BankMatches_Kind", "(\"Kind\" = 'DEPOSIT' AND \"DepositId\" IS NOT NULL AND \"CardDay\" IS NULL) OR (\"Kind\" = 'CARDS' AND \"DepositId\" IS NULL AND \"CardDay\" IS NOT NULL) OR (\"Kind\" = 'OTHER' AND \"DepositId\" IS NULL AND \"CardDay\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_BankMatches_BankDeposits_DepositId_OrganizationId",
                        columns: x => new { x.DepositId, x.OrganizationId },
                        principalTable: "BankDeposits",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BankMatches_BankLines_BankLineId_OrganizationId",
                        columns: x => new { x.BankLineId, x.OrganizationId },
                        principalTable: "BankLines",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FieldReports",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    CheckId = table.Column<long>(type: "bigint", nullable: true),
                    Category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    LineCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SectionCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    ReportedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FieldReports", x => x.Id);
                    table.CheckConstraint("CK_FieldReports_Category", "\"Category\" IN ('OFFENCE', 'INCIDENT')");
                    table.CheckConstraint("CK_FieldReports_Check", "(\"Category\" = 'OFFENCE') = (\"CheckId\" IS NOT NULL)");
                    table.CheckConstraint("CK_FieldReports_Kind", "\"Kind\" IN ('NO_VALID_TICKET', 'WRONG_LINE', 'OTHER_PERSON', 'MISSING_DOCUMENT', 'EQUIPMENT_DOWN', 'EQUIPMENT_DAMAGED', 'SCREEN_UNREADABLE', 'OTHER')");
                    table.ForeignKey(
                        name: "FK_FieldReports_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FieldReports_InspectionChecks_CheckId_OrganizationId",
                        columns: x => new { x.CheckId, x.OrganizationId },
                        principalTable: "InspectionChecks",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FieldReports_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TillClosings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CounterId = table.Column<int>(type: "integer", nullable: false),
                    CounterCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    OpeningId = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    ServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    FirstSaleNumber = table.Column<long>(type: "bigint", nullable: false),
                    LastSaleNumber = table.Column<long>(type: "bigint", nullable: false),
                    SaleCount = table.Column<int>(type: "integer", nullable: false),
                    FloatMillimes = table.Column<long>(type: "bigint", nullable: false),
                    ExpectedCashMillimes = table.Column<long>(type: "bigint", nullable: false),
                    ExpectedCardMillimes = table.Column<long>(type: "bigint", nullable: false),
                    CountedCashMillimes = table.Column<long>(type: "bigint", nullable: false),
                    CountedCardMillimes = table.Column<long>(type: "bigint", nullable: false),
                    Denominations = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ClosedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TillClosings", x => x.Id);
                    table.UniqueConstraint("AK_TillClosings_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_TillClosings_Amounts", "\"FloatMillimes\" >= 0 AND \"ExpectedCashMillimes\" >= \"FloatMillimes\" AND \"ExpectedCardMillimes\" >= 0 AND \"CountedCashMillimes\" >= 0 AND \"CountedCardMillimes\" >= 0");
                    table.CheckConstraint("CK_TillClosings_Range", "\"FirstSaleNumber\" >= 1 AND \"LastSaleNumber\" >= \"FirstSaleNumber\" - 1 AND \"SaleCount\" >= 0");
                    table.ForeignKey(
                        name: "FK_TillClosings_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TillClosings_Terminals_CounterId_OrganizationId",
                        columns: x => new { x.CounterId, x.OrganizationId },
                        principalTable: "Terminals",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TillClosings_TillOpenings_OpeningId_OrganizationId",
                        columns: x => new { x.OpeningId, x.OrganizationId },
                        principalTable: "TillOpenings",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BankDepositTills",
                columns: table => new
                {
                    ClosingId = table.Column<long>(type: "bigint", nullable: false),
                    DepositId = table.Column<long>(type: "bigint", nullable: false),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankDepositTills", x => x.ClosingId);
                    table.ForeignKey(
                        name: "FK_BankDepositTills_BankDeposits_DepositId_OrganizationId",
                        columns: x => new { x.DepositId, x.OrganizationId },
                        principalTable: "BankDeposits",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BankDepositTills_TillClosings_ClosingId_OrganizationId",
                        columns: x => new { x.ClosingId, x.OrganizationId },
                        principalTable: "TillClosings",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TillReviews",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    ClosingId = table.Column<long>(type: "bigint", nullable: false),
                    RecountedCashMillimes = table.Column<long>(type: "bigint", nullable: true),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ReviewedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TillReviews", x => x.Id);
                    table.CheckConstraint("CK_TillReviews_Recount", "\"RecountedCashMillimes\" IS NULL OR \"RecountedCashMillimes\" >= 0");
                    table.ForeignKey(
                        name: "FK_TillReviews_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TillReviews_TillClosings_ClosingId_OrganizationId",
                        columns: x => new { x.ClosingId, x.OrganizationId },
                        principalTable: "TillClosings",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountingEntries_MonthId_Number",
                table: "AccountingEntries",
                columns: new[] { "MonthId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountingEntries_MonthId_OrganizationId",
                table: "AccountingEntries",
                columns: new[] { "MonthId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountingMonths_OrganizationId_Month",
                table: "AccountingMonths",
                columns: new[] { "OrganizationId", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountingSettings_OrganizationId_Version",
                table: "AccountingSettings",
                columns: new[] { "OrganizationId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BankDeposits_OrganizationId_Day",
                table: "BankDeposits",
                columns: new[] { "OrganizationId", "Day" });

            migrationBuilder.CreateIndex(
                name: "IX_BankDeposits_OrganizationId_Reference",
                table: "BankDeposits",
                columns: new[] { "OrganizationId", "Reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BankDeposits_OrganizationId_RequestId",
                table: "BankDeposits",
                columns: new[] { "OrganizationId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BankDepositTills_ClosingId_OrganizationId",
                table: "BankDepositTills",
                columns: new[] { "ClosingId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_BankDepositTills_DepositId",
                table: "BankDepositTills",
                column: "DepositId");

            migrationBuilder.CreateIndex(
                name: "IX_BankDepositTills_DepositId_OrganizationId",
                table: "BankDepositTills",
                columns: new[] { "DepositId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_BankLines_OrganizationId_Day",
                table: "BankLines",
                columns: new[] { "OrganizationId", "Day" });

            migrationBuilder.CreateIndex(
                name: "IX_BankLines_OrganizationId_Reference",
                table: "BankLines",
                columns: new[] { "OrganizationId", "Reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BankMatches_BankLineId",
                table: "BankMatches",
                column: "BankLineId",
                unique: true,
                filter: "\"CancelledAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BankMatches_BankLineId_OrganizationId",
                table: "BankMatches",
                columns: new[] { "BankLineId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_BankMatches_DepositId",
                table: "BankMatches",
                column: "DepositId",
                unique: true,
                filter: "\"CancelledAt\" IS NULL AND \"DepositId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BankMatches_DepositId_OrganizationId",
                table: "BankMatches",
                columns: new[] { "DepositId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_BankMatches_OrganizationId_CardDay",
                table: "BankMatches",
                columns: new[] { "OrganizationId", "CardDay" },
                unique: true,
                filter: "\"CancelledAt\" IS NULL AND \"CardDay\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FieldMessages_OrganizationId_Id",
                table: "FieldMessages",
                columns: new[] { "OrganizationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_FieldReports_AccountId_RequestId",
                table: "FieldReports",
                columns: new[] { "AccountId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FieldReports_CheckId",
                table: "FieldReports",
                column: "CheckId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FieldReports_CheckId_OrganizationId",
                table: "FieldReports",
                columns: new[] { "CheckId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_FieldReports_OrganizationId_Id",
                table: "FieldReports",
                columns: new[] { "OrganizationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_InspectionChecks_AccountId_RequestId",
                table: "InspectionChecks",
                columns: new[] { "AccountId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InspectionChecks_AccountId_ServiceDay_Id",
                table: "InspectionChecks",
                columns: new[] { "AccountId", "ServiceDay", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_InspectionChecks_OrganizationId_ServiceDay",
                table: "InspectionChecks",
                columns: new[] { "OrganizationId", "ServiceDay" });

            migrationBuilder.CreateIndex(
                name: "IX_SalePayments_CounterId_OrganizationId",
                table: "SalePayments",
                columns: new[] { "CounterId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_SalePayments_CounterId_SaleNumber",
                table: "SalePayments",
                columns: new[] { "CounterId", "SaleNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalePayments_OrganizationId",
                table: "SalePayments",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_TillClosings_CounterId_FirstSaleNumber",
                table: "TillClosings",
                columns: new[] { "CounterId", "FirstSaleNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_TillClosings_CounterId_OrganizationId",
                table: "TillClosings",
                columns: new[] { "CounterId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_TillClosings_OpeningId",
                table: "TillClosings",
                column: "OpeningId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TillClosings_OpeningId_OrganizationId",
                table: "TillClosings",
                columns: new[] { "OpeningId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_TillClosings_OrganizationId_ServiceDay",
                table: "TillClosings",
                columns: new[] { "OrganizationId", "ServiceDay" });

            migrationBuilder.CreateIndex(
                name: "IX_TillOpenings_CounterId_Id",
                table: "TillOpenings",
                columns: new[] { "CounterId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_TillOpenings_CounterId_OrganizationId",
                table: "TillOpenings",
                columns: new[] { "CounterId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_TillOpenings_CounterId_RequestId",
                table: "TillOpenings",
                columns: new[] { "CounterId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TillOpenings_OrganizationId",
                table: "TillOpenings",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_TillReviews_ClosingId",
                table: "TillReviews",
                column: "ClosingId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TillReviews_ClosingId_OrganizationId",
                table: "TillReviews",
                columns: new[] { "ClosingId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_TillReviews_OrganizationId",
                table: "TillReviews",
                column: "OrganizationId");

            // Tout est en ajout seul. Seul un rapprochement encore ouvert peut être annulé, une fois.
            migrationBuilder.Sql(@"
CREATE TRIGGER trg_protect_inspection_checks BEFORE UPDATE OR DELETE ON ""InspectionChecks"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_inspection_checks_truncate BEFORE TRUNCATE ON ""InspectionChecks"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_field_reports BEFORE UPDATE OR DELETE ON ""FieldReports"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_field_reports_truncate BEFORE TRUNCATE ON ""FieldReports"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_field_messages BEFORE UPDATE OR DELETE ON ""FieldMessages"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_field_messages_truncate BEFORE TRUNCATE ON ""FieldMessages"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_sale_payments BEFORE UPDATE OR DELETE ON ""SalePayments"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_sale_payments_truncate BEFORE TRUNCATE ON ""SalePayments"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_till_openings BEFORE UPDATE OR DELETE ON ""TillOpenings"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_till_openings_truncate BEFORE TRUNCATE ON ""TillOpenings"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_till_closings BEFORE UPDATE OR DELETE ON ""TillClosings"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_till_closings_truncate BEFORE TRUNCATE ON ""TillClosings"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_accounting_settings BEFORE UPDATE OR DELETE ON ""AccountingSettings"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_accounting_settings_truncate BEFORE TRUNCATE ON ""AccountingSettings"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_till_reviews BEFORE UPDATE OR DELETE ON ""TillReviews"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_till_reviews_truncate BEFORE TRUNCATE ON ""TillReviews"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_bank_deposits BEFORE UPDATE OR DELETE ON ""BankDeposits"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_bank_deposits_truncate BEFORE TRUNCATE ON ""BankDeposits"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_bank_deposit_tills BEFORE UPDATE OR DELETE ON ""BankDepositTills"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_bank_deposit_tills_truncate BEFORE TRUNCATE ON ""BankDepositTills"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_bank_lines BEFORE UPDATE OR DELETE ON ""BankLines"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_bank_lines_truncate BEFORE TRUNCATE ON ""BankLines"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_accounting_months BEFORE UPDATE OR DELETE ON ""AccountingMonths"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_accounting_months_truncate BEFORE TRUNCATE ON ""AccountingMonths"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_accounting_entries BEFORE UPDATE OR DELETE ON ""AccountingEntries"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_accounting_entries_truncate BEFORE TRUNCATE ON ""AccountingEntries"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();

CREATE OR REPLACE FUNCTION protect_bank_matches()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP <> 'UPDATE' THEN
        RAISE EXCEPTION 'Bank matches cannot be deleted: cancel them instead.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF OLD.""CancelledAt"" IS NOT NULL OR NEW.""CancelledAt"" IS NULL THEN
        RAISE EXCEPTION 'A bank match can only be cancelled, once.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF (to_jsonb(NEW) - 'CancelledAt' - 'CancelledBy' - 'CancelReason') IS DISTINCT FROM (to_jsonb(OLD) - 'CancelledAt' - 'CancelledBy' - 'CancelReason') THEN
        RAISE EXCEPTION 'A bank match never changes.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;
CREATE TRIGGER trg_protect_bank_matches BEFORE UPDATE OR DELETE ON ""BankMatches"" FOR EACH ROW EXECUTE FUNCTION protect_bank_matches();
CREATE TRIGGER trg_protect_bank_matches_truncate BEFORE TRUNCATE ON ""BankMatches"" FOR EACH STATEMENT EXECUTE FUNCTION protect_bank_matches();
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountingEntries");

            migrationBuilder.DropTable(
                name: "AccountingSettings");

            migrationBuilder.DropTable(
                name: "BankDepositTills");

            migrationBuilder.DropTable(
                name: "BankMatches");

            migrationBuilder.DropTable(
                name: "FieldMessages");

            migrationBuilder.DropTable(
                name: "FieldReports");

            migrationBuilder.DropTable(
                name: "SalePayments");

            migrationBuilder.DropTable(
                name: "TillReviews");

            migrationBuilder.DropTable(
                name: "AccountingMonths");

            migrationBuilder.DropTable(
                name: "BankDeposits");

            migrationBuilder.DropTable(
                name: "BankLines");

            migrationBuilder.DropTable(
                name: "InspectionChecks");

            migrationBuilder.DropTable(
                name: "TillClosings");

            migrationBuilder.DropTable(
                name: "TillOpenings");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS protect_bank_matches();");
        }
    }
}
