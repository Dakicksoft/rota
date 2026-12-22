using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddDespatchAdvice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "national_id",
                table: "drivers",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "despatch_advice_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    despatch_advice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parcel_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    declared_value = table.Column<long>(type: "bigint", nullable: true),
                    description = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_despatch_advice_lines", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "despatch_advices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ettn = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    despatched_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    supplier_title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    supplier_vkn = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
                    supplier_tax_office = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    supplier_address = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    supplier_district = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    supplier_city = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    customer_title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    customer_vkn = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: true),
                    customer_tckn = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: true),
                    customer_tax_office = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    customer_address = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    customer_district = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    customer_city = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    vehicle_plate = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    trailer_plate = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    driver_first_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    driver_last_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    driver_tckn = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: true),
                    carrier_vkn = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: true),
                    carrier_title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    sent_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    gib_status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    gib_message = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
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
                    table.PrimaryKey("pk_despatch_advices", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_despatch_advice_lines_despatch_advice_id_sequence",
                table: "despatch_advice_lines",
                columns: new[] { "despatch_advice_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_despatch_advices_company_id",
                table: "despatch_advices",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_despatch_advices_company_id_number",
                table: "despatch_advices",
                columns: new[] { "company_id", "number" },
                unique: true,
                filter: "deleted IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_despatch_advices_company_id_public_id",
                table: "despatch_advices",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_despatch_advices_company_id_status",
                table: "despatch_advices",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_despatch_advices_ettn",
                table: "despatch_advices",
                column: "ettn",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_despatch_advices_order_id",
                table: "despatch_advices",
                column: "order_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "despatch_advice_lines");

            migrationBuilder.DropTable(
                name: "despatch_advices");

            migrationBuilder.DropColumn(
                name: "national_id",
                table: "drivers");
        }
    }
}
