namespace Rota.Application.Common.Interfaces;

/// <summary>
/// Depo seçici.
///
/// <para><b>Neden gerekli:</b> <c>StoredFile.Disk</c> her dosyanın hangi arka uca
/// yazıldığını zaten kaydediyordu ama kimse okumuyordu; indirme her zaman <i>aktif</i>
/// depodan okuyordu. Varsayılan disk değiştiği anda (yerel diskten veritabanına geçiş)
/// eski dosyaların tamamı 404 vermeye başlıyordu — meta veri duruyor, içerik
/// bulunamıyor.</para>
///
/// <para>Yeni yükleme <see cref="Default"/> deposuna gider; okuma ve silme ise dosyanın
/// kendi diskinden yapılır. Böylece arka uç değişimi geçmişi geçersiz kılmaz.</para>
/// </summary>
public interface IFileStorageRegistry
{
    /// <summary>Yeni yüklemelerin gideceği depo (<c>FileStorage:Disk</c>).</summary>
    IFileStorage Default { get; }

    /// <summary>
    /// Verilen disk adındaki içeriği okuyabilen depo. Bilinmeyen ad geldiğinde
    /// <see cref="Default"/> döner — kayıt bozuksa bile indirme denenmiş olur.
    /// </summary>
    IFileStorage For(string disk);
}
