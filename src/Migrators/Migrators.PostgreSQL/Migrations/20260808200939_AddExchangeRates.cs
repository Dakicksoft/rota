using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddExchangeRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "base_amount",
                table: "ledger_journals",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate",
                table: "ledger_journals",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate",
                table: "ledger_invoices",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "revalued_at",
                table: "ledger_invoices",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "revalued_rate",
                table: "ledger_invoices",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate",
                table: "carrier_settlements",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "revalued_at",
                table: "carrier_settlements",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "revalued_rate",
                table: "carrier_settlements",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);


            // Mevcut kayıtların tamamı yerel para birimindedir: TL karşılığı tutarın
            // kendisidir. Sıfır bırakılırsa mizan yeniden hesaplandığında tüm bakiyeler
            // sıfırlanır.
            migrationBuilder.Sql("UPDATE ledger_journals SET base_amount = amount, exchange_rate = 1;");

            migrationBuilder.CreateTable(
                name: "exchange_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    rate_date = table.Column<DateOnly>(type: "date", nullable: false),
                    unit = table.Column<int>(type: "integer", nullable: false),
                    forex_buying = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    forex_selling = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    banknote_buying = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    banknote_selling = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    bulletin_no = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exchange_rates", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rates_company_id_currency_rate_date",
                table: "exchange_rates",
                columns: new[] { "company_id", "currency", "rate_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rates_currency_rate_date",
                table: "exchange_rates",
                columns: new[] { "currency", "rate_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "exchange_rates");

            migrationBuilder.DropColumn(
                name: "base_amount",
                table: "ledger_journals");

            migrationBuilder.DropColumn(
                name: "exchange_rate",
                table: "ledger_journals");

            migrationBuilder.DropColumn(
                name: "exchange_rate",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "revalued_at",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "revalued_rate",
                table: "ledger_invoices");

            migrationBuilder.DropColumn(
                name: "exchange_rate",
                table: "carrier_settlements");

            migrationBuilder.DropColumn(
                name: "revalued_at",
                table: "carrier_settlements");

            migrationBuilder.DropColumn(
                name: "revalued_rate",
                table: "carrier_settlements");
        }
    }
}
