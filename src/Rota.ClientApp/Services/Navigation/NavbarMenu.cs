// This static class defines the structure and content of the navigation bar menu for the application.
// It organizes menu items into a hierarchical structure with labels, icons, URLs, statuses, and descriptions.

// Purpose:
// 1. **Navigation Menu Structure**:
//    - Provides a clear and organized layout of menu items for easy access to different sections of the application.
//    - Supports submenus for grouping related functionality (e.g., Products, Orders, Reports, Help).

// 2. **User Experience**:
//    - Enhances the user experience by displaying icons (`StartIcon`, `EndIcon`) and descriptions for each menu item.
//    - Displays the status of each menu item (e.g., `Completed`, `New`, `ComingSoon`), helping users identify available features.

using MudBlazor;

namespace Rota.ClientApp.Services.Navigation;

/// <summary>
/// Represents the default navigation menu configuration for the application.
/// Includes sections like Application, Reports, and Help with nested submenus.
/// </summary>
public static class NavbarMenu
{
    public static List<MenuItem> Default = new List<MenuItem>
    {
        new MenuItem
        {
            Label = "Operasyon",
            StartIcon = Icons.Material.Filled.LocalShipping,
            EndIcon = Icons.Material.Filled.KeyboardArrowDown,
            SubItems = new List<MenuItem>
            {
                new MenuItem
                {
                    Label = "Kontrol Paneli",
                    Href = "/dashboard",
                    Status = PageStatus.New,
                    Description = "Operasyon özeti — sipariş, sürücü ve araç metrikleri"
                },
                new MenuItem
                {
                    Label = "Akıllı Raporlar",
                    Href = "/reports/ai",
                    Status = PageStatus.New,
                    Description = "Soruyu kendi cümlelerinizle sorun; yanıt tablo ve grafik olarak gelsin"
                },
                new MenuItem
                {
                    Label = "Siparişler",
                    Href = "/orders",
                    Status = PageStatus.New,
                    Description = "Siparişleri görüntüle, ata ve durum ilerlet"
                },
                new MenuItem
                {
                    Label = "Sipariş Panosu",
                    Href = "/orders/board",
                    Status = PageStatus.New,
                    Description = "Kanban — kartı sürükleyerek durumu ilerlet"
                },
                new MenuItem
                {
                    Label = "Canlı Harita",
                    Href = "/live-map",
                    Status = PageStatus.New,
                    Description = "Sürücü konumları gerçek zamanlı harita"
                },
                new MenuItem
                {
                    Label = "Sefer Planları",
                    Href = "/manifests",
                    Status = PageStatus.New,
                    Description = "Optimize edilmiş sürücü turları ve yük planları"
                },
                new MenuItem
                {
                    Label = "Yük Planlama",
                    Href = "/load-planning",
                    Status = PageStatus.New,
                    Description = "Kolileri araç kasasına 3B yerleştir — doluluk ve aks dengesi"
                },
                new MenuItem
                {
                    Label = "Sevkiyat",
                    Href = "/dispatch",
                    Status = PageStatus.New,
                    Description = "Atanmamış siparişleri optimize ederek ata"
                },
                new MenuItem
                {
                    Label = "Gecikmeler",
                    Href = "/delays",
                    Status = PageStatus.New,
                    Description = "Randevu gecikmeleri ve kusur ataması"
                },
                new MenuItem
                {
                    Label = "Uyarılar",
                    Href = "/alerts",
                    Status = PageStatus.New,
                    Description = "Gecikme, atanmamış sipariş, sessiz sürücü ve vade uyarıları"
                },
                new MenuItem
                {
                    Label = "Sipariş Akışları",
                    Href = "/order-configs",
                    Status = PageStatus.New,
                    Description = "Siparişin geçeceği durumları tanımla"
                }
            }
        },
        new MenuItem
        {
            Label = "Yönetim",
            StartIcon = Icons.Material.Filled.Groups,
            EndIcon = Icons.Material.Filled.KeyboardArrowDown,
            SubItems = new List<MenuItem>
            {
                new MenuItem { Label = "Müşteri Talepleri", Href = "/shipment-requests", Status = PageStatus.New, Description = "Portaldan gelen taşıma talepleri; kabul et ya da reddet" },
                new MenuItem { Label = "Sürücü Sohbeti", Href = "/driver-chat", Status = PageStatus.New, Description = "Sürücüyle iz bırakan yazışma" },
                new MenuItem { Label = "Sürücüler", Href = "/drivers", Status = PageStatus.New, Description = "Sürücüleri ve çevrimiçi durumlarını yönet" },
                new MenuItem { Label = "Araçlar", Href = "/vehicles", Status = PageStatus.New, Description = "Filodaki araçları yönet" },
                new MenuItem { Label = "Belge ve Uygunluk", Href = "/fleet/compliance", Status = PageStatus.New, Description = "Muayene, sigorta, SRC takibi ve yola çıkabilirlik" },
                new MenuItem { Label = "U-ETDS Bildirimi", Href = "/fleet/uetds", Status = PageStatus.New, Description = "Bakanlık eşya bildirimi, kuyruk durumu ve gecikmiş bildirimler" },
                new MenuItem { Label = "Çalışma-Dinlenme", Href = "/fleet/driving-hours", Status = PageStatus.New, Description = "AETR süre takibi, mola ve ihlal uyarıları" },
                new MenuItem { Label = "Sözleşmeler", Href = "/contracts", Status = PageStatus.New, Description = "Müşteri/taşıyıcı sözleşmesi, şartlar ve yenileme takibi" },
                new MenuItem { Label = "Fiyat Teklifleri", Href = "/quotations", Status = PageStatus.New, Description = "Kurumsal teklif, revizyon zinciri, kazanma oranı ve kayıp nedeni" },
                new MenuItem { Label = "Personel ve İzin", Href = "/hr", Status = PageStatus.New, Description = "Personel kartı, kıdem ve yıllık izin bakiyesi" },
                new MenuItem { Label = "Bordro", Href = "/hr/payroll", Status = PageStatus.New, Description = "Yıl parametreleri, kümülatif vergi matrahı ve bordro üretimi" },
                new MenuItem { Label = "Depo ve Stok", Href = "/inventory", Status = PageStatus.New, Description = "Stok kartı, giriş-çıkış, transfer ve sayım" },
                new MenuItem { Label = "Satın Alma", Href = "/purchasing", Status = PageStatus.New, Description = "Sipariş, mal kabul ve üçlü fatura eşleştirmesi" },
                new MenuItem { Label = "Filolar", Href = "/fleets", Status = PageStatus.New, Description = "Sürücü ve araç gruplarını yönet" },
                new MenuItem { Label = "Kişiler & Müşteriler", Href = "/contacts", Status = PageStatus.New, Description = "Müşteri ve iletişim kişileri" },
                new MenuItem { Label = "Tedarikçiler", Href = "/vendors", Status = PageStatus.New, Description = "İş ortakları ve kargo taşıyıcıları" },
                new MenuItem { Label = "Adresler", Href = "/places", Status = PageStatus.New, Description = "Alım/teslim adresleri" },
                new MenuItem { Label = "Hizmet Bölgeleri", Href = "/service-areas", Status = PageStatus.New, Description = "Teslimat alanları ve geofence bölgeleri" },
                new MenuItem { Label = "Dosyalar", Href = "/files", Status = PageStatus.New, Description = "Teslimat kanıtları ve evraklar" }
            }
        },
        new MenuItem
        {
            Label = "Mağaza",
            StartIcon = Icons.Material.Filled.Storefront,
            EndIcon = Icons.Material.Filled.KeyboardArrowDown,
            SubItems = new List<MenuItem>
            {
                new MenuItem { Label = "Mağazalar", Href = "/storefront/stores", Status = PageStatus.New, Description = "E-ticaret mağazaları ve API anahtarları" },
                new MenuItem { Label = "Ürünler", Href = "/storefront/products", Status = PageStatus.New, Description = "Katalog, fiyat ve stok durumu" },
                new MenuItem { Label = "Kuponlar", Href = "/storefront/discounts", Status = PageStatus.New, Description = "İndirim kuponları, geçerlilik ve kampanya etkisi" },
                new MenuItem { Label = "Ödeme Yöntemleri", Href = "/storefront/gateways", Status = PageStatus.New, Description = "Kapıda ödeme, iyzico, PayTR" }
            }
        },
        new MenuItem
        {
            Label = "Tarife & Bakım",
            StartIcon = Icons.Material.Filled.RequestQuote,
            EndIcon = Icons.Material.Filled.KeyboardArrowDown,
            SubItems = new List<MenuItem>
            {
                new MenuItem { Label = "Tarifeler", Href = "/service-rates", Status = PageStatus.New, Description = "Fiyatlandırma tarifeleri" },
                new MenuItem { Label = "Navlun Matrisi", Href = "/freight-tariffs", Status = PageStatus.New, Description = "Şehir çifti, tonaj kademesi ve asgari ücretle navlun tarifesi" },
                new MenuItem { Label = "Ek Hizmet & Yakıt Farkı", Href = "/charges", Status = PageStatus.New, Description = "Bekleme, hamaliye, ekstra durak ve motorine endeksli zam" },
                new MenuItem { Label = "Yakıt Raporları", Href = "/fuel-reports", Status = PageStatus.New, Description = "Araç yakıt alımları" },
                new MenuItem { Label = "Arızalar", Href = "/issues", Status = PageStatus.New, Description = "Araç/sürücü sorun bildirimleri" },
                new MenuItem { Label = "Sevkiyat İstisnaları", Href = "/shipment-exceptions", Status = PageStatus.New, Description = "Hasar, eksik teslim, ret ve tazminat takibi" },
                new MenuItem { Label = "Bakım", Href = "/maintenances", Status = PageStatus.New, Description = "Planlı bakım, onarım ve maliyetleri" },
                // Muhasebedeydi ve "Mali Raporlar" ile karışıyordu; oysa içeriği sefer,
                // sipariş ve araç dökümü — mizan değil. Ait olduğu yere taşındı.
                new MenuItem { Label = "Operasyon Dökümü", Href = "/reports", Status = PageStatus.New, Description = "Sefer, sipariş ve araç listelerini Excel/PDF olarak dışa aktar" }
            }
        },
        // Muhasebe menüsü 17 öğeye ulaşmıştı; tek listede hiçbir şey bulunmuyordu.
        // Ayrım işin yapıldığı yere göre: para hareketi finansta, defter kaydı muhasebede.
        new MenuItem
        {
            Label = "Finans",
            StartIcon = Icons.Material.Filled.AccountBalanceWallet,
            EndIcon = Icons.Material.Filled.KeyboardArrowDown,
            SubItems = new List<MenuItem>
            {
                new MenuItem { Label = "Banka Ekstresi", Href = "/ledger/banking", Status = PageStatus.New, Description = "Hesap tanımı, CSV ekstre ve otomatik eşleştirme" },
                new MenuItem { Label = "Cari Hesaplar", Href = "/ledger/current-accounts", Status = PageStatus.New, Description = "Borç/alacak ekstresi, yürüyen bakiye, PDF çıktısı" },
                new MenuItem { Label = "Cari Risk", Href = "/credit", Status = PageStatus.New, Description = "Kredi limiti, vade ve tahsilat durumu" },
                new MenuItem { Label = "Çek ve Senet", Href = "/ledger/instruments", Status = PageStatus.New, Description = "Portföy, vade takibi, tahsil ve karşılıksız" },
                new MenuItem { Label = "Mutabakat ve Malım&Hizmet Alım/Satış", Href = "/ledger/reconciliation", Status = PageStatus.New, Description = "Cari mutabakat mektubu ve dönem malım&hizmet Alım/Satış bildirimi" },
                new MenuItem { Label = "Döviz ve Kur Farkı", Href = "/ledger/fx", Status = PageStatus.New, Description = "TCMB kurları, kur farkı ve dönem sonu değerleme" },
                new MenuItem { Label = "Taşıyıcı Hakedişleri", Href = "/carrier-settlements", Status = PageStatus.New, Description = "Taşerona ödenecek tutar, onay ve ödeme" }
            }
        },
        new MenuItem
        {
            Label = "Muhasebe",
            StartIcon = Icons.Material.Filled.AccountBalance,
            EndIcon = Icons.Material.Filled.KeyboardArrowDown,
            SubItems = new List<MenuItem>
            {
                new MenuItem { Label = "Faturalar", Href = "/ledger/invoices", Status = PageStatus.New, Description = "Satış faturaları, tahsilat ve e-Fatura" },
                new MenuItem { Label = "İrsaliyeler", Href = "/despatch-advices", Status = PageStatus.New, Description = "e-İrsaliye düzenle ve GİB'e gönder" },
                new MenuItem { Label = "Masraf Fişi ve Avans", Href = "/expenses", Status = PageStatus.New, Description = "Sefer dışı gider, onay akışı ve yol avansı mahsubu" },
                new MenuItem { Label = "Sabit Kıymet", Href = "/ledger/assets", Status = PageStatus.New, Description = "Demirbaş defteri, amortisman tahakkuku ve elden çıkarma" },
                new MenuItem { Label = "Hesap Planı", Href = "/ledger/accounts", Status = PageStatus.New, Description = "Tekdüzen hesap planı ve yevmiye" },
                new MenuItem { Label = "Dönem ve Kapanış", Href = "/ledger/periods", Status = PageStatus.New, Description = "Dönem kilidi, beyan sonrası kilitleme ve yıl sonu kapanışı" },
                new MenuItem { Label = "KDV ve Şüpheli Alacak", Href = "/ledger/tax", Status = PageStatus.New, Description = "Ay sonu KDV mahsubu, devreden KDV ve şüpheli alacak karşılığı" },
                new MenuItem { Label = "Mali Raporlar", Href = "/ledger/reports", Status = PageStatus.New, Description = "Mizan, bilanço, gelir tablosu, yaşlandırma" },
                new MenuItem { Label = "Sefer Kârlılığı", Href = "/profitability", Status = PageStatus.New, Description = "Güzergâh kâr/zarar ve standart maliyet karşılaştırması" }
            }
        },
        new MenuItem
        {
            Label = "Yönetici & Geliştirici",
            StartIcon = Icons.Material.Filled.AdminPanelSettings,
            EndIcon = Icons.Material.Filled.KeyboardArrowDown,
            SubItems = new List<MenuItem>
            {
                new MenuItem { Label = "Şirket Ayarları", Href = "/company/settings", Status = PageStatus.New, Description = "Yasal unvan, VKN ve saat dilimi" },
                new MenuItem { Label = "Kullanıcılar", Href = "/iam/users", Status = PageStatus.New, Description = "Şirket kullanıcıları, davet, rol atama ve erişim durumu" },
                new MenuItem { Label = "Roller & İzinler", Href = "/iam/roles", Status = PageStatus.New, Description = "Departman rolleri ve izin kümeleri; rol oluştur ve düzenle" },
                new MenuItem { Label = "Denetim İzi", Href = "/iam/audit", Status = PageStatus.New, Description = "Kim ne zaman neyi değiştirdi" },
                new MenuItem { Label = "Bildirim Merkezi", Href = "/notifications", Status = PageStatus.New, Description = "SMS/e-posta geçmişi, şablonlar ve kanal tercihleri" },
                new MenuItem { Label = "API Anahtarları", Href = "/developer/api-keys", Status = PageStatus.New, Description = "Makine-istemci erişim anahtarları" },
                new MenuItem { Label = "Webhook'lar", Href = "/developer/webhooks", Status = PageStatus.New, Description = "İmzalı olay bildirimi ve gönderim geçmişi" }
            }
        },
        new MenuItem
        {
            Label = "Yardım",
            StartIcon = Icons.Material.Filled.Help,
            EndIcon = Icons.Material.Filled.KeyboardArrowDown,
            SubItems = new List<MenuItem>
            {
                new MenuItem
                {
                    Label = "İlk Adımlar",
                    Href = "/help/onboarding",
                    Status = PageStatus.New,
                    Description = "Kayıttan analiz sonucuna kadar adım adım kullanım rehberi"
                },
                new MenuItem
                {
                    Label = "Sözlük",
                    Href = "/help/glossary",
                    Status = PageStatus.New,
                    Description = "Sözlük ve sıkça sorulan sorular"
                },
                new MenuItem
                {
                    Label = "Geri Bildirim",
                    Href = "/feedback",
                    Status = PageStatus.New,
                    Description = "Öneri, istek veya hata bildirimi gönderin"
                },
                // new MenuItem
                // {
                //     Label = "Dokümantasyon",
                //     Href = "/help/documentation",
                //     Status = PageStatus.ComingSoon,
                //     Description = "Geliştirici dokümantasyonu"
                // },
            }
        }
    };
}
