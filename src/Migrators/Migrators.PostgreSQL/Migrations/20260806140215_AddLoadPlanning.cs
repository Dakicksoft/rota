using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadPlanning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "body_type",
                table: "vehicles",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "cargo_bay_height_mm",
                table: "vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "cargo_bay_length_mm",
                table: "vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "cargo_bay_width_mm",
                table: "vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "door_height_mm",
                table: "vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "door_width_mm",
                table: "vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_front_axle_load_kg",
                table: "vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_payload_kg",
                table: "vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_rear_axle_load_kg",
                table: "vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "load_plan_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    load_plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parcel_id = table.Column<Guid>(type: "uuid", nullable: true),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    label = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    position_x = table.Column<int>(type: "integer", nullable: false),
                    position_y = table.Column<int>(type: "integer", nullable: false),
                    position_z = table.Column<int>(type: "integer", nullable: false),
                    length_mm = table.Column<int>(type: "integer", nullable: false),
                    width_mm = table.Column<int>(type: "integer", nullable: false),
                    height_mm = table.Column<int>(type: "integer", nullable: false),
                    weight_kg = table.Column<double>(type: "double precision", nullable: false),
                    packing_sequence = table.Column<int>(type: "integer", nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_load_plan_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "load_plans",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bay_length_mm = table.Column<int>(type: "integer", nullable: false),
                    bay_width_mm = table.Column<int>(type: "integer", nullable: false),
                    bay_height_mm = table.Column<int>(type: "integer", nullable: false),
                    max_payload_kg = table.Column<int>(type: "integer", nullable: false),
                    volume_utilization_percent = table.Column<double>(type: "double precision", nullable: false),
                    weight_utilization_percent = table.Column<double>(type: "double precision", nullable: false),
                    total_weight_kg = table.Column<double>(type: "double precision", nullable: false),
                    is_axle_balance_valid = table.Column<bool>(type: "boolean", nullable: false),
                    front_axle_load_kg = table.Column<double>(type: "double precision", nullable: false),
                    rear_axle_load_kg = table.Column<double>(type: "double precision", nullable: false),
                    unplaced_count = table.Column<int>(type: "integer", nullable: false),
                    unplaced_items = table.Column<string>(type: "jsonb", nullable: true),
                    notes = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_load_plans", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_load_plan_items_company_id",
                table: "load_plan_items",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_load_plan_items_load_plan_id_packing_sequence",
                table: "load_plan_items",
                columns: new[] { "load_plan_id", "packing_sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_load_plan_items_parcel_id",
                table: "load_plan_items",
                column: "parcel_id");

            migrationBuilder.CreateIndex(
                name: "ix_load_plans_company_id",
                table: "load_plans",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_load_plans_company_id_public_id",
                table: "load_plans",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_load_plans_source_source_id",
                table: "load_plans",
                columns: new[] { "source", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_load_plans_vehicle_id",
                table: "load_plans",
                column: "vehicle_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "load_plan_items");

            migrationBuilder.DropTable(
                name: "load_plans");

            migrationBuilder.DropColumn(
                name: "body_type",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "cargo_bay_height_mm",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "cargo_bay_length_mm",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "cargo_bay_width_mm",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "door_height_mm",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "door_width_mm",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "max_front_axle_load_kg",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "max_payload_kg",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "max_rear_axle_load_kg",
                table: "vehicles");
        }
    }
}
