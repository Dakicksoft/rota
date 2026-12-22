# Rota Sürücü — mağaza gönderim dosyaları

App Store ve Google Play kayıtları için metin, form cevapları ve grafikler. Uygulama:
**Rota Sürücü**, `com.mebasoft.rota`, `src/Rota.Mobile` (.NET MAUI), **yalnızca Türkçe**,
iPhone + iPad.

| Dosya | Ne için |
| --- | --- |
| [`app-store-listing.md`](app-store-listing.md) | App Store Connect'e yapıştırılacak metinler ve kayıt bilgileri |
| [`google-play-listing.md`](google-play-listing.md) | Play Console'a yapıştırılacak metinler, içerik derecelendirme anketi |
| [`app-review-notes.md`](app-review-notes.md) | Apple'ın App Review Notes alanı ve Play'in App access alanı (İngilizce) |
| [`privacy-labels.md`](privacy-labels.md) | Data safety ve App Privacy formlarının satır satır cevabı |
| [`rota-privacy-policy.html`](rota-privacy-policy.html) | Yayımlanacak gizlilik politikası sayfası |
| [`check-lengths.py`](check-lengths.py) | Her metin alanını kendi karakter sınırına karşı ölçer |
| [`screenshots/`](screenshots/README.md) | Panel üretimi, yakalama betikleri, varlık denetimi |

```bash
python3 store/check-lengths.py
python3 store/screenshots/make_marketing.py
python3 store/screenshots/check_assets.py
```

---

## Gönderim öncesi: kapatılmadan olmaz

Bunlar metin işi değil. Bu hâlleriyle gönderilirse iki mağaza da geri çevirir.

### 1. İnceleme hesabı yok

Uygulama giriş duvarının arkasında ve içinde kayıt ekranı yok. Her iki mağaza da çalışan bir demo
hesabı istiyor ve **hesapta görülecek iş olmalı** — boş bir görev listesi, inceleyen için çalışmayan
bir uygulamadan ayırt edilemez. Ayrıntı [`app-review-notes.md`](app-review-notes.md).

### 2. Gizlilik politikası yayımlanmamış

[`rota-privacy-policy.html`](rota-privacy-policy.html) hazır ama içinde sarı ile işaretlenmiş
doldurulacak alanlar var: şirketin tam unvanı, adres, KVKK iletişim adresi, saklama süreleri,
barındırma ülkesi. Sayfa giriş istemeden, yönlendirmesiz ve JavaScript kapalıyken de açılmalı;
adresi bir robot çekiyor.

### 3. Ekran görüntüleri çekilmemiş

`make_marketing.py` şu an yalnızca öne çıkan görseli ve ikonu üretiyor; dört panel × iki cihaz
sınıfı gerçek yakalama bekliyor. Yakalama için çalışan bir API ve iş atanmış bir sürücü hesabı
gerekiyor — [`screenshots/README.md`](screenshots/README.md).

---

## Kapatılanlar

### Sunucu adresi ✅

`MauiProgram.ApiBaseUrl` üretim adresine (`https://api.rota.solutions`) bakıyor ve öykünücü dalı
(`10.0.2.2`) artık `#if DEBUG` içinde. Bu ikincisi kozmetik değil: `DeviceType.Virtual` bir çalışma
zamanı kontrolü, yani dal yayın derlemesinde kalsaydı paket bir öykünücüde açıldığında
`10.0.2.2`'ye gitmeye çalışırdı — ve mağaza incelemesi çoğu zaman tam olarak orada çalışıyor.

Derlenmiş ikilide doğrulanabilir; Release'de yalnızca üretim adresi kalmalı:

```bash
python3 -c "d=open('src/Rota.Mobile/bin/Release/net10.0-ios/iossimulator-arm64/Rota.Mobile.dll','rb').read(); [print(p, d.count(p.encode('utf-16-le'))) for p in ('10.0.2.2','localhost:7342','api.rota.solutions')]"
```

Aynı dosyadaki `#if DEBUG` sertifika gevşetmesi de yayın derlemesine girmiyor; girseydi
[`privacy-labels.md`](privacy-labels.md) içindeki "aktarımda şifreleniyor" cevabı yanlış olurdu.

### Play — konum için belirgin açıklama ekranı ✅

Play'in Kullanıcı Verileri politikası, konum cihazdan çıkıyorsa **sistem diyaloğundan önce**
uygulama içinde bir açıklama ekranı zorunlu tutuyor. Eklendi:

* `Pages/LocationConsentPage.xaml` — hangi veri, ne zaman, ne için, nereye gittiği ve reddedilirse
  ne olduğu; dördü de ayrı başlıklarda. Android'de "İzin ver" ve "Şimdi değil" aynı boyutta;
  iOS'ta tek düğme ("Devam") ve ardından sistem istemi — bkz. aşağıdaki 5.1.1(iv) maddesi.
* `Services/LocationConsent.cs` — sırayı garanti ediyor: açıklama kabul edilmeden sistem izni
  **istenmiyor**. Cevap `Preferences` içinde saklanıyor.
* `LocationReader.TryReadAsync` artık izin **istemiyor**, yalnızca bakıyor. Öncesinde "Teslim
  ettim"e basıldığı anda sistem diyaloğu açılabiliyordu — hem açıklamayı atlıyor hem de izin
  istemek için mümkün olan en kötü anı seçiyordu.
* Görev listesinde "Konum paylaşımı kapalı — Aç" uyarısı: yanlışlıkla reddeden sürücünün geri
  dönüş yolu. Olmasaydı tek dokunuş, canlı takibi kalıcı olarak kapatırdı.
* `PrivacyInfo.xcprivacy` içinde `NSPrivacyAccessedAPICategoryUserDefaults` açıldı — `Preferences`
  iOS'ta `NSUserDefaults` kullanıyor.

### App Store reddi — 5.1.1(iv), 2.1(a) ve 2.5.4 ✅

1.0 (5) 17 Ağustos 2026'da iki maddeden, 1.0 (7) 19 Ağustos 2026'da bir maddeden geri geldi.
Üçünün de karşılığı yapıldı; gönderimden önce yapılacaklar her maddenin sonunda.

**5.1.1(iv) — açıklama ekranı izin istemini yönlendiriyor.** İki ayrı itiraz vardı: düğmenin "İzin
ver" yazması (karar burada veriliyormuş gibi görünüyor) ve "Şimdi değil"in istemi hiç göstermeden
ekranı kapatabilmesi. Apple'ın kuralı, kendi açıklamamızdan sonra **her hâlükârda** sistem istemine
varılması. iOS'ta artık tek düğme var ("Devam") ve sonu sistem istemi; ret orada veriliyor.
Android'de iki düğme duruyor — Play'in beklentisi farklı ve arka plan konumu beyanıyla gönderilen
tanıtım videosu o ekranı gösteriyor. Ayrım `LocationConsentPage.xaml` içinde `OnPlatform` ile,
gerekçesi de orada. Yan etkisi: iOS'ta "reddedildi" bilgisi artık uygulamada hiç oluşmuyor, bu
yüzden görev listesindeki uyarı çubuğu `LocationConsent.IsRefused` yerine sistemin o anki cevabına
bakıyor — yoksa izni sistem isteminde reddeden sürücü hiçbir uyarı görmezdi.

**2.1(a) — okutacak bir barkod istediler.** `store/demo-barcode.py` üretiyor, `app-review-notes.md`
içindeki "Demo barkodu" bölümü anlatıyor. Gönderimden önce iki iş: görseli Connect'te **App Review
Information → Attachment** alanına yükleyin ve demo hesabının işinde `RT-DEMO-0001` barkodlu bir
koli bulunduğundan emin olun.

**2.5.4 — arka plan konumu (19 Ağustos 2026, build 7).** Apple, `UIBackgroundModes`'ta "location"
bildiren bir uygulamada çalışan ve teslimat takibi dışında kalıcı konum gerektiren bir özellik
bulunmadığını söyledi; çalışan takibi için arka plan konumu App Store dağıtımında kabul edilmiyor.
**Build 8 ile iOS'tan kaldırıldı**: anahtar, `NSLocationAlways*` açıklamaları ve arka planda konum
yöneticisini ayakta tutan kod gitti, "Her Zaman" izni hiç istenmiyor. iOS'ta takip artık ön planla
sınırlı; Android değişmedi (Play beyanla kabul ediyor). Kalıcı takip isteyen kurumsal müşteriler
için yol Custom App (Apple Business Manager) dağıtımı — karar kaydı ve seçenekler
[`app-review-notes.md`](app-review-notes.md) içinde.

### iPad ✅ — destekleniyor

`UIDeviceFamily` `1` ve `2` kalıyor. Bunun iki sonucu vardı ve ikisi de karşılandı:

* **Düzen.** Sayfalar iPad'de ekranın tamamına yayılıyordu; 13 inçlik ekranda giriş düğmesi bir
  metrelik amber şeride dönüşüyordu — Guideline 4.0'ın tarifi. `Controls/WideScreen.cs` artık
  içeriği ortalanmış bir sütuna sıkıştırıyor (form 420, liste ve detay 640 puan). Ölçü pencereden
  okunuyor, cihaz türünden değil: iPad çoklu görevde pencere 320 puana kadar iniyor.
  iPad Pro 13" simülatöründe doğrulandı.
* **Ekran görüntüsü.** Connect 13" (2064×2752) seti isteyecek ve bu set **gerçek iPad
  yakalamasından** üretiliyor; `make_marketing.py`, `ipad/` klasörü boşsa paneli uydurmuyor.

---

## Spoilarm'dan devralınmayan şey

Bu klasördeki kalıp Spoilarm'dan geliyor ama tek bir şey aynen taşınamaz: **gizlilik hikâyesi.**

Spoilarm hiçbir ağ isteği yapmıyordu; Android sürümü `INTERNET` iznini bile bildirmiyordu ve iki
mağaza formunun cevabı da tek kelimeydi: "veri toplanmıyor". Rota Sürücü'nün varlık sebebi ağ:
konum, fotoğraf, imza ve iş kaydı sunucuya gidiyor. Bu yüzden `privacy-labels.md` bir hatırlama
alıştırması değil, doldurulması gereken gerçek bir form; gizlilik politikası da kısa değil.

oradan kopyalanmamalı.
