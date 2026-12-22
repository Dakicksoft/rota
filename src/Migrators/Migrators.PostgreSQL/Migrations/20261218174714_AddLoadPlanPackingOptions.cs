using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadPlanPackingOptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "gap_mm",
                table: "load_plans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "loading_mode",
                table: "load_plans",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Route");

            migrationBuilder.AddColumn<double>(
                name: "min_support_ratio",
                table: "load_plans",
                type: "double precision",
                nullable: false,
                defaultValue: 0.90000000000000002);

            migrationBuilder.AddColumn<string>(
                name: "route_strictness",
                table: "load_plans",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Strict");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "gap_mm",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "loading_mode",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "min_support_ratio",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "route_strictness",
                table: "load_plans");
        }
    }
}
