using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class DoubtfulReceivables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "doubtful_at",
                table: "ledger_invoices",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "doubtful_reason",
                table: "ledger_invoices",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "provision_amount",
                table: "ledger_invoices",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTime>(
                name: "written_off_at",
                table: "ledger_invoices",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_ledger_invoices_company_id_doubtful_at",
                table: "ledger_invoices",
                columns: new[] { "company_id", "doubtful_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_ledger_invoices_company_id_doubtful_at",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "doubtful_at",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "doubtful_reason",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "provision_amount",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "written_off_at",
                table: "ledger_invoices");
        }
    }
}
