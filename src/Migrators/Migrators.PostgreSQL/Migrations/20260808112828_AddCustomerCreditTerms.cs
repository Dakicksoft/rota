using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerCreditTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "billing_status",
                table: "contacts",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "credit_hold_reason",
                table: "contacts",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "credit_limit",
                table: "contacts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "credit_reviewed_at",
                table: "contacts",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "payment_term_days",
                table: "contacts",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_contacts_company_id_billing_status",
                table: "contacts",
                columns: new[] { "company_id", "billing_status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_contacts_company_id_billing_status",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "billing_status",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "credit_hold_reason",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "credit_limit",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "credit_reviewed_at",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "payment_term_days",
                table: "contacts");
        }
    }
}
