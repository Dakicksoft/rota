using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rota.Infrastructure;

namespace Rota.Tests.Persistence;

/// <summary>Veri kaynağının uygulama ömrü boyunca tek olduğunu ve kapanışta bırakıldığını sınar.</summary>
[TestFixture]
public sealed class DataSourceLifetimeTests
{
    [Test]
    public async Task Data_source_is_shared_across_scopes_and_disposed_with_the_provider()
    {
        // Sunucuya bağlanılmıyor; kapalı port, bırakılmış kaynağın hatasını ağ hatasından ayırır.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseSettings:DBProvider"] = "postgresql",
                ["DatabaseSettings:ConnectionString"] = "Host=127.0.0.1;Port=1;Database=x;Username=x",
            })
            .Build();

        var provider = new ServiceCollection()
            .AddLogging()
            .AddInfrastructure(configuration)
            .BuildServiceProvider();

        NpgsqlDataSource first, second;
        await using (var scope = provider.CreateAsyncScope())
            first = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        await using (var scope = provider.CreateAsyncScope())
            second = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();

        Assert.That(second, Is.SameAs(first));

        await provider.DisposeAsync();

        Assert.That(async () => await first.OpenConnectionAsync(), Throws.InstanceOf<ObjectDisposedException>());
    }
}
