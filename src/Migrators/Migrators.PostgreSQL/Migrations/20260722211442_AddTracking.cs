using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "geofence_event_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: true),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    geofence_id = table.Column<Guid>(type: "uuid", nullable: false),
                    geofence_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    geofence_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    event_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    latitude = table.Column<double>(type: "double precision", nullable: false),
                    longitude = table.Column<double>(type: "double precision", nullable: false),
                    speed_kmh = table.Column<double>(type: "double precision", nullable: true),
                    dwell_duration_minutes = table.Column<int>(type: "integer", nullable: true),
                    occurred_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_geofence_event_logs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "positions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    destination_id = table.Column<Guid>(type: "uuid", nullable: true),
                    coordinates = table.Column<Point>(type: "geometry", nullable: false),
                    heading = table.Column<double>(type: "double precision", nullable: true),
                    bearing = table.Column<double>(type: "double precision", nullable: true),
                    speed = table.Column<double>(type: "double precision", nullable: true),
                    altitude = table.Column<double>(type: "double precision", nullable: true),
                    recorded_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_positions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "routes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    details = table.Column<string>(type: "jsonb", nullable: true),
                    total_distance = table.Column<double>(type: "double precision", nullable: true),
                    total_time = table.Column<double>(type: "double precision", nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_routes", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_geofence_event_logs_company_id",
                table: "geofence_event_logs",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_geofence_event_logs_driver_id",
                table: "geofence_event_logs",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_geofence_event_logs_geofence_id",
                table: "geofence_event_logs",
                column: "geofence_id");

            migrationBuilder.CreateIndex(
                name: "ix_geofence_event_logs_occurred_at",
                table: "geofence_event_logs",
                column: "occurred_at");

            migrationBuilder.CreateIndex(
                name: "ix_geofence_event_logs_vehicle_id",
                table: "geofence_event_logs",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_positions_order_id",
                table: "positions",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_positions_subject_type_subject_id_recorded_at",
                table: "positions",
                columns: new[] { "subject_type", "subject_id", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "ix_routes_company_id",
                table: "routes",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_routes_order_id",
                table: "routes",
                column: "order_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "geofence_event_logs");

            migrationBuilder.DropTable(
                name: "positions");

            migrationBuilder.DropTable(
                name: "routes");
        }
    }
}
