using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddFreightTariffMatrix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "freight_brackets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lane_id = table.Column<Guid>(type: "uuid", nullable: false),
                    min_quantity = table.Column<double>(type: "double precision", nullable: false),
                    max_quantity = table.Column<double>(type: "double precision", nullable: true),
                    unit_price = table.Column<long>(type: "bigint", nullable: false),
                    flat_price = table.Column<long>(type: "bigint", nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_freight_brackets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "freight_lanes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tariff_id = table.Column<Guid>(type: "uuid", nullable: false),
                    origin_city = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    destination_city = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    basis = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    minimum_charge = table.Column<long>(type: "bigint", nullable: false),
                    transit_days = table.Column<int>(type: "integer", nullable: true),
                    notes = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_freight_lanes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "freight_tariffs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: true),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_freight_tariffs", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_freight_brackets_lane_id_min_quantity",
                table: "freight_brackets",
                columns: new[] { "lane_id", "min_quantity" });

            migrationBuilder.CreateIndex(
                name: "ix_freight_lanes_tariff_id_origin_city_destination_city_mode",
                table: "freight_lanes",
                columns: new[] { "tariff_id", "origin_city", "destination_city", "mode" },
                unique: true,
                filter: "deleted IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_freight_tariffs_company_id_is_active_customer_id",
                table: "freight_tariffs",
                columns: new[] { "company_id", "is_active", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_freight_tariffs_company_id_public_id",
                table: "freight_tariffs",
                columns: new[] { "company_id", "public_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "freight_brackets");

            migrationBuilder.DropTable(
                name: "freight_lanes");

            migrationBuilder.DropTable(
                name: "freight_tariffs");
        }
    }
}
