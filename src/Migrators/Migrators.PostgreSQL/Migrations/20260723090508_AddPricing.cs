using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "purchase_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payload_id = table.Column<Guid>(type: "uuid", nullable: true),
                    service_quote_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_rates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "service_quote_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_quote_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    details = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_quote_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "service_quotes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    request_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    service_rate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payload_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    meta = table.Column<string>(type: "jsonb", nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_quotes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "service_rate_fees",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_rate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    min = table.Column<double>(type: "double precision", nullable: true),
                    max = table.Column<double>(type: "double precision", nullable: true),
                    fee = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    zone_id = table.Column<Guid>(type: "uuid", nullable: true),
                    service_area_id = table.Column<Guid>(type: "uuid", nullable: true),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    is_fallback = table.Column<bool>(type: "boolean", nullable: false),
                    label = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_rate_fees", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "service_rate_parcel_fees",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_rate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    size = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    length = table.Column<double>(type: "double precision", nullable: true),
                    width = table.Column<double>(type: "double precision", nullable: true),
                    height = table.Column<double>(type: "double precision", nullable: true),
                    dimensions_unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    max_weight = table.Column<double>(type: "double precision", nullable: true),
                    weight_unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    fee = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_rate_parcel_fees", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "service_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    service_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    service_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    rate_calculation_method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    base_fee = table.Column<long>(type: "bigint", nullable: true),
                    per_unit_fee = table.Column<long>(type: "bigint", nullable: true),
                    per_unit_type = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    max_distance = table.Column<double>(type: "double precision", nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    estimated_days = table.Column<int>(type: "integer", nullable: true),
                    has_cod_fee = table.Column<bool>(type: "boolean", nullable: false),
                    cod_calculation_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    cod_flat_fee = table.Column<long>(type: "bigint", nullable: true),
                    cod_percent = table.Column<double>(type: "double precision", nullable: true),
                    has_peak_hours_fee = table.Column<bool>(type: "boolean", nullable: false),
                    peak_hours_calculation_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    peak_hours_flat_fee = table.Column<long>(type: "bigint", nullable: true),
                    peak_hours_percent = table.Column<double>(type: "double precision", nullable: true),
                    peak_hours_start = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    peak_hours_end = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    service_area_id = table.Column<Guid>(type: "uuid", nullable: true),
                    zone_id = table.Column<Guid>(type: "uuid", nullable: true),
                    order_config_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_rates", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_rates_company_id_public_id",
                table: "purchase_rates",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_rates_order_id",
                table: "purchase_rates",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_quote_items_service_quote_id",
                table: "service_quote_items",
                column: "service_quote_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_quotes_company_id_public_id",
                table: "service_quotes",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_service_quotes_payload_id",
                table: "service_quotes",
                column: "payload_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_rate_fees_service_rate_id",
                table: "service_rate_fees",
                column: "service_rate_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_rate_parcel_fees_service_rate_id",
                table: "service_rate_parcel_fees",
                column: "service_rate_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_rates_company_id_public_id",
                table: "service_rates",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_service_rates_company_id_service_area_id",
                table: "service_rates",
                columns: new[] { "company_id", "service_area_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "purchase_rates");

            migrationBuilder.DropTable(
                name: "service_quote_items");

            migrationBuilder.DropTable(
                name: "service_quotes");

            migrationBuilder.DropTable(
                name: "service_rate_fees");

            migrationBuilder.DropTable(
                name: "service_rate_parcel_fees");

            migrationBuilder.DropTable(
                name: "service_rates");
        }
    }
}
