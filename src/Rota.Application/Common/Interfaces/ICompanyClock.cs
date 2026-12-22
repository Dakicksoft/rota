namespace Rota.Application.Common.Interfaces;

/// <summary>
/// Şirketin saatiyle gösterim.
///
/// <para><b>Neden gerekli:</b> veritabanındaki her <c>DateTime</c> UTC. Kullanıcıya
/// gösterirken bunu yerelleştirmek gerekiyor ve bu iş uzun süre <c>.ToLocalTime()</c>
/// ile yapılıyordu — yani <b>sunucunun</b> saat dilimine göre. Sunucu konteynerinde
/// <c>TZ</c> ayarlı olmadığı için orada yerel saat UTC'ye eşit; sonuç olarak geliştiricinin
/// makinesinde doğru görünen PDF, üretimde üç saat geride basılıyordu.</para>
///
/// <para>Doğru kaynak sunucu değil şirket: çok kiracılı bir üründe iki şirket farklı
/// dilimlerde olabilir ve belge, üretildiği makinenin değil ait olduğu şirketin saatini
/// göstermeli.</para>
///
/// <para>Yalnızca <b>an</b> (instant) taşıyan alanlar için. Takvim tarihleri
/// (<c>DateOnly</c>: vade, iktisap tarihi) saat dilimi taşımaz ve çevrilmemeli —
/// çevirmek onları bir gün kaydırabilir.</para>
/// </summary>
public interface ICompanyClock
{
    /// <summary>
    /// Aktif şirketin saat dilimi. Oturum yoksa (arka plan işleri), şirkette tanımlı
    /// değilse ya da tanınmayan bir kimlikse <c>Europe/Istanbul</c>.
    /// </summary>
    TimeZoneInfo TimeZone { get; }

    /// <summary>
    /// UTC anı şirketin saatine çevirir.
    ///
    /// <para><c>Kind=Unspecified</c> gelen değerler UTC sayılır: veritabanından okunan
    /// her tarih öyle geliyor ve içindeki değer gerçekten UTC.</para>
    /// </summary>
    DateTime ToCompanyTime(DateTime utc);

    /// <summary>Şirket saatine çevirip biçimler. Null giriş için null döner.</summary>
    string? Format(DateTime? utc, string format);
}
