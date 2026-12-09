using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <summary>
    /// LOT-7.0b (ADR-010 §7.1 et §10.1) : contrat de lot v2 des passages remontés (abonnements, section, journée
    /// de service, aucun montant). L'historique v1 reste tel quel : aucune ligne n'est modifiée (pas d'UPDATE, aucun
    /// trigger désactivé). <c>FormatVersion</c> est ajoutée avec DEFAULT 1, ce qui marque les lignes existantes sans
    /// les réécrire, puis le défaut est retiré : toute nouvelle ligne déclare sa version. Les colonnes v1 (zone) et
    /// v2 deviennent nullables, et une contrainte par version impose la forme exacte de chaque ligne.
    /// </summary>
    public partial class EdgePassagesContractV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgeAnomalies_Type",
                table: "EdgeAnomalies");

            migrationBuilder.AlterColumn<string>(
                name: "ZoneSource",
                table: "EdgePassages",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16);

            migrationBuilder.AlterColumn<string>(
                name: "ZoneId",
                table: "EdgePassages",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80);

            migrationBuilder.AddColumn<string>(
                name: "ContractSaleEquipmentId",
                table: "EdgePassages",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ContractSaleNumber",
                table: "EdgePassages",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "FormatVersion",
                table: "EdgePassages",
                type: "smallint",
                nullable: false,
                defaultValue: (short)1);

            // Les lignes existantes sont v1 ; aucune valeur implicite pour les suivantes.
            migrationBuilder.Sql(@"ALTER TABLE ""EdgePassages"" ALTER COLUMN ""FormatVersion"" DROP DEFAULT;");

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReportedServiceDay",
                table: "EdgePassages",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SectionId",
                table: "EdgePassages",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SectionSource",
                table: "EdgePassages",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ServiceDay",
                table: "EdgePassages",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgePassages_FormatVersion",
                table: "EdgePassages",
                sql: "\"FormatVersion\" IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgePassages_V1",
                table: "EdgePassages",
                sql: "\"FormatVersion\" <> 1 OR (\"ZoneId\" IS NOT NULL AND \"ZoneSource\" IS NOT NULL AND \"SectionId\" IS NULL AND \"SectionSource\" IS NULL AND \"ServiceDay\" IS NULL AND \"ReportedServiceDay\" IS NULL AND \"ContractSaleEquipmentId\" IS NULL AND \"ContractSaleNumber\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgePassages_V2",
                table: "EdgePassages",
                sql: "\"FormatVersion\" <> 2 OR (\"ZoneId\" IS NULL AND \"ZoneSource\" IS NULL AND \"SectionId\" IS NOT NULL AND \"SectionSource\" IN ('GPS', 'DRIVER', 'LINE_DEFAULT') AND \"ServiceDay\" IS NOT NULL AND \"ReportedServiceDay\" IS NOT NULL AND \"FareMillimes\" IS NULL AND \"FareGridVersion\" IS NULL AND \"DebitMillimes\" = 0 AND \"WalletBeforeMillimes\" IS NULL AND \"WalletAfterMillimes\" IS NULL AND \"AppliedActionNumber\" IS NULL AND cardinality(\"AppliedActionNumbers\") = 0 AND \"Kind\" IN ('VALIDATION', 'CARD_WRITE_ABORTED') AND CASE WHEN \"EdgeDecision\" = 'ACCEPTED' THEN \"Usage\" = 'CONTRACT' AND \"ContractIndex\" IS NOT NULL AND \"ContractSaleEquipmentId\" IS NOT NULL AND \"ContractSaleNumber\" >= 1 ELSE \"Usage\" = 'NONE' AND \"ContractIndex\" IS NULL AND \"ContractSaleEquipmentId\" IS NULL AND \"ContractSaleNumber\" IS NULL END)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgeAnomalies_Type",
                table: "EdgeAnomalies",
                sql: "\"Type\" IN ('CARD_COUNTER_GAP', 'CARD_COUNTER_REWIND', 'CARD_MAC_INVALID', 'MIRROR_MISMATCH', 'CLOCK_SKEW', 'STALE_EVENT', 'OPPOSED_AT_EVENT_TIME', 'UNKNOWN_CARD_ACCEPTED', 'LISTS_STALE', 'TERMINAL_SEQUENCE_GAP', 'ZONE_DEFAULTED', 'FARE_NOT_FOUND', 'CARD_DATA_INVALID', 'SERVICE_DAY_MISMATCH', 'SECTION_DEFAULTED')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgePassages_FormatVersion",
                table: "EdgePassages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgePassages_V1",
                table: "EdgePassages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgePassages_V2",
                table: "EdgePassages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EdgeAnomalies_Type",
                table: "EdgeAnomalies");

            migrationBuilder.DropColumn(
                name: "ContractSaleEquipmentId",
                table: "EdgePassages");

            migrationBuilder.DropColumn(
                name: "ContractSaleNumber",
                table: "EdgePassages");

            migrationBuilder.DropColumn(
                name: "FormatVersion",
                table: "EdgePassages");

            migrationBuilder.DropColumn(
                name: "ReportedServiceDay",
                table: "EdgePassages");

            migrationBuilder.DropColumn(
                name: "SectionId",
                table: "EdgePassages");

            migrationBuilder.DropColumn(
                name: "SectionSource",
                table: "EdgePassages");

            migrationBuilder.DropColumn(
                name: "ServiceDay",
                table: "EdgePassages");

            migrationBuilder.AlterColumn<string>(
                name: "ZoneSource",
                table: "EdgePassages",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ZoneId",
                table: "EdgePassages",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_EdgeAnomalies_Type",
                table: "EdgeAnomalies",
                sql: "\"Type\" IN ('CARD_COUNTER_GAP', 'CARD_COUNTER_REWIND', 'CARD_MAC_INVALID', 'MIRROR_MISMATCH', 'CLOCK_SKEW', 'STALE_EVENT', 'OPPOSED_AT_EVENT_TIME', 'UNKNOWN_CARD_ACCEPTED', 'LISTS_STALE', 'TERMINAL_SEQUENCE_GAP', 'ZONE_DEFAULTED', 'FARE_NOT_FOUND')");
        }
    }
}
