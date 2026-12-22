namespace Rota.ClientApp.Services.FleetOps;

/// <summary>
/// Okunmamış uygulama içi bildirim sayacının tek kaynağı.
///
/// <para><b>Neden var:</b> çan ile bildirim merkezi ayrı bileşenler ve birbirlerinden habersizdi.
/// Çan yalnızca dakikada bir sayıyordu; kullanıcı bir bildirimi okundu işaretlediğinde rozet bir
/// sonraki sayıma kadar eski değerde kalıyordu — mekanizma bozuk görünüyordu. Sayaç ortak bir
/// yere alınınca okundu işaretleyen sayfa <see cref="RefreshAsync"/> çağırıyor, çan da
/// <see cref="Changed"/> ile anında güncelleniyor.</para>
///
/// <para>Yoklama tamamen kalkmadı: bildirim başka bir kullanıcının işleminden ya da arka plan
/// işinden de doğabilir, onları ancak periyodik sayım yakalar.</para>
/// </summary>
public sealed class NotificationState(NotificationApiService api)
{
    /// <summary>Rozet bu kanalı sayar; bildirim merkezi de çandan gelindiğinde bunu süzer.</summary>
    public const string BadgeChannel = "InApp";

    private int _unread;

    /// <summary>Okunmamış uygulama içi bildirim sayısı. Sayılamadıysa sıfır.</summary>
    public int Unread => _unread;

    /// <summary>Sayı değiştiğinde tetiklenir. Dinleyen bileşen <c>StateHasChanged</c> çağırmalı.</summary>
    public event Action? Changed;

    /// <summary>
    /// Sayıyı sunucudan tazeler. Yetki yoksa ya da API erişilemiyorsa sessizce sıfırlanır —
    /// rozet, kullanıcının hakkında yapabileceği bir şey olmayan bir hatayı göstermemeli.
    /// </summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        int unread;
        try
        {
            // mine: rozet kişiseldir — bildirim merkezi şirketin denetim kaydını gösterir ama
            // çan yalnız kullanıcının kendisine adreslenenleri sayar.
            var result = await api.GetAsync(
                page: 1, pageSize: 1, channel: BadgeChannel, unreadOnly: true, mine: true, ct: ct);

            unread = result?.TotalItems ?? 0;
        }
        catch
        {
            unread = 0;
        }

        SetUnread(unread);
    }

    private void SetUnread(int value)
    {
        // Yalnız değiştiğinde haber verilir: her yoklamada yeniden çizmek, açık bir menüyü
        // ya da tooltip'i sebepsiz kapatabilir.
        if (_unread == value) return;

        _unread = value;
        Changed?.Invoke();
    }
}
