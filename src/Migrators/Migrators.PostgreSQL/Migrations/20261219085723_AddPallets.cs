using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddPallets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "pallets",
                table: "load_plans",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "pallet_number",
                table: "load_plan_items",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "pallets",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "pallet_number",
                table: "load_plan_items");
        }
    }
}
