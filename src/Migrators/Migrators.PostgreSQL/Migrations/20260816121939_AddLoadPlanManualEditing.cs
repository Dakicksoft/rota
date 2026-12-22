using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadPlanManualEditing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "version",
                table: "load_plans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Eski satırlar motorun varsayılanını (RotateXY = 1) alır — aksi hâlde eski planlardaki
            // parçalar elle hiç döndürülemezdi.
            migrationBuilder.AddColumn<int>(
                name: "allowed_rotations",
                table: "load_plan_items",
                type: "integer",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "version",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "allowed_rotations",
                table: "load_plan_items");
        }
    }
}
