using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadPlanCentreOfGravity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "centre_of_gravity_x_mm",
                table: "load_plans",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "centre_of_gravity_y_mm",
                table: "load_plans",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "centre_of_gravity_z_mm",
                table: "load_plans",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "lateral_offset_percent",
                table: "load_plans",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "longitudinal_position_percent",
                table: "load_plans",
                type: "double precision",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "centre_of_gravity_x_mm",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "centre_of_gravity_y_mm",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "centre_of_gravity_z_mm",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "lateral_offset_percent",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "longitudinal_position_percent",
                table: "load_plans");
        }
    }
}
