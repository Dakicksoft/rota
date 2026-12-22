using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditTrailCompanyScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "company_id",
                table: "audit_trails",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "ix_audit_trails_company_id_date_time",
                table: "audit_trails",
                columns: new[] { "company_id", "date_time" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_trails_company_id_table_name_date_time",
                table: "audit_trails",
                columns: new[] { "company_id", "table_name", "date_time" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_trails_company_id_user_id_date_time",
                table: "audit_trails",
                columns: new[] { "company_id", "user_id", "date_time" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_audit_trails_company_id_date_time",
                table: "audit_trails");

            migrationBuilder.DropIndex(
                name: "ix_audit_trails_company_id_table_name_date_time",
                table: "audit_trails");

            migrationBuilder.DropIndex(
                name: "ix_audit_trails_company_id_user_id_date_time",
                table: "audit_trails");

            migrationBuilder.DropColumn(
                name: "company_id",
                table: "audit_trails");
        }
    }
}
