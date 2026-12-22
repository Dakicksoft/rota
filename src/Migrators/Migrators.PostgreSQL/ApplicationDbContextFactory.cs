using System.Security.Claims;
using Rota.Application.Common.Services;
using Rota.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Rota.Migrators.PostgreSQL;

/// <summary>
/// Design-time factory: <c>dotnet ef migrations add ...</c> çalıştırılırken
/// <see cref="ApplicationDbContext"/>'i (uygulama host'unu ayağa kaldırmadan) kurar. Migration
/// üretimi için bağlantı dizesi yalnızca sağlayıcının/şemanın belirlenmesinde kullanılır; canlı
/// veritabanı gerekmez (yalnızca <c>database update</c> gerçek bağlantı ister).
/// </summary>
public sealed class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    private const string DesignTimeConnectionString =
        "Server=127.0.0.1;Database=rota_db;User Id=postgres;Password=postgres;Port=5432";

    public ApplicationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(DesignTimeConnectionString, o =>
            {
                o.MigrationsAssembly("Rota.Migrators.PostgreSQL");
                o.UseNetTopologySuite();
            })
            .UseSnakeCaseNamingConvention()
            .Options;

        return new ApplicationDbContext(options, DesignTimeCurrentUser.Instance);
    }

    /// <summary>Design-time'da kimlik/tenant yoktur; her şey null döner.</summary>
    private sealed class DesignTimeCurrentUser : ICurrentUserAccessor
    {
        public static readonly DesignTimeCurrentUser Instance = new();
        public ClaimsPrincipal? User => null;
        public Guid? UserId => null;
        public Guid? CompanyId => null;
    }
}
