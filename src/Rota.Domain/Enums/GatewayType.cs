namespace Rota.Domain.Enums;

/// <summary>
/// Ödeme geçidi tipi. Fleetbase'in Stripe/QPay ikilisi yerine Türkiye pazarına uygun sağlayıcılar:
/// kapıda ödeme + iyzico + PayTR.
/// </summary>
public enum GatewayType
{
    /// <summary>Kapıda nakit/kart (COD) — tahsilat teslimatta sürücü tarafından yapılır.</summary>
    Cash = 0,

    /// <summary>iyzico — 3D Secure ödeme formu (checkout form token).</summary>
    Iyzico = 1,

    /// <summary>PayTR — iframe/ödeme sayfası token'ı.</summary>
    PayTR = 2,
}

/// <summary>Checkout ödeme durumu.</summary>
public enum CheckoutStatus
{
    /// <summary>Oluşturuldu; ödeme henüz başlatılmadı/tamamlanmadı.</summary>
    Pending = 0,

    /// <summary>Ödeme sağlayıcıya yönlendirildi, sonuç bekleniyor.</summary>
    AwaitingPayment = 1,

    /// <summary>Ödeme onaylandı (veya COD kabul edildi) ve sipariş üretildi.</summary>
    Captured = 2,

    /// <summary>Ödeme başarısız oldu veya reddedildi.</summary>
    Failed = 3,

    /// <summary>Müşteri veya sistem tarafından iptal edildi.</summary>
    Canceled = 4,
}
