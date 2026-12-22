namespace Rota.Application.Common.Interfaces;

/// <summary>
/// Belge numarası üretimi.
///
/// <para><b>Neden servis:</b> numaralar <c>Count + 1</c> ile üretildiğinde iki eşzamanlı
/// belge aynı numarayı alır ve silinen belgenin numarası yeniden kullanılır. İkisi de
/// sessiz hatadır: mükerrer yevmiye numarası ancak denetimde ortaya çıkar.</para>
///
/// <para>Sayaç ayrı bir tabloda tutulur, iyimser kilitle korunur ve <b>hiç geri
/// gitmez</b>. Numara atlaması kabul edilebilir (iptal edilen belge numarasını
/// götürür); numara tekrarı kabul edilemez.</para>
/// </summary>
public interface INumberSequenceService
{
    /// <summary>
    /// Sıradaki sıra numarasını üretir. Kaydı <b>hemen kalıcılaştırır</b>: numara,
    /// belgeyi oluşturan işlem geri alınsa bile tüketilmiş sayılır — aksi hâlde
    /// başarısız bir denemenin ardından aynı numara ikinci belgeye verilirdi.
    /// </summary>
    /// <param name="kind"><see cref="Rota.Domain.Entities.NumberSequenceKinds"/> değeri.</param>
    /// <param name="year">Yıl bazlı sayaç için yıl; yıldan bağımsız sayaçta 0.</param>
    Task<long> NextAsync(string kind, int year = 0, CancellationToken ct = default);

    /// <summary>
    /// Sayacı mevcut belgelerden devralır — sayacı asla geriye almaz. Sayaç tablosu
    /// yokken kesilmiş belgelerin numaralarının tekrar üretilmemesi için kullanılır.
    /// </summary>
    Task SeedAsync(string kind, int year, long lastValue, CancellationToken ct = default);
}
