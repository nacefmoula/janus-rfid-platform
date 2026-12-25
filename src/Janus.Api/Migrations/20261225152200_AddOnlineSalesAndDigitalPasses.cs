using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddOnlineSalesAndDigitalPasses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FieldReports_Check",
                table: "FieldReports");

            migrationBuilder.AddColumn<long>(
                name: "PassCheckId",
                table: "FieldReports",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SubscriptionApplications",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    HolderId = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    ProfileId = table.Column<int>(type: "integer", nullable: false),
                    RequestedFirstDay = table.Column<DateOnly>(type: "date", nullable: false),
                    GuardianName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PriceMillimes = table.Column<int>(type: "integer", nullable: true),
                    GridVersion = table.Column<int>(type: "integer", nullable: true),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DecidedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    DecisionReason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ProofId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionApplications", x => x.Id);
                    table.UniqueConstraint("AK_SubscriptionApplications_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_SubscriptionApplications_Price", "(\"PriceMillimes\" IS NOT NULL AND \"PriceMillimes\" >= 0 AND \"GridVersion\" IS NOT NULL) OR \"Status\" NOT IN ('APPROVED', 'ISSUED')");
                    table.CheckConstraint("CK_SubscriptionApplications_Reason", "\"DecisionReason\" IS NULL OR \"DecisionReason\" IN ('PHOTO_UNUSABLE', 'DOCUMENT_UNREADABLE', 'DOCUMENT_EXPIRED', 'WRONG_DOCUMENT', 'IDENTITY_MISMATCH', 'DUPLICATE', 'SUSPECTED_FORGERY')");
                    table.CheckConstraint("CK_SubscriptionApplications_Status", "\"Status\" IN ('DRAFT', 'SUBMITTED', 'TO_FIX', 'APPROVED', 'ISSUED', 'REJECTED', 'CANCELLED', 'EXPIRED')");
                    table.ForeignKey(
                        name: "FK_SubscriptionApplications_HolderProofs_ProofId",
                        column: x => x.ProofId,
                        principalTable: "HolderProofs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SubscriptionApplications_Holders_HolderId_OrganizationId",
                        columns: x => new { x.HolderId, x.OrganizationId },
                        principalTable: "Holders",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SubscriptionApplications_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SubscriptionApplications_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SubscriptionApplications_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Vehicles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    LineCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Vehicles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Vehicles_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    ApplicationId = table.Column<long>(type: "bigint", nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Detail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Actor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationEvents", x => x.Id);
                    table.CheckConstraint("CK_ApplicationEvents_Type", "\"Type\" IN ('CREATED', 'CHANGED', 'PHOTO_CHECKED', 'PROOF_ADDED', 'PROOF_REMOVED', 'SUBMITTED', 'FILE_VIEWED', 'APPROVED', 'FIX_REQUESTED', 'REJECTED', 'CANCELLED', 'PAID', 'REFUND_NEEDED', 'REFUNDED', 'ISSUED', 'EXPIRED', 'PASS_BLOCKED', 'PAPER_PRINTED')");
                    table.ForeignKey(
                        name: "FK_ApplicationEvents_SubscriptionApplications_ApplicationId_Or~",
                        columns: x => new { x.ApplicationId, x.OrganizationId },
                        principalTable: "SubscriptionApplications",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationFiles",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    ApplicationId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DocumentType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Content = table.Column<byte[]>(type: "bytea", nullable: true),
                    Verdict = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Issues = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ErasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationFiles", x => x.Id);
                    table.CheckConstraint("CK_ApplicationFiles_DocumentType", "(\"Kind\" = 'PROOF') = (\"DocumentType\" IS NOT NULL) AND (\"DocumentType\" IS NULL OR \"DocumentType\" IN ('SCHOOL_CERTIFICATE', 'UNIVERSITY_CERTIFICATE', 'STUDENT_CARD', 'MILITARY_CARD', 'DISABILITY_CARD'))");
                    table.CheckConstraint("CK_ApplicationFiles_Erasure", "(\"Content\" IS NULL) = (\"ErasedAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_ApplicationFiles_Kind", "\"Kind\" IN ('PHOTO', 'PROOF')");
                    table.CheckConstraint("CK_ApplicationFiles_Verdict", "\"Verdict\" IS NULL OR \"Verdict\" IN ('ACCEPTED', 'TO_REVIEW', 'REFUSED')");
                    table.ForeignKey(
                        name: "FK_ApplicationFiles_SubscriptionApplications_ApplicationId_Org~",
                        columns: x => new { x.ApplicationId, x.OrganizationId },
                        principalTable: "SubscriptionApplications",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DigitalPasses",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    HolderId = table.Column<long>(type: "bigint", nullable: false),
                    ApplicationId = table.Column<long>(type: "bigint", nullable: false),
                    ProductCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ProfileCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ProfileNature = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Variant = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Perimeter = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    FirstServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    LastServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountMillimes = table.Column<int>(type: "integer", nullable: false),
                    GridVersion = table.Column<int>(type: "integer", nullable: false),
                    SoldOn = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BlockedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    BlockedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    BlockReason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DigitalPasses", x => x.Id);
                    table.UniqueConstraint("AK_DigitalPasses_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_DigitalPasses_Amount", "\"AmountMillimes\" >= 0");
                    table.CheckConstraint("CK_DigitalPasses_Block", "(\"BlockedAt\" IS NULL) = (\"BlockedBy\" IS NULL) AND (\"BlockedAt\" IS NULL) = (\"BlockReason\" IS NULL)");
                    table.CheckConstraint("CK_DigitalPasses_Days", "\"FirstServiceDay\" <= \"LastServiceDay\"");
                    table.ForeignKey(
                        name: "FK_DigitalPasses_Holders_HolderId_OrganizationId",
                        columns: x => new { x.HolderId, x.OrganizationId },
                        principalTable: "Holders",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DigitalPasses_SubscriptionApplications_ApplicationId_Organi~",
                        columns: x => new { x.ApplicationId, x.OrganizationId },
                        principalTable: "SubscriptionApplications",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OnlinePayments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    ApplicationId = table.Column<long>(type: "bigint", nullable: false),
                    Reference = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ProviderPaymentId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    PaymentUrl = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    AmountMillimes = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SettledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RefundedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RefundedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OnlinePayments", x => x.Id);
                    table.CheckConstraint("CK_OnlinePayments_Amount", "\"AmountMillimes\" > 0");
                    table.CheckConstraint("CK_OnlinePayments_Method", "\"Method\" IS NULL OR \"Method\" IN ('CARD', 'MOBILE', 'WALLET', 'UNKNOWN')");
                    table.CheckConstraint("CK_OnlinePayments_Provider", "\"Provider\" IN ('SIMULATED', 'FLOUCI')");
                    table.CheckConstraint("CK_OnlinePayments_Refund", "(\"Status\" = 'REFUNDED') = (\"RefundedAt\" IS NOT NULL) AND (\"RefundedAt\" IS NULL) = (\"RefundedBy\" IS NULL)");
                    table.CheckConstraint("CK_OnlinePayments_Status", "\"Status\" IN ('PENDING', 'PAID', 'FAILED', 'TO_REFUND', 'REFUNDED')");
                    table.ForeignKey(
                        name: "FK_OnlinePayments_SubscriptionApplications_ApplicationId_Organ~",
                        columns: x => new { x.ApplicationId, x.OrganizationId },
                        principalTable: "SubscriptionApplications",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Boardings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    PassId = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    VehicleId = table.Column<int>(type: "integer", nullable: false),
                    LineCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    BoardedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Boardings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Boardings_DigitalPasses_PassId_OrganizationId",
                        columns: x => new { x.PassId, x.OrganizationId },
                        principalTable: "DigitalPasses",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Boardings_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PassChecks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    PassId = table.Column<long>(type: "bigint", nullable: true),
                    CredentialCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    LineCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SectionCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ServiceDay = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Shared = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PassChecks", x => x.Id);
                    table.UniqueConstraint("AK_PassChecks_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_PassChecks_Reason", "\"Reason\" IN ('VALID', 'UNREADABLE', 'OTHER_ORGANIZATION', 'FORGED', 'BLOCKED', 'CREDENTIAL_EXPIRED', 'WRONG_DEVICE', 'STALE', 'NOT_STARTED', 'EXPIRED', 'DAY_NOT_COVERED', 'PLACE_NOT_COVERED')");
                    table.ForeignKey(
                        name: "FK_PassChecks_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PassChecks_DigitalPasses_PassId_OrganizationId",
                        columns: x => new { x.PassId, x.OrganizationId },
                        principalTable: "DigitalPasses",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PassCredentials",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    PassId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DeviceKey = table.Column<string>(type: "character varying(86)", maxLength: 86, nullable: true),
                    IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IssuedBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PassCredentials", x => x.Id);
                    table.CheckConstraint("CK_PassCredentials_DeviceKey", "(\"Kind\" = 'MOBILE') = (\"DeviceKey\" IS NOT NULL)");
                    table.CheckConstraint("CK_PassCredentials_Kind", "\"Kind\" IN ('MOBILE', 'PAPER')");
                    table.ForeignKey(
                        name: "FK_PassCredentials_DigitalPasses_PassId_OrganizationId",
                        columns: x => new { x.PassId, x.OrganizationId },
                        principalTable: "DigitalPasses",
                        principalColumns: new[] { "Id", "OrganizationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FieldReports_PassCheckId",
                table: "FieldReports",
                column: "PassCheckId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FieldReports_PassCheckId_OrganizationId",
                table: "FieldReports",
                columns: new[] { "PassCheckId", "OrganizationId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_FieldReports_Check",
                table: "FieldReports",
                sql: "num_nonnulls(\"CheckId\", \"PassCheckId\") = CASE WHEN \"Category\" = 'OFFENCE' THEN 1 ELSE 0 END");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationEvents_ApplicationId_Id",
                table: "ApplicationEvents",
                columns: new[] { "ApplicationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationEvents_ApplicationId_OrganizationId",
                table: "ApplicationEvents",
                columns: new[] { "ApplicationId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationFiles_ApplicationId_Id",
                table: "ApplicationFiles",
                columns: new[] { "ApplicationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationFiles_ApplicationId_OrganizationId",
                table: "ApplicationFiles",
                columns: new[] { "ApplicationId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Boardings_OrganizationId_ServiceDay_VehicleId",
                table: "Boardings",
                columns: new[] { "OrganizationId", "ServiceDay", "VehicleId" });

            migrationBuilder.CreateIndex(
                name: "IX_Boardings_PassId_OrganizationId",
                table: "Boardings",
                columns: new[] { "PassId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Boardings_PassId_RequestId",
                table: "Boardings",
                columns: new[] { "PassId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Boardings_VehicleId",
                table: "Boardings",
                column: "VehicleId");

            migrationBuilder.CreateIndex(
                name: "IX_DigitalPasses_ApplicationId",
                table: "DigitalPasses",
                column: "ApplicationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DigitalPasses_ApplicationId_OrganizationId",
                table: "DigitalPasses",
                columns: new[] { "ApplicationId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_DigitalPasses_HolderId_LastServiceDay",
                table: "DigitalPasses",
                columns: new[] { "HolderId", "LastServiceDay" });

            migrationBuilder.CreateIndex(
                name: "IX_DigitalPasses_HolderId_OrganizationId",
                table: "DigitalPasses",
                columns: new[] { "HolderId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_DigitalPasses_OrganizationId_SoldOn",
                table: "DigitalPasses",
                columns: new[] { "OrganizationId", "SoldOn" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePayments_ApplicationId_OrganizationId",
                table: "OnlinePayments",
                columns: new[] { "ApplicationId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePayments_OnePaid",
                table: "OnlinePayments",
                column: "ApplicationId",
                unique: true,
                filter: "\"Status\" = 'PAID'");

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePayments_Provider_ProviderPaymentId",
                table: "OnlinePayments",
                columns: new[] { "Provider", "ProviderPaymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePayments_Reference",
                table: "OnlinePayments",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePayments_Status_CreatedAt",
                table: "OnlinePayments",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PassChecks_AccountId_RequestId",
                table: "PassChecks",
                columns: new[] { "AccountId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PassChecks_OrganizationId_ServiceDay",
                table: "PassChecks",
                columns: new[] { "OrganizationId", "ServiceDay" });

            migrationBuilder.CreateIndex(
                name: "IX_PassChecks_PassId_CheckedAt",
                table: "PassChecks",
                columns: new[] { "PassId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PassChecks_PassId_OrganizationId",
                table: "PassChecks",
                columns: new[] { "PassId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_PassCredentials_Code",
                table: "PassCredentials",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PassCredentials_OneInUse",
                table: "PassCredentials",
                columns: new[] { "PassId", "Kind" },
                unique: true,
                filter: "\"RevokedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PassCredentials_OrganizationId_ExpiresAt",
                table: "PassCredentials",
                columns: new[] { "OrganizationId", "ExpiresAt" },
                filter: "\"RevokedAt\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PassCredentials_PassId_OrganizationId",
                table: "PassCredentials",
                columns: new[] { "PassId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionApplications_HolderId_Id",
                table: "SubscriptionApplications",
                columns: new[] { "HolderId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionApplications_HolderId_OrganizationId",
                table: "SubscriptionApplications",
                columns: new[] { "HolderId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionApplications_OneOpen",
                table: "SubscriptionApplications",
                column: "HolderId",
                unique: true,
                filter: "\"Status\" IN ('DRAFT', 'SUBMITTED', 'TO_FIX', 'APPROVED')");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionApplications_OrganizationId_RequestId",
                table: "SubscriptionApplications",
                columns: new[] { "OrganizationId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionApplications_OrganizationId_Status_Id",
                table: "SubscriptionApplications",
                columns: new[] { "OrganizationId", "Status", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionApplications_ProductId",
                table: "SubscriptionApplications",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionApplications_ProfileId",
                table: "SubscriptionApplications",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionApplications_ProofId",
                table: "SubscriptionApplications",
                column: "ProofId");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_OrganizationId_Code",
                table: "Vehicles",
                columns: new[] { "OrganizationId", "Code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_FieldReports_PassChecks_PassCheckId_OrganizationId",
                table: "FieldReports",
                columns: new[] { "PassCheckId", "OrganizationId" },
                principalTable: "PassChecks",
                principalColumns: new[] { "Id", "OrganizationId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(@"
CREATE TRIGGER trg_protect_application_events BEFORE UPDATE OR DELETE ON ""ApplicationEvents"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_application_events_truncate BEFORE TRUNCATE ON ""ApplicationEvents"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_boardings BEFORE UPDATE OR DELETE ON ""Boardings"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_boardings_truncate BEFORE TRUNCATE ON ""Boardings"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_pass_checks BEFORE UPDATE OR DELETE ON ""PassChecks"" FOR EACH ROW EXECUTE FUNCTION prevent_append_only_tampering();
CREATE TRIGGER trg_protect_pass_checks_truncate BEFORE TRUNCATE ON ""PassChecks"" FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_tampering();

-- ADR-019 : une image se vide, elle ne se remplace pas. Un paiement reçu ne redevient jamais impayé.
CREATE FUNCTION protect_application_files() RETURNS TRIGGER AS $$
BEGIN
    IF OLD.""Content"" IS NULL OR NEW.""Content"" IS NOT NULL THEN
        RAISE EXCEPTION 'An application picture can only be erased.' USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;
CREATE TRIGGER trg_protect_application_files BEFORE UPDATE ON ""ApplicationFiles"" FOR EACH ROW EXECUTE FUNCTION protect_application_files();
CREATE FUNCTION protect_online_payments() RETURNS TRIGGER AS $$
BEGIN
    IF OLD.""Status"" IN ('PAID', 'REFUNDED') OR (OLD.""Status"" = 'TO_REFUND' AND NEW.""Status"" <> 'REFUNDED') THEN
        RAISE EXCEPTION 'A received online payment cannot change.' USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;
CREATE TRIGGER trg_protect_online_payments BEFORE UPDATE ON ""OnlinePayments"" FOR EACH ROW EXECUTE FUNCTION protect_online_payments();
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM ""SubscriptionApplications"") OR EXISTS (SELECT 1 FROM ""PassChecks"") THEN
        RAISE EXCEPTION 'Online applications or pass checks exist: this migration cannot be undone without losing evidence.';
    END IF;
END $$;");

            migrationBuilder.DropForeignKey(
                name: "FK_FieldReports_PassChecks_PassCheckId_OrganizationId",
                table: "FieldReports");

            migrationBuilder.DropTable(
                name: "ApplicationEvents");

            migrationBuilder.DropTable(
                name: "ApplicationFiles");

            migrationBuilder.DropTable(
                name: "Boardings");

            migrationBuilder.DropTable(
                name: "OnlinePayments");

            migrationBuilder.DropTable(
                name: "PassChecks");

            migrationBuilder.DropTable(
                name: "PassCredentials");

            migrationBuilder.DropTable(
                name: "Vehicles");

            migrationBuilder.DropTable(
                name: "DigitalPasses");

            migrationBuilder.DropTable(
                name: "SubscriptionApplications");

            migrationBuilder.DropIndex(
                name: "IX_FieldReports_PassCheckId",
                table: "FieldReports");

            migrationBuilder.DropIndex(
                name: "IX_FieldReports_PassCheckId_OrganizationId",
                table: "FieldReports");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FieldReports_Check",
                table: "FieldReports");

            migrationBuilder.DropColumn(
                name: "PassCheckId",
                table: "FieldReports");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FieldReports_Check",
                table: "FieldReports",
                sql: "(\"Category\" = 'OFFENCE') = (\"CheckId\" IS NOT NULL)");

            migrationBuilder.Sql("DROP FUNCTION protect_application_files(); DROP FUNCTION protect_online_payments();");
        }
    }
}
