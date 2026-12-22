# Rota Sürücü — Google Play mağaza kaydı (tr)

Her bloğu Play Console → Grow → Store presence → **Main store listing** içine, dil **Türkçe (tr-TR)**
seçiliyken yapıştırın. Karakter sınırları Play'in kendi sınırlarıdır ve boşluklar sayılır;
`store/check-lengths.py` bu dosyadaki her alanı ölçer.

**Uygulama dili yalnızca Türkçe**, bu yüzden tek yerelleştirme var. Play, varsayılan dili olmayan
bir kayda izin vermez: **Default language = Türkçe (tr-TR)** seçin. İngilizce bir kayıt eklemek,
uygulamanın konuşmadığı bir dilde indirme çekmek olurdu.

---

## Gönderimden önce kapatılması gereken iki şey

* **İnceleme hesabı zorunlu.** Uygulama giriş duvarının arkasında ve içinde kayıt ekranı yok.
  Play Console → **App content → App access** altında "All or some functionality is restricted"
  seçilip çalışan bir demo hesabı ve adım adım talimat verilmeli. Hesapta görülecek iş de olmalı;
  boş bir liste, çalışmayan bir uygulamadan ayırt edilemez. Metin
  [`app-review-notes.md`](app-review-notes.md) içinde.
* **Ekran görüntüleri çekilmemiş.** `make_marketing.py` şu an yalnızca öne çıkan görseli ve ikonu
  üretiyor. Telefon görüntüsü zorunlu (en az 2); tablet görüntüsü zorunlu değil ama olmadığında
  Play kaydı "tabletler için optimize edilmemiş" diye işaretliyor.

**Konum için belirgin açıklama (prominent disclosure) eklendi.** Uygulama artık sistem izin
diyaloğundan önce kendi ekranını gösteriyor (`Pages/LocationConsentPage.xaml`): hangi veri, ne
zaman, ne için, nereye gittiği ve reddedilirse ne olduğu. "İzin ver" ve "Şimdi değil" aynı boyutta;
reddi zorlaştıran bir onay ekranı, politikanın istediği şeyin tersi olurdu. Sıra kod tarafından
garanti ediliyor: açıklama kabul edilmeden sistem izni istenmiyor
(`Services/LocationConsent.cs`). Play incelemesi sorarsa cevap budur.

## Play'in ayrıca dolduracağınız formları

* **Data safety** — bu uygulama veri topluyor. Satır satır cevap
  [`privacy-labels.md`](privacy-labels.md) içinde. Formun uygulamayla çelişmesi kaldırma sebebidir
  ve Google örnekleme yapar.
* **App access** — yukarıdaki demo hesabı.
* **Ads** — reklam yok.
* **Content rating** — anket aşağıda; beklenen sonuç *Herkes / PEGI 3*.
* **Target audience** — 18+. Uygulama çalışanlara verilir, çocuklara değil; "Designed for Families"
  kesinlikle seçilmez.
* **Government apps** — hayır. U-ETDS bildirimi konsolda yapılır, sürücü uygulamasında değil.
* **Hassas izinler** — `ACCESS_BACKGROUND_LOCATION` sürüm 1.0 (build 2) ile eklendi ve **ayrı
  bildirim formu istiyor**. Doldurulacaklar: özelliğin ne olduğu, arka planın neden gerektiği ve
  özelliği gösteren kısa bir video. Gerekçe `store/privacy-labels.md` → "Arka plan konumu"
  bölümünde hazır. Data safety formunda Precise location için "Collected in the background"
  işaretlenmeli. Bu üçü eksik kalırsa yayın reddediliyor — manifest ve kodun doğru olması yetmiyor.
* `CAMERA` tek başına ayrı form istemiyor.

---

## Türkçe (tr-TR, varsayılan dil)

**Başlık** (≤30)

```
Rota Sürücü
```

**Kısa açıklama** (≤80)

```
Size atanan işler, barkod doğrulaması ve teslim kanıtı tek uygulamada.
```

**Tam açıklama** (≤4000)

```
Rota Sürücü, Rota lojistik operasyon sisteminin saha uygulamasıdır. Sürücünün gün boyu sorduğu tek soruya cevap verir: şimdi ne yapacağım.

ÖNCE ŞUNU BİLİN

Bu uygulama tek başına çalışmaz. Rota kullanan bir şirkette çalışan sürücüler içindir. Giriş bilgilerinizi şirketinizin yöneticisi oluşturur; uygulamada kayıt ekranı yoktur. Hesabınız yoksa yöneticinizle görüşün.

GÜNÜN İŞLERİ

• Size atanmış işler tek listede, sıradaki en üstte.
• Her kartta durum rozeti, alım ve teslim adresi, planlanan zaman ve parça sayısı.
• Listeyi aşağı çekerek yenileyin.
• Müsaitlik durumunuzu tek dokunuşla değiştirin. Dispeç iş atarken bunu görür.
• Dispeçle uygulama içinden yazışın; yazışma kayıtlı kalır, telefonda söylenen kaybolmaz.

TESLİMAT ANI

• Teslim adresini haritada açın, yol tarifi başlasın.
• Müşteriyi listeden çıkmadan arayın.
• Parçaları barkodla doğrulayın: kaç parça okundu, kaç parça bekleniyor, ekranda yazar.
• Etiket yıpranmışsa ya da kamera okumuyorsa barkodu elle yazın. İş durmaz.
• Teslimde imza alın, fotoğraf çekin, açıklama yazın — üçü de tek ekranda, tek düğmeyle.

HANGİ DÜĞMEYİ GÖRECEĞİNİZE SUNUCU KARAR VERİR

Uygulama, siparişin akışında gerçekten mümkün olan adımları gösterir; ara adım atlanmaz. Böylece teslimat kapısında, sunucunun reddedeceği bir düğmeye basmazsınız.

Teslim kanıtı gereken işlerde önce imza ve fotoğraf sunucuya ulaşır, iş ancak ondan sonra kapanır. Sırası bilerek böyle: tersi olsaydı bağlantı koptuğunda sipariş "teslim edildi" görünür ama elde hiçbir kanıt kalmazdı.

KONUM

Konumunuz, siz izin verdiyseniz vardiya boyunca otuz saniyede bir dispeçe bildirilir — uygulama arka plandayken ve ekranınız kapalıyken de. Konsoldaki canlı harita ve müşterinin takip ekranı bunu kullanır. Takip sürerken bunu kaldıramadığınız bir bildirimde görürsünüz; çıkış yaptığınızda durur.

Ayrıca durum değiştirdiğiniz anda — yola çıktığınızda, teslim ettiğinizde — o anın konumu işin kaydına yazılır. Teslimatın nerede yapıldığı sonradan sorulduğunda cevabı olan tek kayıt budur.

SAHA KOŞULLARI İÇİN

• Kartlar ve düğmeler bilerek büyük: araç içinde küçük hedefe basmak zordur.
• Eylem düğmeleri ekranın altında: telefon tek elle tutulur, başparmak üst yarıya zor yetişir.
• Kapsama dışında kaldığınızda uygulama çökmez; ne olduğunu yazar ve tekrar denemenize izin verir.
• Vardiya başında bir kez giriş yapılır, gün boyu açık kalır. Oturum bilgisi cihazın güvenli deposunda (Android Keystore) tutulur.
• Koyu tema desteklenir.

GEREKENLER

• Rota kullanan bir şirkette açılmış sürücü hesabı.
• İnternet bağlantısı. Uygulama çevrimdışı çalışmaz; işler ve durum değişiklikleri sunucudan gelir ve sunucuya gider.
• Kamera izni — barkod okumak ve teslim fotoğrafı çekmek için. Vermezseniz barkodu elle yazabilirsiniz.
• Konum izni — teslimatın yapıldığı yeri kaydetmek ve vardiya boyunca haritada görünmek için; arka planda da çalışır. Vermezseniz işlerinizi görmeye ve tamamlamaya devam edersiniz.

Kamerası olmayan cihazlara da kurulabilir; barkod elle girilir.

Uygulama arayüzü Türkçedir.
```

**Yenilikler** (≤500)

```
İlk sürüm.

• Size atanmış işler tek listede, durum rengiyle birlikte
• Müsaitlik durumunu tek dokunuşla değiştirme
• Dispeçle uygulama içinden yazışma
• Teslim adresini haritada açma, müşteriyi uygulamadan arama
• Barkodla parça doğrulama; kamera okumazsa elle giriş
• İmza, fotoğraf ve açıklamayla teslim kanıtı
• Adım adım durum akışı — hangi adımın mümkün olduğunu sunucu söyler
• Koyu tema
```

---

## Kayıt bilgileri

| Alan | Değer |
| --- | --- |
| Uygulama adı | Rota Sürücü |
| Paket adı | `com.mebasoft.rota` |
| Varsayılan dil | Türkçe (tr-TR) |
| Kategori | İş (Business) |
| Etiketler | Lojistik, Filo yönetimi, Kurye |
| Fiyat | Ücretsiz, uygulama içi satın alma yok |
| Reklam | Yok |
| Hedef kitle | 18 yaş ve üzeri |
| minSdk / targetSdk | 21 / .NET 10 MAUI varsayılanı — Play'in geçerli hedef API kuralına karşı doğrulayın |
| İletişim e-postası | **[DOLDURUN]** — herkese açık görünür |
| Web sitesi | `https://rota.solutions` |
| Gizlilik politikası | **[YAYINLAYIN]** — [`rota-privacy-policy.html`](rota-privacy-policy.html) |

**Hedef API seviyesi, gönderimin sessiz duvarıdır.** Play her yıl yeni yüklemeler için hedef API
seviyesini yükseltir ve altında kalan AAB'yi kabul etmez. Gönderimden önce Console'un istediği
seviyeyi okuyun; bu tablodaki bir sayıya güvenmeyin, çünkü tarih geçtikçe yanlışlaşır.

## İçerik derecelendirme anketi

Dürüst doldurun; sonradan düzeltilen bir derecelendirme, baştan doğru verilenden pahalıdır.

| Soru | Cevap | Neden |
| --- | --- | --- |
| Şiddet | Yok | |
| Cinsellik | Yok | |
| Küfür | Yok | |
| Kontrollü maddeler | Yok | |
| Kullanıcı üretimi içerik | **Evet, ama paylaşılmıyor** | Sürücü imza, fotoğraf ve serbest metin not giriyor. Bunlar yalnızca kendi şirketinin operasyon kaydına gider; başka kullanıcıya gösterilmez, herkese açık hiçbir yüzey yoktur. Sosyal özellik, mesajlaşma ve yorum yok |
| Konum paylaşımı | **Evet** | Konum sürücünün kendi şirketinin dispeçine iletilir |
| Dijital satın alma | Yok | |
| Reklam | Yok | |

Beklenen sonuç: **Herkes / PEGI 3**.

## Grafikler

| Varlık | Boyut | Dosya |
| --- | --- | --- |
| Uygulama ikonu | 512×512 PNG, alfa kanalı **yok** | `screenshots/play/play-icon-512.png` |
| Öne çıkan görsel | 1024×500 PNG | `screenshots/play/tr-feature.png` |
| Telefon ekran görüntüleri | en az 2, 1080×2160 | `screenshots/play/tr-phone-*.png` |
| Tablet ekran görüntüleri | isteğe bağlı, 1600×2560 | `screenshots/play/tr-tablet-*.png` |

Tablet görüntüsü yoksa Play kaydı **"tabletler için optimize edilmemiş"** diye işaretliyor. Uygulama
artık geniş ekranda içeriği ortalanmış bir sütuna sıkıştırdığına göre (`Controls/WideScreen.cs`) bu
etiketi taşımak için sebep yok — bir Android tablette dört kareyi çekmek yeterli.

`store/screenshots/make_marketing.py` üretir; ayrıntı [`screenshots/README.md`](screenshots/README.md).
