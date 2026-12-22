using System.Collections.ObjectModel;
using Rota.Mobile.Controls;
using Rota.Mobile.Services;

namespace Rota.Mobile.Pages;

/// <summary>
/// Sürücünün operasyonla yazışması.
///
/// <para>Tek konuşma var, o yüzden liste ekranı yok. Konuşmanın kimliği hiç kullanılmıyor:
/// sunucu onu oturumdaki sürücüden buluyor.</para>
/// </summary>
public partial class ChatPage : ContentPage
{
    private readonly DriverApi _api;
    private readonly ObservableCollection<ChatMessage> _messages = [];

    private bool _loading;

    public ChatPage(DriverApi api)
    {
        InitializeComponent();

        _api = api;
        BindableLayout.SetItemsSource(MessageList, _messages);

        this.Constrain(Root, ContentColumn.Width);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;

        try
        {
            var chat = await _api.GetChatAsync();

            if (chat is null)
            {
                // Sebep birden çok olabilir (ağ yok, sunucu hatası, beklenmeyen cevap) ve
                // buradan ayırt edilemiyor; o yüzden sebep iddia edilmiyor. "Bağlantı yok"
                // yazıyordu ve sunucu cevap vermişken bile onu suçluyordu.
                //
                // Elde eski mesajlar varsa onlar duruyor: boş ekrana düşürmek, yazışmanın
                // silindiği izlenimi verirdi.
                if (_messages.Count == 0)
                    await DisplayAlertAsync("Mesajlar alınamadı", "Aşağı çekerek yeniden deneyin.", "Tamam");

                return;
            }

            _messages.Clear();
            foreach (var message in chat.Messages) _messages.Add(message);

            EmptyLabel.IsVisible = _messages.Count == 0;
            ClosedBar.IsVisible = chat.IsClosed;

            await ScrollToEndAsync();

            // Okundu işareti ekran açıldığında: rozet, sürücü mesajları gerçekten gördüğünde
            // sıfırlanmalı. Okunacak bir şey yoksa çağrı yapılmıyor.
            if (chat.Unread > 0) await _api.MarkChatReadAsync();
        }
        finally
        {
            _loading = false;
            Refresher.IsRefreshing = false;
        }
    }

    private async void OnRefreshing(object? sender, EventArgs e) => await LoadAsync();

    private void OnMessageTextChanged(object? sender, TextChangedEventArgs e) =>
        SendButton.IsEnabled = !string.IsNullOrWhiteSpace(e.NewTextValue);

    private async void OnSendClicked(object? sender, EventArgs e)
    {
        var body = MessageInput.Text?.Trim();
        if (string.IsNullOrWhiteSpace(body)) return;

        // Düğme kapatılıyor: yavaş bağlantıda ikinci dokunuş aynı mesajı iki kez gönderirdi.
        SendButton.IsEnabled = false;

        var result = await _api.SendMessageAsync(body);

        if (!result.Ok)
        {
            // Metin alanda bırakılıyor: gönderilemeyen bir mesajı sürücüye yeniden
            // yazdırmak, kapsama dışında en sık karşılaşılan hâli cezalandırmak olurdu.
            SendButton.IsEnabled = true;
            await DisplayAlertAsync("Gönderilemedi", result.Error ?? "Mesaj gönderilemedi.", "Tamam");
            return;
        }

        MessageInput.Text = string.Empty;
        await LoadAsync();
    }

    /// <summary>Son mesajı görünür kılar; sohbette beklenen yer en alt.</summary>
    private async Task ScrollToEndAsync()
    {
        // Yerleşim ölçülmeden kaydırma yapılamıyor; bir tur beklemek gerekiyor.
        await Task.Yield();

        try { await MessageScroll.ScrollToAsync(0, MessageScroll.ContentSize.Height, false); }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException)
        {
            // Sayfa kapanırken kaydırma isteği düşebilir; ekranın kendisi etkilenmiyor.
        }
    }
}
