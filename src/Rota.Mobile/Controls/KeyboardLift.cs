namespace Rota.Mobile.Controls;

/// <summary>
/// Klavye açıkken dikeyde ortalanmış bir formu ekranın üstüne taşır.
///
/// <para>Giriş ve parola ekranları "*,Auto,*" satırlarıyla ortalanıyor. Form ekrandan kısa
/// olduğu için kaydırma yardımcı olmuyordu: klavye açılınca gönder düğmesi klavyenin
/// altında kalıyor, sürücü formu nasıl göndereceğini tahmin etmek zorunda kalıyordu.</para>
/// </summary>
public static class KeyboardLift
{
    /// <summary>
    /// Alanlardan biri odaklanınca formun üst boşluğunu kaldırır, hiçbiri odakta
    /// kalmayınca geri getirir.
    /// </summary>
    public static void Attach(Grid form, params Entry[] entries)
    {
        var raised = false;

        void SetRaised(bool value)
        {
            if (raised == value) return;
            raised = value;

            // Satır yüksekliğini yerinde değiştirmek ızgarayı yeniden yerleştirmiyor;
            // koleksiyon bütünüyle değişince yerleşim tazeleniyor.
            form.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(value ? new GridLength(0) : GridLength.Star),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star));
        }

        foreach (var entry in entries)
        {

            entry.Focused += (_, _) => SetRaised(true);
            entry.Unfocused += async (_, _) =>
            {
                // Bir alandan ötekine geçerken önce kayıp sonra kazanç geliyor; arada form
                // inip kalkarsa ekran zıplar. Kısa bekleyip hâlâ hiçbir alan odakta değilse indir.
                await Task.Delay(120);
                if (!entries.Any(e => e.IsFocused)) SetRaised(false);
            };
        }
    }

    /// <summary>
    /// Form gönderilirken klavyeyi kapatır. Sunucudan dönen hata bandı formu aşağı itiyor;
    /// klavye açık kalsaydı gönder düğmesi yine klavyenin altına düşer, sürücü hatayı
    /// okuyup tekrar denemek için düğmeyi bulamazdı.
    /// </summary>
    public static void Dismiss(params Entry[] entries)
    {
        foreach (var entry in entries)
            if (entry.IsFocused) entry.Unfocus();
    }
}
