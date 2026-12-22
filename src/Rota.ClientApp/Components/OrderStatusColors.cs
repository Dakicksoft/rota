using MudBlazor;

namespace Rota.ClientApp.Components;

/// <summary>
/// Sipariş durumunun rozet rengi — tek kaynak.
///
/// <para>Aynı eşleme Siparişler, Pano, Sipariş detayı ve Kontrol paneli sayfalarında
/// ayrı ayrı yazılmıştı. Dördü de "sevk edildi" ile "yola çıktı"yı aynı maviye
/// boyuyordu: listede iki farklı aşama ayırt edilemiyordu. Renk sırası akışın
/// sırasını izler: nötr (oluştu) → lacivert (sevk) → mavi (yolda) → yeşil (teslim).</para>
/// </summary>
public static class OrderStatusColors
{
    /// <summary>Durum kodunun (<c>created</c>, <c>dispatched</c> …) rozet rengi.</summary>
    public static Color For(string? status) => status switch
    {
        "completed" => Color.Success,
        "canceled" => Color.Error,
        "started" => Color.Info,
        "dispatched" => Color.Primary,
        "created" => Color.Default,
        _ => Color.Warning,
    };

    /// <summary>
    /// Aynı rengin CSS değişkeni — rozet dışındaki işaretler (nokta, çubuk) için.
    /// Rozetle aynı aileden gelmesi gerekiyor; yoksa pano sütununun noktası ile
    /// kartın rozeti farklı renk söyler.
    /// </summary>
    public static string CssVar(string? status) => For(status) switch
    {
        Color.Success => "var(--mud-palette-success)",
        Color.Error => "var(--mud-palette-error)",
        Color.Info => "var(--mud-palette-info)",
        Color.Primary => "var(--mud-palette-primary)",
        Color.Warning => "var(--mud-palette-warning)",
        _ => "var(--mud-palette-text-disabled)",
    };
}
