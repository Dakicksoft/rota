using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class LoadPlanWorkOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "work_order",
                table: "load_plans",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "work_order",
                table: "load_plans");
        }
    }
}
