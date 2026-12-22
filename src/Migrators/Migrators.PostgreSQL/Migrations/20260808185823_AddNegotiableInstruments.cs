using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddNegotiableInstruments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "negotiable_instruments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    direction = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    serial_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    issue_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    drawer_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    drawer_tax_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    bank_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    bank_branch = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    party_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    endorsed_to_vendor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    collection_bank = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    status_changed_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    collected_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    bounced_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    bounce_reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_negotiable_instruments", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_negotiable_instruments_company_id_direction_serial_number",
                table: "negotiable_instruments",
                columns: new[] { "company_id", "direction", "serial_number" },
                unique: true,
                filter: "deleted IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_negotiable_instruments_company_id_party_id",
                table: "negotiable_instruments",
                columns: new[] { "company_id", "party_id" });

            migrationBuilder.CreateIndex(
                name: "ix_negotiable_instruments_company_id_public_id",
                table: "negotiable_instruments",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_negotiable_instruments_company_id_status_due_date",
                table: "negotiable_instruments",
                columns: new[] { "company_id", "status", "due_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "negotiable_instruments");
        }
    }
}
