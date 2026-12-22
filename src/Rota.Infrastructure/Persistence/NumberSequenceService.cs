using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence;

/// <summary>
/// Sayaç tablosu üzerinden belge numarası üretir.
///
/// <para><b>Eşzamanlılık:</b> artırma tek bir SQL ifadesiyle, veritabanının kendi satır
/// kilidi altında yapılır. Oku–artır–yaz deseni burada yanlıştı: iyimser kilit her
/// çakışmada bir yeniden deneme gerektirir ve eşzamanlı istek sayısı deneme sayısını
/// aştığında ya numara tekrarlanır ya da belge hiç kesilemez. Gerçek PostgreSQL'e karşı
/// 24 eşzamanlı istekle ölçüldüğünde 24 numaradan yalnızca 4'ü farklı çıkıyordu.
/// <c>UPDATE … SET last_value = last_value + 1 … RETURNING</c> ise yarışsızdır: eşzamanlı
/// istekler satır kilidinde sıraya girer, hiçbiri kaybolmaz.</para>
///
/// <para><b>Neden ayrı bağlam:</b> numara, çağıranın işlem sınırından bağımsız olarak
/// kalıcılaştırılır. Belge oluşturma geri alınsa bile numara tüketilmiş kalır. Atlanan
/// numara zararsızdır; tekrarlanan numara mükerrer belge demektir.</para>
/// </summary>
public sealed class NumberSequenceService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    ICurrentUserAccessor currentUser) : INumberSequenceService
{
    /// <summary>
    /// Sayaç satırı yokken kaç kez oluşturma denenir. Yalnızca ilk belge için geçerli:
    /// iki istek aynı anda satırı yaratmaya kalkarsa tekil kısıt birini eler, elenen
    /// artırmaya döner.
    /// </summary>
    private const int MaxCreateAttempts = 5;

    public async Task<long> NextAsync(string kind, int year = 0, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);

        var normalized = kind.Trim().ToLowerInvariant();
        var companyId = currentUser.CompanyId ?? Guid.Empty;

        for (var attempt = 1; ; attempt++)
        {
            await using var db = await contextFactory.CreateDbContextAsync(ct);

            if (await IncrementAsync(db, companyId, normalized, year, ct) is { } value)
                return value;

            // Sayaç henüz yok. Oluşturup artırmaya dön; satırı başkası yaratmışsa tekil
            // kısıt burada patlar ve bir sonraki tur onun satırını artırır.
            try
            {
                var sequence = NumberSequence.Create(normalized, year);
                sequence.CompanyId = companyId;
                db.NumberSequences.Add(sequence);

                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (attempt < MaxCreateAttempts)
            {
                // Satırı başkası yarattı; sonraki tur onu artırır.
            }
        }
    }

    /// <summary>
    /// Sayacı bir artırır ve yeni değeri döndürür; satır yoksa <c>null</c>.
    /// Tek ifade, tek gidiş-geliş — okuma ile yazma arasında başka kimse araya giremez.
    /// </summary>
    private static async Task<long?> IncrementAsync(
        ApplicationDbContext db, Guid companyId, string kind, int year, CancellationToken ct)
    {
        var values = await db.Database.SqlQuery<long>(
            $"""
             UPDATE number_sequences
             SET last_value = last_value + 1, version = version + 1
             WHERE company_id = {companyId} AND kind = {kind} AND year = {year}
             RETURNING last_value AS "Value"
             """).ToListAsync(ct);

        return values.Count > 0 ? values[0] : null;
    }

    public async Task SeedAsync(string kind, int year, long lastValue, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);

        var normalized = kind.Trim().ToLowerInvariant();

        await using var db = await contextFactory.CreateDbContextAsync(ct);

        var sequence = await db.NumberSequences
            .FirstOrDefaultAsync(s => s.Kind == normalized && s.Year == year, ct);

        if (sequence is null)
        {
            sequence = NumberSequence.Create(normalized, year, lastValue);
            sequence.CompanyId = currentUser.CompanyId ?? Guid.Empty;
            db.NumberSequences.Add(sequence);
        }
        else
        {
            sequence.EnsureAtLeast(lastValue);
        }

        await db.SaveChangesAsync(ct);
    }
}
