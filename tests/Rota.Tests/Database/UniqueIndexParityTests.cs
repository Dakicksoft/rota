using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Rota.Tests.Database;

/// <summary>
/// Modeldeki her tekil indeks veritabanında gerçekten var mı?
///
/// <para><b>Neden tek tek değil süpürerek:</b> 121 tekil kısıt var; her biri için ayrı
/// çift-kayıt testi yazmak ne sürdürülebilir ne de kapsayıcı — yeni eklenen 122'nci kısıt
/// yine test dışı kalırdı. Buradaki iki test kısıtların <b>tamamını</b> ve yarın
/// eklenecekleri de kapsar: biri modeldeki her tekil indeksin veritabanında karşılığı
/// olduğunu, diğeri veritabanındakinin gerçekten tekil olduğunu doğrular.</para>
///
/// <para>Yakaladığı asıl hata sınıfı: yapılandırmada <c>IsUnique()</c> yazıp göç
/// üretmeyi unutmak. Kod kısıtın varlığına güvenir, veritabanı uygulamaz.</para>
/// </summary>
[TestFixture]
public sealed class UniqueIndexParityTests : DatabaseTestBase
{
    [Test]
    public async Task Modeldeki_her_tekil_indeks_veritabaninda_var()
    {
        await using var db = NewContext();

        var expected = ModelUniqueIndexes(db);
        var actual = await DatabaseUniqueIndexesAsync();

        var missing = expected.Except(actual).OrderBy(n => n).ToList();

        Assert.That(missing, Is.Empty,
            $"Modelde tekil, veritabanında yok: {string.Join(", ", missing)}. "
            + "IsUnique() yazılmış ama göç üretilmemiş olabilir.");
    }

    [Test]
    public async Task Tekil_kisit_sayisi_beklenen_buyuklukte()
    {
        await using var db = NewContext();

        // Alt sınır bir regresyon bekçisi: bir yapılandırma sessizce silinirse ya da
        // IsUnique() düşerse sayı geriler ve bu test düşer. Üst sınır yok — kısıt
        // eklemek serbest.
        Assert.That(ModelUniqueIndexes(db), Has.Count.GreaterThanOrEqualTo(121));
    }

    [Test]
    public async Task Veritabanindaki_tekil_indeksler_gercekten_tekil()
    {
        await using var db = NewContext();

        var expected = ModelUniqueIndexes(db);

        // pg_index.indisunique zaten süzülüyor; buradaki soru şu: modelde tekil olan bir
        // indeks veritabanında tekil olmayan bir indeks olarak mı yaratılmış? O durumda
        // isim listede olur ama tekil listesinde olmaz.
        var uniqueInDb = await DatabaseUniqueIndexesAsync();
        var allInDb = await DatabaseAllIndexesAsync();

        var degraded = expected.Intersect(allInDb).Except(uniqueInDb).OrderBy(n => n).ToList();

        Assert.That(degraded, Is.Empty,
            $"Veritabanında var ama tekil değil: {string.Join(", ", degraded)}.");
    }

    private static List<string> ModelUniqueIndexes(DbContext db) =>
        db.Model.GetEntityTypes()
            .SelectMany(t => t.GetIndexes())
            .Where(i => i.IsUnique)
            .Select(i => i.GetDatabaseName())
            .OfType<string>()
            .Distinct()
            .OrderBy(n => n)
            .ToList();

    // Şema süzgeci yok: Identity tabloları 'identity' şemasında duruyor, sadece 'public'
    // sorgulansa UserNameIndex/RoleNameIndex eksik görünürdü.
    private static Task<HashSet<string>> DatabaseUniqueIndexesAsync() => QueryIndexNamesAsync(
        """
        SELECT c.relname
        FROM pg_index i
        JOIN pg_class c ON c.oid = i.indexrelid
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname NOT IN ('pg_catalog', 'information_schema') AND i.indisunique
        """);

    private static Task<HashSet<string>> DatabaseAllIndexesAsync() => QueryIndexNamesAsync(
        "SELECT indexname FROM pg_indexes WHERE schemaname NOT IN ('pg_catalog', 'information_schema')");

    private static async Task<HashSet<string>> QueryIndexNamesAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(PostgresFixture.ConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var names = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));

        return names;
    }
}
