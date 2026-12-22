using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class IdentityRbac : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ai_generation_used_this_month",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "analysis_used_this_month",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "current_period_end",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "current_period_start",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "tier",
                schema: "identity",
                table: "users");

            migrationBuilder.AlterColumn<string>(
                name: "description",
                schema: "identity",
                table: "roles",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "display_name",
                schema: "identity",
                table: "roles",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_system",
                schema: "identity",
                table: "roles",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "display_name",
                schema: "identity",
                table: "roles");

            migrationBuilder.DropColumn(
                name: "is_system",
                schema: "identity",
                table: "roles");

            migrationBuilder.AddColumn<int>(
                name: "ai_generation_used_this_month",
                schema: "identity",
                table: "users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "analysis_used_this_month",
                schema: "identity",
                table: "users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "current_period_end",
                schema: "identity",
                table: "users",
                type: "timestamp without time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "current_period_start",
                schema: "identity",
                table: "users",
                type: "timestamp without time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "tier",
                schema: "identity",
                table: "users",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Free");

            migrationBuilder.AlterColumn<string>(
                name: "description",
                schema: "identity",
                table: "roles",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(256)",
                oldMaxLength: 256,
                oldNullable: true);
        }
    }
}
