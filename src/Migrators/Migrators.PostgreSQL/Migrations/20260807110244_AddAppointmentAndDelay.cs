using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddAppointmentAndDelay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "appointment_reference",
                table: "waypoints",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "appointment_type",
                table: "waypoints",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "dock_code",
                table: "waypoints",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "flex_minutes",
                table: "waypoints",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "waypoint_delays",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    waypoint_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    planned_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    actual_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    minutes_late = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    fault_party = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    is_fault_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    description = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    is_disputed = table.Column<bool>(type: "boolean", nullable: false),
                    determined_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_waypoint_delays", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_waypoint_delays_company_id_fault_party_determined_at",
                table: "waypoint_delays",
                columns: new[] { "company_id", "fault_party", "determined_at" });

            migrationBuilder.CreateIndex(
                name: "ix_waypoint_delays_company_id_public_id",
                table: "waypoint_delays",
                columns: new[] { "company_id", "public_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_waypoint_delays_order_id",
                table: "waypoint_delays",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_waypoint_delays_waypoint_id",
                table: "waypoint_delays",
                column: "waypoint_id",
                unique: true,
                filter: "deleted IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "waypoint_delays");

            migrationBuilder.DropColumn(
                name: "appointment_reference",
                table: "waypoints");

            migrationBuilder.DropColumn(
                name: "appointment_type",
                table: "waypoints");

            migrationBuilder.DropColumn(
                name: "dock_code",
                table: "waypoints");

            migrationBuilder.DropColumn(
                name: "flex_minutes",
                table: "waypoints");
        }
    }
}
