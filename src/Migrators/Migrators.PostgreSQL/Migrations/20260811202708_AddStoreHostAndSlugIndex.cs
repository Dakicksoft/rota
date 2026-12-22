using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddStoreHostAndSlugIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "host",
                table: "stores",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_stores_host",
                table: "stores",
                column: "host",
                unique: true,
                filter: "host IS NOT NULL AND deleted IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_stores_slug",
                table: "stores",
                column: "slug",
                unique: true,
                filter: "deleted IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stores_host",
                table: "stores");

            migrationBuilder.DropIndex(
                name: "ix_stores_slug",
                table: "stores");

            migrationBuilder.DropColumn(
                name: "host",
                table: "stores");
        }
    }
}
