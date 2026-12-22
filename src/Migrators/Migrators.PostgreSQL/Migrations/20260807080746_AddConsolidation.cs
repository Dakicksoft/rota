using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddConsolidation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "allocation_basis",
                table: "manifests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "linehaul_cost",
                table: "manifests",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "mode",
                table: "manifests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "order_count",
                table: "manifests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<double>(
                name: "total_chargeable_weight_kg",
                table: "manifests",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "total_volume_m3",
                table: "manifests",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "total_weight_kg",
                table: "manifests",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.CreateTable(
                name: "manifest_orders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    manifest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    weight_kg = table.Column<double>(type: "double precision", precision: 18, scale: 3, nullable: false),
                    volume_m3 = table.Column<double>(type: "double precision", precision: 18, scale: 4, nullable: false),
                    desi = table.Column<double>(type: "double precision", precision: 18, scale: 3, nullable: false),
                    chargeable_weight_kg = table.Column<double>(type: "double precision", precision: 18, scale: 3, nullable: false),
                    stop_count = table.Column<int>(type: "integer", nullable: false),
                    cost_share = table.Column<long>(type: "bigint", nullable: false),
                    share_percent = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    created = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_modified = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_manifest_orders", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_manifest_orders_manifest_id_order_id",
                table: "manifest_orders",
                columns: new[] { "manifest_id", "order_id" },
                unique: true,
                filter: "deleted IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_manifest_orders_order_id",
                table: "manifest_orders",
                column: "order_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "manifest_orders");

            migrationBuilder.DropColumn(
                name: "allocation_basis",
                table: "manifests");

            migrationBuilder.DropColumn(
                name: "linehaul_cost",
                table: "manifests");

            migrationBuilder.DropColumn(
                name: "mode",
                table: "manifests");

            migrationBuilder.DropColumn(
                name: "order_count",
                table: "manifests");

            migrationBuilder.DropColumn(
                name: "total_chargeable_weight_kg",
                table: "manifests");

            migrationBuilder.DropColumn(
                name: "total_volume_m3",
                table: "manifests");

            migrationBuilder.DropColumn(
                name: "total_weight_kg",
                table: "manifests");
        }
    }
}
