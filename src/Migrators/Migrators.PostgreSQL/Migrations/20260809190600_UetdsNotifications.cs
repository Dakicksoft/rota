using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class UetdsNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "uetds_notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    manifest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    sefer_referans_no = table.Column<long>(type: "bigint", nullable: true),
                    takip_no = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    payload = table.Column<string>(type: "jsonb", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    validation_errors = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    sent_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    confirmed_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    cancelled_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    departure_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    plate_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    trailer_plate = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    driver_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    load_count = table.Column<int>(type: "integer", nullable: false),
                    total_weight_kg = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_uetds_notifications", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_uetds_notifications_company_id_status",
                table: "uetds_notifications",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_uetds_notifications_manifest_id",
                table: "uetds_notifications",
                column: "manifest_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_uetds_notifications_status_next_attempt_at",
                table: "uetds_notifications",
                columns: new[] { "status", "next_attempt_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "uetds_notifications");
        }
    }
}
