using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddManifestStopTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "stop_type",
                table: "manifest_stops",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                // Mevcut duraklar teslim durağıdır — alım durakları bu değişiklikle geldi.
                defaultValue: "dropoff");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "stop_type",
                table: "manifest_stops");
        }
    }
}
