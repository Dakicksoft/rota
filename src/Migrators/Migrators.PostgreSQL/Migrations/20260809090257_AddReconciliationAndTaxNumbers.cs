using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddReconciliationAndTaxNumbers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "tax_number",
                table: "vendors",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tax_office",
                table: "vendors",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tax_number",
                table: "contacts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tax_office",
                table: "contacts",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "reconciliation_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    party_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    party_tax_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    party_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    our_amount = table.Column<long>(type: "bigint", nullable: false),
                    their_amount = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sent_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    responded_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    expires_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    response_note = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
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
                    table.PrimaryKey("pk_reconciliation_requests", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_requests_company_id_kind_year_month_party_id",
                table: "reconciliation_requests",
                columns: new[] { "company_id", "kind", "year", "month", "party_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_requests_company_id_number",
                table: "reconciliation_requests",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_requests_token",
                table: "reconciliation_requests",
                column: "token",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reconciliation_requests");

            migrationBuilder.DropColumn(
                name: "tax_number",
                table: "vendors");

            migrationBuilder.DropColumn(
                name: "tax_office",
                table: "vendors");

            migrationBuilder.DropColumn(
                name: "tax_number",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "tax_office",
                table: "contacts");
        }
    }
}
