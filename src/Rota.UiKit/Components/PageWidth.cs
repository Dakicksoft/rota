namespace Rota.UiKit.Components;

/// <summary>
/// Sayfa içeriğinin genişliği.
///
/// <para>MudBlazor'ın <c>MaxWidth</c> değerleri yerine adlandırılmış üç seçenek: ekranın
/// ne kadar geniş olacağı bir tasarım kararı, ölçü değil. "Large mi ExtraLarge mı" sorusu
/// her sayfada yeniden tartışılınca 60 sayfa Large, 3 sayfa ExtraLarge, 2 sayfa Medium
/// seçmişti.</para>
/// </summary>
public enum PageWidth
{
    /// <summary>Liste, tablo ve form ekranlarının tamamı. Okunabilir satır uzunluğu.</summary>
    Standard = 0,

    /// <summary>Tek sütunlu kısa formlar ve onay adımları.</summary>
    Narrow = 1,

    /// <summary>Harita, yük planı, dispatch panosu — çalışma alanı ne kadar genişse o kadar iyi.</summary>
    Wide = 2,
}
