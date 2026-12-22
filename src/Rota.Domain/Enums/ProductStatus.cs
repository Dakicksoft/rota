namespace Rota.Domain.Enums;

/// <summary>Ürünün yayın durumu (Fleetbase Storefront <c>ProductStatus</c> karşılığı).</summary>
public enum ProductStatus
{
    /// <summary>Taslak — mağaza vitrininde görünmez.</summary>
    Draft = 0,

    /// <summary>Yayında — müşteriye dönük API'de listelenir.</summary>
    Published = 1,

    /// <summary>Arşivlenmiş — geçmiş siparişlerde referans kalır ama satılmaz.</summary>
    Archived = 2,
}
