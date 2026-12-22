using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class LoadPlanSplit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "split_count",
                table: "load_plans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "split_group_id",
                table: "load_plans",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "split_index",
                table: "load_plans",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_load_plans_split_group_id",
                table: "load_plans",
                column: "split_group_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_load_plans_split_group_id",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "split_count",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "split_group_id",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "split_index",
                table: "load_plans");
        }
    }
}
