using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddPayroll : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "payroll_parameter_sets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    minimum_wage_gross = table.Column<long>(type: "bigint", nullable: false),
                    sgk_employee_rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    unemployment_employee_rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    sgk_employer_rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    unemployment_employer_rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    stamp_duty_rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    sgk_ceiling_multiplier = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    apply_minimum_wage_exemption = table.Column<bool>(type: "boolean", nullable: false),
                    is_verified = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payroll_parameter_sets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "payroll_tax_brackets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    upper_limit = table.Column<long>(type: "bigint", nullable: true),
                    rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payroll_tax_brackets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "payslips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    gross = table.Column<long>(type: "bigint", nullable: false),
                    sgk_employee = table.Column<long>(type: "bigint", nullable: false),
                    unemployment_employee = table.Column<long>(type: "bigint", nullable: false),
                    income_tax = table.Column<long>(type: "bigint", nullable: false),
                    stamp_duty = table.Column<long>(type: "bigint", nullable: false),
                    income_tax_exemption = table.Column<long>(type: "bigint", nullable: false),
                    stamp_duty_exemption = table.Column<long>(type: "bigint", nullable: false),
                    net_pay = table.Column<long>(type: "bigint", nullable: false),
                    sgk_employer = table.Column<long>(type: "bigint", nullable: false),
                    unemployment_employer = table.Column<long>(type: "bigint", nullable: false),
                    cumulative_tax_base = table.Column<long>(type: "bigint", nullable: false),
                    posted = table.Column<bool>(type: "boolean", nullable: false),
                    paid_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payslips", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payroll_parameter_sets_company_id_year",
                table: "payroll_parameter_sets",
                columns: new[] { "company_id", "year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payroll_tax_brackets_company_id_year_sequence",
                table: "payroll_tax_brackets",
                columns: new[] { "company_id", "year", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payslips_company_id_year_month",
                table: "payslips",
                columns: new[] { "company_id", "year", "month" });

            migrationBuilder.CreateIndex(
                name: "ix_payslips_employee_id_year_month",
                table: "payslips",
                columns: new[] { "employee_id", "year", "month" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payroll_parameter_sets");

            migrationBuilder.DropTable(
                name: "payroll_tax_brackets");

            migrationBuilder.DropTable(
                name: "payslips");
        }
    }
}
