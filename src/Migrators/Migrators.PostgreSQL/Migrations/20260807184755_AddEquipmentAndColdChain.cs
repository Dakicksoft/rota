using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddEquipmentAndColdChain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "equipment",
                table: "vehicles",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "has_multi_temperature",
                table: "vehicles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "max_temperature_c",
                table: "vehicles",
                type: "numeric(5,1)",
                precision: 5,
                scale: 1,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "min_temperature_c",
                table: "vehicles",
                type: "numeric(5,1)",
                precision: 5,
                scale: 1,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "max_temperature_c",
                table: "payloads",
                type: "numeric(5,1)",
                precision: 5,
                scale: 1,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "min_temperature_c",
                table: "payloads",
                type: "numeric(5,1)",
                precision: 5,
                scale: 1,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "required_equipment",
                table: "payloads",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "temperature_regime",
                table: "payloads",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_company_id_equipment",
                table: "vehicles",
                columns: new[] { "company_id", "equipment" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_vehicles_company_id_equipment",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "equipment",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "has_multi_temperature",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "max_temperature_c",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "min_temperature_c",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "max_temperature_c",
                table: "payloads");

            migrationBuilder.DropColumn(
                name: "min_temperature_c",
                table: "payloads");

            migrationBuilder.DropColumn(
                name: "required_equipment",
                table: "payloads");

            migrationBuilder.DropColumn(
                name: "temperature_regime",
                table: "payloads");
        }
    }
}
