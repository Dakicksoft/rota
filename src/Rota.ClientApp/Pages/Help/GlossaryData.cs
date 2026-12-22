// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

namespace Rota.ClientApp.Pages.Help;

public sealed record GlossaryTerm(string Term, string Definition);

public sealed record FaqItem(string Question, string Answer);

/// <summary>
/// Lojistik, sevkiyat ve faturalama sözlüğü ile sık sorulan soruların statik içeriği.
/// Tanımlar sahada çalışan kullanıcıya göre sadeleştirilmiştir; her terim Rota'da
/// gerçekten karşılığı olan bir kavramdır.
/// </summary>
public static class GlossaryData
{
    public static readonly IReadOnlyList<GlossaryTerm> Terms =
    [
        // ── Sipariş ve sevkiyat ──────────────────────────────────────────────
        new("Sipariş", "Bir müşteriden alınan taşıma işi. Alım ve teslim adresi, koliler ve teslimat koşullarını içerir."),
        new("Sipariş Akışı", "Siparişin geçtiği durumlar zinciri (oluşturuldu → sevk edildi → yolda → teslim edildi). Her mağaza veya iş tipi kendi akışını tanımlayabilir."),
        new("Yük (Payload)", "Bir siparişin taşınan içeriğinin tamamı: alım noktası, teslim noktası, koliler ve varsa kapıda tahsil edilecek tutar."),
        new("Koli (Parça)", "Yükün tek tek taşınan birimlerinden biri. Ölçü ve ağırlık bilgisi yük planlamasında kullanılır."),
        new("Durak (Waypoint)", "Sürücünün uğrayacağı sıralı noktalardan biri; alım, teslim veya ara nokta olabilir."),
        new("Sevk Etme (Dispatch)", "Siparişin bir sürücüye atanıp yola çıkarılması."),
        new("Sefer Planı (Manifest)", "Bir sürücünün bir çıkışta yapacağı işlerin sıralı listesi; hangi siparişin hangi sırayla teslim edileceğini gösterir."),
        new("Takip Numarası", "Müşterinin siparişini takip etmesini sağlayan kod. Rota'da RT ile başlar."),
        new("Teslim Kanıtı (POD)", "Teslimatın gerçekleştiğini belgeleyen imza, fotoğraf veya QR okutması."),
        new("Kapıda Ödeme (COD)", "Ücretin teslim anında sürücü tarafından tahsil edilmesi. Tutar yüke işlenir."),
        new("Adhoc Sipariş", "Planlı sefere dahil olmayan, anlık oluşturulan iş."),

        // ── Filo ve saha ─────────────────────────────────────────────────────
        new("Filo", "Birlikte yönetilen sürücü ve araç grubu. Bölge veya hizmet alanına göre ayrılabilir."),
        new("Sürücü Durumu", "Sürücünün işe uygunluğu: müsait, meşgul veya görev dışı."),
        new("Çevrimiçi", "Sürücünün mobil uygulamasının açık ve konum göndermekte olduğu durum."),
        new("Konum İzi (Breadcrumb)", "Sürücünün geçtiği noktaların zaman damgalı kaydı; canlı takip ve sonradan denetim için tutulur."),
        new("Coğrafi Çit (Geofence)", "Harita üzerinde çizilen alan. Araç bu alana girdiğinde veya çıktığında olay üretilir."),
        new("Hizmet Alanı", "Firmanın hizmet verdiği coğrafi bölge. Fiyatlandırma ve atama bu alana göre kısıtlanabilir."),
        new("Bölge (Zone)", "Hizmet alanı içindeki daha küçük alt alan; farklı tarife uygulanabilir."),
        new("En Yakın Sürücü", "Teslim noktasına kuş uçuşu en yakın, müsait sürücü. Atama önerilerinde kullanılır."),

        // ── Yük planlama ─────────────────────────────────────────────────────
        new("Yük Planı", "Kolilerin araç kasasına nasıl yerleştirileceğinin üç boyutlu planı."),
        new("Kasa Ölçüsü", "Aracın iç yük alanının uzunluk, genişlik ve yükseklik ölçüsü (milimetre)."),
        new("Azami Yük", "Aracın dara hariç taşıyabileceği en fazla ağırlık."),
        new("Aks Yükü", "Yükün ön ve arka akslara dağılımı. Yasal sınırın aşılması hem ceza hem güvenlik sorunudur."),
        new("Doluluk Oranı", "Kasanın hacim ve ağırlık olarak ne kadarının kullanıldığı."),
        new("İstifleme Kuralı", "Bir kolinin üstüne yük konup konamayacağı; kırılabilir parçalar için ağırlık sınırı tanımlanabilir."),
        new("LIFO Yükleme", "Son yüklenen ilk iner. Teslim sırası tersten planlanarak araçta yeniden düzenleme yapılmaz."),

        // ── Rota ve optimizasyon ─────────────────────────────────────────────
        new("Rota Optimizasyonu", "İşlerin araçlara dağıtılması ve durak sırasının toplam mesafeyi azaltacak biçimde belirlenmesi."),
        new("Kuş Uçuşu Mesafe", "İki nokta arasındaki düz çizgi mesafesi. Hızlı tahmin için kullanılır; gerçek yol mesafesinden kısadır."),
        new("Tahmini Varış (ETA)", "Sürücünün bir durağa ulaşması beklenen saat."),
        new("Zaman Penceresi", "Bir teslimatın yapılabileceği saat aralığı."),
        new("Kapasite Kısıtı", "Bir aracın alabileceği en fazla iş sayısı veya yük miktarı."),
        new("Beceri (Skill)", "Bir işin gerektirdiği özellik (soğutuculu araç, ADR belgesi vb.). Atama yapılırken eşleştirilir."),

        // ── Fiyatlandırma ────────────────────────────────────────────────────
        new("Tarife (Service Rate)", "Taşıma ücretinin nasıl hesaplanacağını tanımlayan kural: sabit, mesafe başına, durak başına veya kademeli."),
        new("Fiyat Teklifi (Quote)", "Bir sipariş için hesaplanan ve belirli süre geçerli olan ücret."),
        new("Taban Ücret", "Mesafeden bağımsız olarak alınan sabit başlangıç ücreti."),
        new("Yoğun Saat Farkı", "Belirli saat aralıklarında uygulanan ek ücret."),
        new("Kuruş", "Sistemde tüm para tutarları kuruş cinsinden tam sayı olarak saklanır; ekranda TL'ye çevrilir."),

        // ── Mağaza (e-ticaret) ───────────────────────────────────────────────
        new("Mağaza", "Ürün satan ve siparişi teslimata dönüşen satış noktası. Kendi ödeme yöntemleri ve çalışma saatleri olur."),
        new("Şube", "Mağazanın fiziksel noktası. Siparişin alım adresi buradan belirlenir."),
        new("Sepet", "Müşterinin henüz sipariş vermeden önce topladığı ürünler. Fiyat sepete eklendiği anda sabitlenir."),
        new("Ödeme Oturumu (Checkout)", "Sepetten siparişe geçiş adımı. Tutar burada dondurulur ve ödeme burada doğrulanır."),
        new("Ödeme Geçidi", "Tahsilatın yapıldığı sağlayıcı: kapıda ödeme, iyzico veya PayTR."),
        new("Varyant", "Ürünün seçenekli özelliği (boyut, renk). Seçim fiyatı değiştirebilir."),
        new("Eklenti (Addon)", "Ürüne isteğe bağlı eklenen ilave; ayrı ücretlendirilir."),

        // ── Muhasebe ve fatura ───────────────────────────────────────────────
        new("Yevmiye Kaydı", "Çift taraflı muhasebenin temel birimi: bir hesap borçlanır, bir hesap alacaklanır; tutarlar eşittir."),
        new("Tekdüzen Hesap Planı", "Türkiye'de zorunlu olan standart hesap kodları (100 Kasa, 120 Alıcılar, 600 Yurt İçi Satışlar gibi)."),
        new("Mizan", "Tüm hesapların borç ve alacak toplamlarını gösteren liste. Toplamlar eşit değilse defterde hata vardır."),
        new("Bilanço", "Belirli bir tarihteki varlıklar ile bunların kaynaklarını (borç ve özkaynak) gösteren tablo."),
        new("Gelir Tablosu", "Bir dönemdeki gelir ve giderleri, sonuçta kâr veya zararı gösteren tablo."),
        new("Defter-i Kebir", "Tek bir hesabın tüm hareketlerinin ve yürüyen bakiyesinin dökümü."),
        new("Gelir Tahakkuku", "Faturanın kesildiği anda gelirin kaydedilmesi; tahsilat beklenmez."),
        new("Alacak Yaşlandırma", "Tahsil edilmemiş faturaların vadesinin üzerinden geçen süreye göre gruplanması."),
        new("KDV", "Katma Değer Vergisi. Türkiye'de genel oran %20; gıda gibi kalemlerde %10 veya %1 uygulanır."),
        new("Hesaplanan KDV", "Satış faturalarında müşteriden tahsil edilen ve devlete borç olan KDV (391 numaralı hesap)."),
        new("e-Fatura", "Alıcı GİB'e kayıtlı mükellefse düzenlenen ve elektronik posta kutusuna gönderilen resmi fatura."),
        new("e-Arşiv", "Alıcı mükellef değilse düzenlenen, GİB'e raporlanan ve alıcıya elektronik iletilen fatura."),
        new("ETTN", "Elektronik faturanın evrensel tekil numarası. Aynı faturanın iki kez gönderilmesini engeller."),
        new("UBL-TR", "e-Faturanın uyması gereken XML biçimi. Türkiye özelleştirmesi 1.2 sürümüdür."),
        new("VKN / TCKN", "Vergi Kimlik Numarası (kurumsal, 10 hane) ve TC Kimlik Numarası (bireysel, 11 hane)."),
        new("Cüzdan", "Sürücü, müşteri veya şirkete ait bakiye. Muhasebede şirketin sahibine olan borcudur."),

        // ── Sistem ───────────────────────────────────────────────────────────
        new("Şirket (Tenant)", "Sistemdeki her kayıt bir şirkete aittir; kullanıcılar yalnızca kendi şirketlerinin verisini görür."),
        new("Rol ve İzin", "Kullanıcının neleri görebileceğini ve yapabileceğini belirleyen yetki tanımı."),
        new("API Anahtarı", "Dış sistemlerin Rota'ya bağlanmak için kullandığı gizli anahtar."),
        new("Mağaza Anahtarı", "Müşteriye dönük mağaza API'sinde kullanılan açık anahtar; gizli değildir, yalnızca mağazayı tanımlar."),
        new("Operasyon Asistanı", "Soru sorup operasyon verisine ulaşabildiğiniz yapay zeka yardımcısı. Yalnızca sizin yetkiniz kadar veri görür ve hiçbir işlemi onayınız olmadan uygulamaz."),
    ];

    public static readonly IReadOnlyList<FaqItem> Faq =
    [
        new("Sipariş nasıl oluşturulur?",
            "Siparişler menüsünden yeni sipariş açabilir, alım ve teslim adresini seçip kolileri girebilirsiniz. Mağaza siparişleri ise müşteri ödemeyi tamamladığında otomatik oluşur."),
        new("Siparişi sürücüye nasıl atarım?",
            "Sipariş listesinden tek tek atayabilir ya da Dispatch ekranından atanmamış siparişleri müsait sürücülere toplu olarak optimize ettirebilirsiniz."),
        new("Sipariş durumu neden ilerlemiyor?",
            "Durumlar sipariş akışındaki sıraya göre ilerler; ara adım atlanamaz. Örneğin sevk edilmemiş bir sipariş doğrudan teslim edildi yapılamaz."),
        new("Müşteri siparişini nasıl takip eder?",
            "Sipariş oluşturulduğunda üretilen takip numarasıyla. Takip bağlantısı giriş yapmayı gerektirmez."),
        new("Canlı haritada sürücüler görünmüyor, neden?",
            "Sürücünün mobil uygulamasının açık ve çevrimiçi olması gerekir. Konum gönderilmiyorsa harita üzerinde işaretlenmez."),
        new("Yük planlaması için ne gerekiyor?",
            "Aracın kasa ölçülerinin tanımlı olması ve kolilerin en/boy/yükseklik bilgisinin girilmiş olması. Ölçüsü olmayan koliler plana alınmaz."),
        new("Bazı koliler araca sığmadı, ne yapmalıyım?",
            "Plan ekranı sığmayan her parçayı sebebiyle birlikte listeler. Daha büyük bir araç seçebilir, sevkiyatı bölebilir veya istifleme kurallarını gözden geçirebilirsiniz."),
        new("Aks dengesi uyarısı ne demek?",
            "Yükün ön veya arka aksa binen ağırlığı yasal sınırı aşıyor. Ağır kolilerin kasadaki konumu değiştirilerek denge sağlanmalıdır."),
        new("Teslimat ücreti nasıl hesaplanıyor?",
            "Alım ve teslim noktası arasındaki mesafe ile mağazanın veya firmanın tarifesine göre. Tarife sabit ücret, kilometre başına ücret veya kademeli olabilir."),
        new("Fatura ne zaman muhasebeye işleniyor?",
            "Gelir tahakkuku uygulandığında: borç 120 Alıcılar, alacak 600 Yurt İçi Satışlar ve KDV varsa 391 Hesaplanan KDV. Tahsilat ayrı bir kayıttır."),
        new("Tahsilatı yanlış girdim, geri alabilir miyim?",
            "Yevmiye kayıtları silinmez; düzeltme ters kayıtla yapılır. Bu, muhasebe denetiminin gereğidir."),
        new("e-Fatura mı e-Arşiv mi gönderilecek, nasıl belirleniyor?",
            "Alıcının vergi numarası GİB'de kayıtlı e-Fatura mükellefiyse e-Fatura, değilse e-Arşiv olarak düzenlenir. Sistem bunu otomatik seçer."),
        new("e-Fatura gönderilmiyor, neden?",
            "Geliştirme ortamında gönderim kapalıdır; fatura yalnızca hazırlanır ve XML'i görüntülenebilir. Canlı gönderim için entegratör bilgileri tanımlanmalıdır."),
        new("Operasyon asistanı hangi verileri görüyor?",
            "Yalnızca sizin yetkiniz dahilindeki verileri. İzniniz olmayan bir alana asistan da erişemez ve o veri modele hiç gönderilmez."),
        new("Asistan siparişi kendi başına atayabilir mi?",
            "Hayır. Asistan bir işlem önerdiğinde ne yapacağını size gösterir ve onayınızı bekler. Onaylamadığınız hiçbir değişiklik uygulanmaz."),
        new("Bir kullanıcının yetkisini nasıl değiştiririm?",
            "Roller ve İzinler ekranından. Yetki değişikliği kullanıcının bir sonraki girişinde geçerli olur."),
    ];
}
