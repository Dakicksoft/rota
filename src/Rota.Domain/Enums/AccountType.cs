namespace Rota.Domain.Enums;

/// <summary>
/// Muhasebe hesap türü. <b>Normal bakiye</b> kuralını belirler: aktif ve gider hesapları borç
/// bakiyeli (borç − alacak), pasif/özkaynak/gelir hesapları alacak bakiyelidir (alacak − borç).
/// </summary>
public enum AccountType
{
    /// <summary>Aktif / varlık (kasa, banka, alıcılar) — borç bakiyeli.</summary>
    Asset = 0,

    /// <summary>Pasif / yabancı kaynak (satıcılar, hesaplanan KDV, cüzdan borçları) — alacak bakiyeli.</summary>
    Liability = 1,

    /// <summary>Özkaynak (sermaye, geçmiş yıl kârları) — alacak bakiyeli.</summary>
    Equity = 2,

    /// <summary>Gelir (yurt içi satışlar, hizmet gelirleri) — alacak bakiyeli.</summary>
    Revenue = 3,

    /// <summary>Gider (hizmet üretim maliyeti, genel yönetim giderleri) — borç bakiyeli.</summary>
    Expense = 4,
}

/// <summary>Yevmiye kaydının kaynağı — raporlarda tekilleştirme ve izleme için.</summary>
public enum JournalEntryType
{
    /// <summary>Elle girilen genel kayıt.</summary>
    General = 0,

    /// <summary>Hesaplar arası virman.</summary>
    Transfer = 1,

    /// <summary>Gelir tahakkuku (fatura kesimi).</summary>
    Revenue = 2,

    /// <summary>Gider kaydı.</summary>
    Expense = 3,

    /// <summary>Fatura tahsilatı.</summary>
    InvoicePayment = 4,

    /// <summary>Mağaza satışı (storefront siparişi).</summary>
    StorefrontSale = 5,

    /// <summary>Cüzdan hareketi (yükleme/çekim/transfer).</summary>
    WalletTransaction = 6,

    /// <summary>Ödeme geçidi tahsilatı.</summary>
    GatewayPayment = 7,

    /// <summary>Ters kayıt (iptal/iade) — orijinal kaydı nötrler.</summary>
    Reversal = 8,

    /// <summary>Taşıyıcı hakedişi — taşerona ödenecek tutarın tahakkuku ve ödemesi.</summary>
    CarrierSettlement = 9,

    /// <summary>
    /// Ay sonu KDV mahsuplaştırması — 391/191 karşılaştırması, 190 devri ve 360'a aktarım.
    /// Ayrı tip: mahsup fişi ayın ikinci kez kapatılmasını engellemek için aranıyor.
    /// </summary>
    VatSettlement = 11,

    /// <summary>Şüpheli alacak: 128'e aktarım, 129 karşılığı, tahsil ya da kayıttan düşme.</summary>
    DoubtfulReceivable = 12,

    /// <summary>
    /// Yıl sonu kapanış fişi — sonuç hesaplarının 690/692'ye ve oradan özkaynağa devri.
    /// Ayrı tip olmasının sebebi raporlama: gelir tablosu dönem içi hareketleri toplarken
    /// kapanış devirlerini saymamalı, yoksa gelir iki kez görünür.
    /// </summary>
    Closing = 10,
}

/// <summary>Fatura yaşam döngüsü.</summary>
public enum InvoiceStatus
{
    /// <summary>Taslak — henüz gönderilmedi, muhasebeleşmedi.</summary>
    Draft = 0,

    /// <summary>Müşteriye gönderildi.</summary>
    Sent = 1,

    /// <summary>Müşteri görüntüledi.</summary>
    Viewed = 2,

    /// <summary>Kısmi tahsilat yapıldı.</summary>
    Partial = 3,

    /// <summary>Tamamı tahsil edildi.</summary>
    Paid = 4,

    /// <summary>Vadesi geçti.</summary>
    Overdue = 5,

    /// <summary>İptal edildi.</summary>
    Canceled = 6,

    /// <summary>İade edildi.</summary>
    Refunded = 7,
}
