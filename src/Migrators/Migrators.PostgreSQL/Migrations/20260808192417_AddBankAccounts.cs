using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddBankAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bank_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    bank_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    branch = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    iban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true),
                    account_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    ledger_account_code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    balance = table.Column<long>(type: "bigint", nullable: false),
                    last_statement_date = table.Column<DateOnly>(type: "date", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_accounts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "bank_transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transaction_date = table.Column<DateOnly>(type: "date", nullable: false),
                    description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    reference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    balance_after = table.Column<long>(type: "bigint", nullable: true),
                    fingerprint = table.Column<string>(type: "character varying(700)", maxLength: 700, nullable: false),
                    match_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    matched_id = table.Column<Guid>(type: "uuid", nullable: true),
                    matched_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    match_note = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    matched_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_transactions", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bank_accounts_company_id_iban",
                table: "bank_accounts",
                columns: new[] { "company_id", "iban" },
                unique: true,
                filter: "iban IS NOT NULL AND deleted IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_bank_accounts_company_id_public_id",
                table: "bank_accounts",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_transactions_bank_account_id_fingerprint",
                table: "bank_transactions",
                columns: new[] { "bank_account_id", "fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_transactions_bank_account_id_transaction_date",
                table: "bank_transactions",
                columns: new[] { "bank_account_id", "transaction_date" });

            migrationBuilder.CreateIndex(
                name: "ix_bank_transactions_company_id_match_status",
                table: "bank_transactions",
                columns: new[] { "company_id", "match_status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bank_accounts");

            migrationBuilder.DropTable(
                name: "bank_transactions");
        }
    }
}
