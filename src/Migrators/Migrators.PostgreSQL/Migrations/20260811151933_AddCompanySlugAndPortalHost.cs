using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rota.Migrators.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanySlugAndPortalHost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "portal_host",
                table: "companies",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "slug",
                table: "companies",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            // Mevcut şirketlerin kısa adı unvandan üretiliyor. Boş dize bırakmak, birden
            // çok şirketi olan bir kurulumda tekil indeksin göç sırasında düşmesi demekti.
            //
            // Türkçe harfler çevriliyor (şığüöç → sigüoc); alfanümerik olmayan her şey
            // tireye dönüşüyor, ardışık tireler sadeleşiyor. Sonuna public_id'nin son altı
            // hanesi ekleniyor: iki şirketin unvanı aynı olabilir, kısa ad olamaz.
            migrationBuilder.Sql("""
                UPDATE companies
                SET slug = left(
                        trim(BOTH '-' FROM regexp_replace(
                            translate(lower(name), 'şığüöçâîû', 'siguocaiu'),
                            '[^a-z0-9]+', '-', 'g')),
                        40)
                    || '-' || right(public_id, 6)
                WHERE slug IS NULL OR slug = '';
                """);

            // Unvanı tamamen simgelerden oluşan bir kayıt varsa yukarıdaki ifade boş
            // bırakır; son çare olarak public_id kullanılıyor.
            migrationBuilder.Sql("""
                UPDATE companies
                SET slug = public_id
                WHERE slug IS NULL OR slug = '' OR slug = '-';
                """);

            migrationBuilder.CreateIndex(
                name: "ix_companies_portal_host",
                table: "companies",
                column: "portal_host",
                unique: true,
                filter: "portal_host IS NOT NULL AND deleted IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_companies_slug",
                table: "companies",
                column: "slug",
                unique: true,
                filter: "deleted IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_companies_portal_host",
                table: "companies");

            migrationBuilder.DropIndex(
                name: "ix_companies_slug",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "portal_host",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "slug",
                table: "companies");
        }
    }
}
