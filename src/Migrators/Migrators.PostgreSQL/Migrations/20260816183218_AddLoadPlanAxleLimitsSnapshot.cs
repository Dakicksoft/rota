using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadPlanAxleLimitsSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "body_type",
                table: "load_plans",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_front_axle_load_kg",
                table: "load_plans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_rear_axle_load_kg",
                table: "load_plans",
                type: "integer",
                nullable: true);

            // Mevcut planlar aracın bugünkü sınırlarıyla doldurulur. Anlık görüntü mantığına
            // tam uymuyor (araç o günden beri değişmiş olabilir) ama alternatif, geçmiş her
            // planın ağırlık dağılımını "denetlenmedi" göstermesiydi; yaklaşık doğru olan
            // sınır, hiç sınır olmamasından iyidir.
            migrationBuilder.Sql("""
                UPDATE load_plans p
                SET max_front_axle_load_kg = v.max_front_axle_load_kg,
                    max_rear_axle_load_kg  = v.max_rear_axle_load_kg,
                    body_type              = v.body_type
                FROM vehicles v
                WHERE v.id = p.vehicle_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "body_type",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "max_front_axle_load_kg",
                table: "load_plans");

            migrationBuilder.DropColumn(
                name: "max_rear_axle_load_kg",
                table: "load_plans");
        }
    }
}
