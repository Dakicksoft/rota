using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadPlanItemLoadedState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "loaded_at",
                table: "load_plan_items",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "loaded_by_name",
                table: "load_plan_items",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "loaded_by_user_id",
                table: "load_plan_items",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "loaded_at",
                table: "load_plan_items");

            migrationBuilder.DropColumn(
                name: "loaded_by_name",
                table: "load_plan_items");

            migrationBuilder.DropColumn(
                name: "loaded_by_user_id",
                table: "load_plan_items");
        }
    }
}
