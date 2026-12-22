namespace Rota.Domain.Common;

/// <summary>
/// İyimser kilit taşıyan varlık.
///
/// <para><b>Neden gerekli:</b> oku–değiştir–yaz deseninde iki eşzamanlı istek aynı satırı
/// okur, ikisi de kendi hesabını yapar ve ikincisi birincinin sonucunu <b>sessizce</b>
/// ezer. Para ve stok tutan alanlarda bu, kimsenin fark etmediği bir sapma üretir:
/// bakiye defterden ayrılır, depo eksiye düşer, avans limiti aşılır. Hata mesajı
/// yoktur; aylar sonra mutabakatta ortaya çıkar.</para>
///
/// <para><see cref="Version"/> eşzamanlılık jetonudur: her güncellemede artar ve
/// <c>UPDATE ... WHERE version = ?</c> ile yazılır. Satır arada değiştiyse hiçbir satır
/// etkilenmez, EF <c>DbUpdateConcurrencyException</c> fırlatır ve API 409 döner.
/// Sessiz bozulmayı gürültülü hataya çevirmek bilinçli bir tercih: çakışan işlem
/// tekrar denenebilir, sapmış bakiye geri getirilemez.</para>
///
/// <para>Sürüm alanını <b>uygulama kodu elle artırmaz</b>; kaydetme sırasında
/// interceptor artırır, böylece hiçbir yol atlanmaz.</para>
/// </summary>
public interface IVersioned
{
    /// <summary>Satır sürümü — her güncellemede bir artar.</summary>
    int Version { get; set; }
}
