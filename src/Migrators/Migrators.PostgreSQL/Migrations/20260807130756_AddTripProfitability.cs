using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddTripProfitability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "manifest_id",
                table: "fuel_reports",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "standard_costs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    origin_city = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    destination_city = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    origin_city_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    destination_city_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    body_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    standard_distance_km = table.Column<double>(type: "double precision", precision: 10, scale: 2, nullable: false),
                    standard_fuel_litres = table.Column<double>(type: "double precision", precision: 10, scale: 2, nullable: false),
                    standard_fuel_cost = table.Column<long>(type: "bigint", nullable: false),
                    standard_toll_cost = table.Column<long>(type: "bigint", nullable: false),
                    standard_driver_cost = table.Column<long>(type: "bigint", nullable: false),
                    standard_other_cost = table.Column<long>(type: "bigint", nullable: false),
                    standard_revenue = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("pk_standard_costs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "trip_expenses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    manifest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    description = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    incurred_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    receipt_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_reimbursable = table.Column<bool>(type: "boolean", nullable: false),
                    is_reimbursed = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("pk_trip_expenses", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_standard_costs_company_id_origin_city_key_destination_city_",
                table: "standard_costs",
                columns: new[] { "company_id", "origin_city_key", "destination_city_key", "body_type" },
                unique: true,
                filter: "deleted IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_standard_costs_company_id_public_id",
                table: "standard_costs",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_trip_expenses_company_id_driver_id_is_reimbursable_is_reimb",
                table: "trip_expenses",
                columns: new[] { "company_id", "driver_id", "is_reimbursable", "is_reimbursed" });

            migrationBuilder.CreateIndex(
                name: "ix_trip_expenses_company_id_public_id",
                table: "trip_expenses",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_trip_expenses_manifest_id",
                table: "trip_expenses",
                column: "manifest_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "standard_costs");

            migrationBuilder.DropTable(
                name: "trip_expenses");

            migrationBuilder.DropColumn(
                name: "manifest_id",
                table: "fuel_reports");
        }
    }
}
