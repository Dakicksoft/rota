using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class VatWithholding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "withheld_vat",
                table: "ledger_invoices",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "withholding_code",
                table: "ledger_invoices",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "withholding_denominator",
                table: "ledger_invoices",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "withholding_numerator",
                table: "ledger_invoices",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "withholding_code",
                table: "contacts",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "withholding_denominator",
                table: "contacts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "withholding_numerator",
                table: "contacts",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "withheld_vat",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "withholding_code",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "withholding_denominator",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "withholding_numerator",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "withholding_code",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "withholding_denominator",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "withholding_numerator",
                table: "contacts");
        }
    }
}
