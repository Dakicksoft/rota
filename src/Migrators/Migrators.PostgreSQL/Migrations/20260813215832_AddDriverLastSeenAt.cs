using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddDriverLastSeenAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_drivers_company_id_status_online",
                table: "drivers");

            migrationBuilder.AddColumn<DateTime>(
                name: "last_seen_at",
                table: "drivers",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_drivers_company_id_status_last_seen_at",
                table: "drivers",
                columns: new[] { "company_id", "status", "last_seen_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_drivers_company_id_status_last_seen_at",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "last_seen_at",
                table: "drivers");

            migrationBuilder.CreateIndex(
                name: "ix_drivers_company_id_status_online",
                table: "drivers",
                columns: new[] { "company_id", "status", "online" });
        }
    }
}
