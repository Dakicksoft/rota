using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class QuotationTaxRateAsPercent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "tax_rate",
                table: "quotation_lines",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(5,4)",
                oldPrecision: 5,
                oldScale: 4);

            // Birim değişikliği: KDV oranı kesirden yüzdeye geçiyor (0,20 → 20,00).
            // Sütun tipini değiştirip veriyi olduğu gibi bırakmak, mevcut tekliflerin
            // KDV'sini yüz kat küçük gösterirdi.
            migrationBuilder.Sql("UPDATE quotation_lines SET tax_rate = tax_rate * 100;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Önce değer, sonra tip: (5,4) sütunu 20,00'ı taşıyamaz.
            migrationBuilder.Sql("UPDATE quotation_lines SET tax_rate = tax_rate / 100;");

            migrationBuilder.AlterColumn<decimal>(
                name: "tax_rate",
                table: "quotation_lines",
                type: "numeric(5,4)",
                precision: 5,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(5,2)",
                oldPrecision: 5,
                oldScale: 2);
        }
    }
}
