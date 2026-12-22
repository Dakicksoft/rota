using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadPlanItemStackingMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "delivery_sequence",
                table: "load_plan_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "max_stack_weight_on_top_kg",
                table: "load_plan_items",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "stacking_rule",
                table: "load_plan_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Stackable");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "delivery_sequence",
                table: "load_plan_items");

            migrationBuilder.DropColumn(
                name: "max_stack_weight_on_top_kg",
                table: "load_plan_items");

            migrationBuilder.DropColumn(
                name: "stacking_rule",
                table: "load_plan_items");
        }
    }
}
