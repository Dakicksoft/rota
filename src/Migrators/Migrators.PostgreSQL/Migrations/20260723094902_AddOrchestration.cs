using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddOrchestration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "max_tasks",
                table: "vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "skills",
                table: "vehicles",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_tasks",
                table: "drivers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "skills",
                table: "drivers",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "manifest_stops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    manifest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    place_id = table.Column<Guid>(type: "uuid", nullable: true),
                    waypoint_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    estimated_arrival = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    actual_arrival = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    distance_from_prev_meters = table.Column<double>(type: "double precision", nullable: true),
                    duration_from_prev_seconds = table.Column<double>(type: "double precision", nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_manifest_stops", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "manifests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    internal_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    scheduled_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    started_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    completed_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    total_distance_meters = table.Column<double>(type: "double precision", nullable: true),
                    total_duration_seconds = table.Column<double>(type: "double precision", nullable: true),
                    stop_count = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("pk_manifests", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_manifest_stops_manifest_id_sequence",
                table: "manifest_stops",
                columns: new[] { "manifest_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_manifest_stops_order_id",
                table: "manifest_stops",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_manifests_company_id_public_id",
                table: "manifests",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_manifests_company_id_status",
                table: "manifests",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_manifests_driver_id",
                table: "manifests",
                column: "driver_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "manifest_stops");

            migrationBuilder.DropTable(
                name: "manifests");

            migrationBuilder.DropColumn(
                name: "max_tasks",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "skills",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "max_tasks",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "skills",
                table: "drivers");
        }
    }
}
