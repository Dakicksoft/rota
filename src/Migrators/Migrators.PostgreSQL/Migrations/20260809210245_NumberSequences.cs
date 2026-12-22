using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class NumberSequences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "number_sequences",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    last_value = table.Column<long>(type: "bigint", nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_number_sequences", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_journals_company_id_number",
                table: "ledger_journals",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_number_sequences_company_id_kind_year",
                table: "number_sequences",
                columns: new[] { "company_id", "kind", "year" },
                unique: true);

            // Mevcut belgelerin numaraları devralınır. Sayaç sıfırdan başlasaydı bir
            // sonraki fiş YEV-00001'i yeniden üretir ve az önce eklenen tekil kısıta
            // takılırdı — ya da kısıt olmayan tablolarda sessizce mükerrer numara doğardı.
            migrationBuilder.Sql("""
                INSERT INTO number_sequences (id, company_id, version, kind, year, last_value, created)
                SELECT uuidv7(), company_id, 0, kind, year, MAX(sequence), now() AT TIME ZONE 'utc'
                FROM (
                    SELECT company_id, 'journal' AS kind, 0 AS year,
                           (substring(number from '^YEV-(\d+)$'))::bigint AS sequence
                    FROM ledger_journals WHERE number ~ '^YEV-\d+$'

                    UNION ALL
                    SELECT company_id, 'invoice', (substring(number from '^RTA(\d{4})'))::int,
                           (substring(number from '^RTA\d{4}(\d+)$'))::bigint
                    FROM ledger_invoices WHERE number ~ '^RTA\d{4}\d+$'

                    UNION ALL
                    SELECT company_id, 'fixed-asset', (substring(number from '^SK-(\d{4})-'))::int,
                           (substring(number from '^SK-\d{4}-(\d+)$'))::bigint
                    FROM fixed_assets WHERE number ~ '^SK-\d{4}-\d+$'

                    UNION ALL
                    SELECT company_id, 'carrier-settlement', (substring(number from '^HAK(\d{4})'))::int,
                           (substring(number from '^HAK\d{4}(\d+)$'))::bigint
                    FROM carrier_settlements WHERE number ~ '^HAK\d{4}\d+$'

                    UNION ALL
                    SELECT company_id, 'cash-advance', (substring(number from '^AVN-(\d{4})-'))::int,
                           (substring(number from '^AVN-\d{4}-(\d+)$'))::bigint
                    FROM cash_advances WHERE number ~ '^AVN-\d{4}-\d+$'

                    UNION ALL
                    SELECT company_id, 'expense-claim', (substring(number from '^MSR-(\d{4})-'))::int,
                           (substring(number from '^MSR-\d{4}-(\d+)$'))::bigint
                    FROM expense_claims WHERE number ~ '^MSR-\d{4}-\d+$'

                    UNION ALL
                    SELECT company_id, 'despatch-advice', (substring(number from '^RTI(\d{4})'))::int,
                           (substring(number from '^RTI\d{4}(\d+)$'))::bigint
                    FROM despatch_advices WHERE number ~ '^RTI\d{4}\d+$'

                    UNION ALL
                    SELECT company_id, 'contract', (substring(number from '^SZL-(\d{4})-'))::int,
                           (substring(number from '^SZL-\d{4}-(\d+)$'))::bigint
                    FROM contracts WHERE number ~ '^SZL-\d{4}-\d+$'

                    UNION ALL
                    SELECT company_id, 'employee', 0,
                           (substring(number from '^PRS-(\d+)$'))::bigint
                    FROM employees WHERE number ~ '^PRS-\d+$'

                    UNION ALL
                    SELECT company_id, 'purchase-order', (substring(number from '^SAS-(\d{4})-'))::int,
                           (substring(number from '^SAS-\d{4}-(\d+)$'))::bigint
                    FROM purchase_orders WHERE number ~ '^SAS-\d{4}-\d+$'

                    UNION ALL
                    SELECT company_id, 'goods-receipt', (substring(number from '^MK-(\d{4})-'))::int,
                           (substring(number from '^MK-\d{4}-(\d+)$'))::bigint
                    FROM goods_receipts WHERE number ~ '^MK-\d{4}-\d+$'
                ) AS existing
                GROUP BY company_id, kind, year
                ON CONFLICT (company_id, kind, year) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "number_sequences");

            migrationBuilder.DropIndex(
                name: "ix_ledger_journals_company_id_number",
                table: "ledger_journals");
        }
    }
}
