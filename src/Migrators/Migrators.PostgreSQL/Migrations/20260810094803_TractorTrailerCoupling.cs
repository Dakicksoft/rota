using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class TractorTrailerCoupling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "unit_type",
                table: "vehicles",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "trailer_id",
                table: "manifests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "vehicle_couplings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tractor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trailer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attached_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    detached_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    manifest_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle_couplings", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_company_id_unit_type",
                table: "vehicles",
                columns: new[] { "company_id", "unit_type" });

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_couplings_manifest_id",
                table: "vehicle_couplings",
                column: "manifest_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_couplings_tractor_id_detached_at",
                table: "vehicle_couplings",
                columns: new[] { "tractor_id", "detached_at" });

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_couplings_trailer_id_detached_at",
                table: "vehicle_couplings",
                columns: new[] { "trailer_id", "detached_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "vehicle_couplings");

            migrationBuilder.DropIndex(
                name: "ix_vehicles_company_id_unit_type",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "unit_type",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "trailer_id",
                table: "manifests");
        }
    }
}
