using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddAccessorialCharges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "arrived_at",
                table: "waypoints",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "departed_at",
                table: "waypoints",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "accessorial_tariffs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    unit_price = table.Column<long>(type: "bigint", nullable: false),
                    unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    free_units = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    minimum_charge = table.Column<long>(type: "bigint", nullable: true),
                    maximum_charge = table.Column<long>(type: "bigint", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accessorial_tariffs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "fuel_surcharge_brackets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    min_price = table.Column<long>(type: "bigint", nullable: false),
                    max_price = table.Column<long>(type: "bigint", nullable: true),
                    percent = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fuel_surcharge_brackets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "fuel_surcharge_schedules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    current_diesel_price = table.Column<long>(type: "bigint", nullable: false),
                    price_updated_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fuel_surcharge_schedules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "order_charges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    waypoint_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    party = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    description = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    unit_price = table.Column<long>(type: "bigint", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    tariff_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_automatic = table.Column<bool>(type: "boolean", nullable: false),
                    is_billable = table.Column<bool>(type: "boolean", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_charges", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_accessorial_tariffs_company_id_public_id",
                table: "accessorial_tariffs",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_accessorial_tariffs_company_id_type_customer_id",
                table: "accessorial_tariffs",
                columns: new[] { "company_id", "type", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fuel_surcharge_brackets_schedule_id_min_price",
                table: "fuel_surcharge_brackets",
                columns: new[] { "schedule_id", "min_price" });

            migrationBuilder.CreateIndex(
                name: "ix_fuel_surcharge_schedules_company_id_customer_id_is_active",
                table: "fuel_surcharge_schedules",
                columns: new[] { "company_id", "customer_id", "is_active" });

            migrationBuilder.CreateIndex(
                name: "ix_fuel_surcharge_schedules_company_id_public_id",
                table: "fuel_surcharge_schedules",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_order_charges_company_id_public_id",
                table: "order_charges",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_order_charges_invoice_id",
                table: "order_charges",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_order_charges_order_id",
                table: "order_charges",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_order_charges_order_id_waypoint_id_type",
                table: "order_charges",
                columns: new[] { "order_id", "waypoint_id", "type" },
                unique: true,
                filter: "waypoint_id IS NOT NULL AND is_automatic AND deleted IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "accessorial_tariffs");

            migrationBuilder.DropTable(
                name: "fuel_surcharge_brackets");

            migrationBuilder.DropTable(
                name: "fuel_surcharge_schedules");

            migrationBuilder.DropTable(
                name: "order_charges");

            migrationBuilder.DropColumn(
                name: "arrived_at",
                table: "waypoints");

            migrationBuilder.DropColumn(
                name: "departed_at",
                table: "waypoints");
        }
    }
}
