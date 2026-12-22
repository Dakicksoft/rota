using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Persistence;

namespace Rota.Tests.Api;

/// <summary>
/// Uygulamanın tek bağlantı havuzu kullandığını gerçek DI kurulumu üzerinden sınar.
///
/// <para>Kapsam başına yeni <c>NpgsqlDataSource</c> kurulduğunda her istek kendi havuzunu
/// açıyor, boşta kalan bağlantılar birikip sunucuyu <c>53300: too many clients</c> ile
/// düşürüyordu. Veritabanı katmanının testleri kendi seçeneklerini kurduğu için bunu
/// göremez; ölçüm uygulamanın kendi kapsamlarıyla yapılmalı.</para>
/// </summary>
[TestFixture]
public sealed class DatabaseConnectionPoolTests : ApiTestBase
{
    private const int ScopeCount = 20;

    /// <summary>
    /// Arka plan servislerinin aynı anda açabileceği birkaç bağlantıya pay bırakır;
    /// kapsam başına havuz hatasında artış <see cref="ScopeCount"/> kadar olur.
    /// </summary>
    private const int AllowedGrowth = 5;

    [Test]
    public async Task Sequential_scopes_do_not_accumulate_connections()
    {
        await AssertNoAccumulationAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            await db.Companies.AsNoTracking().AnyAsync();
        });
    }

    /// <summary>İstek işleyicilerinin kullandığı yol: bağlam <c>BlazorContextFactory</c>'den gelir.</summary>
    [Test]
    public async Task Sequential_scopes_using_the_context_factory_do_not_accumulate_connections()
    {
        await AssertNoAccumulationAsync(async services =>
        {
            var db = services.GetRequiredService<IApplicationDbContext>();
            await db.Companies.AsNoTracking().AnyAsync();
        });
    }

    private static async Task AssertNoAccumulationAsync(Func<IServiceProvider, Task> query)
    {
        var before = await CountConnectionsAsync();

        for (var i = 0; i < ScopeCount; i++)
        {
            await using var scope = ApiFixture.Factory.Services.CreateAsyncScope();
            await query(scope.ServiceProvider);
        }

        var after = await CountConnectionsAsync();

        Assert.That(after - before, Is.LessThanOrEqualTo(AllowedGrowth),
            $"{ScopeCount} ardışık kapsam sonrası bağlantı sayısı {before} → {after}.");
    }

    private static async Task<int> CountConnectionsAsync()
    {
        var count = 0;
        await WithDbAsync(async db => count = await db.Database
            .SqlQueryRaw<int>("""
                SELECT count(*)::int AS "Value" FROM pg_stat_activity
                WHERE datname = current_database() AND backend_type = 'client backend'
                """)
            .SingleAsync());

        return count;
    }
}
