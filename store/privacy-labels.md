# Data safety (Play) ve App Privacy (App Store)

İki mağaza gizlilik formunun satır satır cevabı. **Rota Sürücü veri topluyor** — kimlik, konum,
fotoğraf ve iş kaydı sunucuya gidiyor. Bu, formu doldurmayı gerçek bir iş hâline getiriyor: burada
"hiçbir şey toplanmıyor" diyebileceğimiz bir kısayol yok ve uygulamayla çelişen bir bildirim, her
iki mağazada da kaldırma sebebi.

Aşağıdaki her satır kodda doğrulanabilir. Formu doldurmadan önce şunu çalıştırın; giden her isteğin
listesi budur:

```bash
grep -n "SendAsync\|PostAsJsonAsync\|MapPost\|MapGet" src/Rota.Mobile/Services/DriverApi.cs src/Rota.Mobile/Services/DriverSession.cs
```

Her iki formun da sorduğu tek soru şu: **cihazdan ne çıkıyor.** Uygulamanın yalnızca yerelde yazıp
okuduğu şey "toplanmış" sayılmaz; jeton bu yüzden aşağıda "toplanan" listesinde değil.

Bu dosya, uygulama bir ağ çağrısı kazandığında ya da kaybettiğinde **kodla aynı commit'te**
değişir. Yanı sıra [`rota-privacy-policy.html`](rota-privacy-policy.html) de. Formun uygulamayla
çelişmesi, uygulamanın kusurlu olmasından daha hızlı ceza alır.

---

## Cihazdan ne çıkıyor

| Veri | Nereden | Ne zaman |
| --- | --- | --- |
| E-posta ve parola | Giriş ekranı | `POST /login`, vardiya başında bir kez |
| Kesin konum (enlem/boylam, yön, hız, yükseklik) | GPS | `POST /driver/v1/location`, vardiya boyunca 30 saniyede bir — Android'de **arka planda ve ekran kapalıyken de**, iOS'ta yalnızca uygulama ön plandayken |
| Konum (tek seferlik) | GPS | Her durum geçişinde ve her barkod okutmada, o adımın parçası olarak |
| Teslim fotoğrafı | Kamera | `POST /driver/v1/tasks/{id}/proof?kind=photo` |
| İmza görüntüsü | Ekrana çizilen imza, PNG'ye alınıyor | `…/proof?kind=signature` |
| Serbest metin açıklama | Teslim kanıtı ekranındaki not alanı | Kanıtla birlikte |
| Barkod değeri | Kamera ya da elle giriş | `POST /driver/v1/tasks/{id}/scans` |
| Müsaitlik durumu | Görev listesindeki "Değiştir" | `POST /driver/v1/status` |
| İş adımı ve zamanı | Eylem düğmeleri | `POST /driver/v1/tasks/{id}/activity` |

Hepsi HTTPS üzerinden, yalnızca `api.rota.solutions`'a gidiyor. Üçüncü taraf hiçbir uç nokta yok.

### Cihazda kalan

| Saklanan | Nerede |
| --- | --- |
| Erişim jetonu, yenileme jetonu, son kullanma zamanı | `SecureStorage` — iOS'ta Keychain, Android'de Keystore |

Uygulamanın kendi veri dizininde başka bir şey tutulmuyor: iş listesi her açılışta sunucudan
geliyor, çevrimdışı bir kopya yok. Uygulama silindiğinde jeton da gidiyor.

### Toplanmayan

| Şey | Neden |
| --- | --- |
| Rehber, takvim, mikrofon, sağlık, hareket | Hiç istenmiyor; bu izinler manifestte yok |
| Fotoğraf galerisi | Yalnızca kamerayla çekim var; galeriye erişilmiyor (`MediaPicker.CapturePhotoAsync`) |
| Reklam kimliği | İstenmiyor. ATT istemi gösterilmiyor ve gösterilmemeli |
| Cihaz kimliği, kurulum kimliği | Yok |
| Çökme kaydı, analitik | Bağlı bir SDK yok. Apple ve Google'ın platform düzeyinde topladığı şey onların bildirimidir, bizim değil |
| Arka plan konumu | **Toplanıyor** — aşağıdaki "Arka plan konumu" bölümüne bakın. Bu satır eskiden "toplanmıyor" diyordu; sürüm 1.0 (build 2) ile değişti |

**Sürücünün adı ve telefonu, uygulama tarafından toplanmıyor** — sunucudan uygulamaya *geliyor*.
Bu kaydı şirket yöneticisi konsolda oluşturuyor. Formda "toplanıyor" işaretlemek, uygulamanın
yapmadığı bir şeyi beyan etmek olurdu; ama gizlilik politikasında bu ayrım yazılı, çünkü kullanıcı
açısından fark, verinin nereden geldiği değil, kimde durduğudur.

---

## Google Play — Data safety

### Uygulama kullanıcı verisi topluyor mu? **Evet.** Paylaşıyor mu? **Hayır.**

"Paylaşma", Play'in tanımıyla veriyi **başka bir şirkete** aktarmaktır. Burada veri, sürücünün kendi
işvereninin operasyon kaydına gidiyor; üçüncü bir şirkete aktarılmıyor, satılmıyor, reklam ya da
analitik için kullanılmıyor.

| Kategori | Tür | Toplanıyor | Paylaşılıyor | Zorunlu mu | Amaç |
| --- | --- | --- | --- | --- | --- |
| Personal info | Email address | Evet | Hayır | Zorunlu | App functionality, Account management |
| Location | Approximate location | Evet | Hayır | İsteğe bağlı | App functionality |
| Location | Precise location | Evet | Hayır | İsteğe bağlı | App functionality |
| Photos and videos | Photos | Evet | Hayır | İsteğe bağlı | App functionality |
| Messages | Other in-app messages | Evet | Hayır | İsteğe bağlı | App functionality |
| App activity | Other user-generated content | Evet | Hayır | İsteğe bağlı | App functionality |
| App activity | Other actions | Evet | Hayır | Zorunlu | App functionality |

Satırların gerekçesi:

* **Email address** — giriş için. Parola da gidiyor ama Play'in formunda parolanın ayrı bir satırı
  yok; "Email address" hesap kimlik bilgisini kapsıyor.
* **Approximate ve Precise location, ikisi de.** Manifest hem `ACCESS_FINE_LOCATION` hem
  `ACCESS_COARSE_LOCATION` istiyor. Kullanıcı Android'de "yaklaşık konum"u seçerse gönderilen
  koordinat kaba olur — yani ikisi de gidebiliyor. Yalnızca birini işaretlemek eksik beyan olurdu.
  **İsteğe bağlı**, çünkü izin reddedildiğinde uygulama çalışmaya devam ediyor.
* **Photos** — teslim fotoğrafı. Galeriye erişim yok, yalnızca o an çekilen kare.
* **Other in-app messages** — sürücüyle operasyon masası arasındaki yazışma (sürüm 1.0, build 2).
  Sohbet **kullanıcılar arası değil**: sürücü yalnızca kendi şirketinin operasyon masasıyla
  yazışıyor, başka bir sürücüyle değil. Mesaj silinmiyor ve düzenlenmiyor — kaydın değeri
  değiştirilemez olmasından geliyor ("sana saat üçte söylemiştim" tartışmasının kaydı).
* **Other user-generated content** — imza görüntüsü ve teslim notu. Notun içine teslim alan kişinin
  adı yazılabiliyor (alanın kendi örneği bunu söylüyor); yani bu satır, sürücünün kendi verisi
  olmayan bir kişisel veriyi de taşıyabiliyor. Politikada ayrıca yazılı.
* **Other actions** — iş adımı geçişleri ve barkod okutmaları. Bu bir kullanım analitiği değil,
  işin kaydı; ama cihazdan çıkan bir kullanıcı eylemi olduğu için formda yeri burası.

### Aktarımda şifreleniyor mu? **Evet.**

Tüm trafik HTTPS. Hata ayıklama derlemesinde sertifika doğrulaması gevşetiliyor
(`MauiProgram.cs`, `#if DEBUG`) — bu **yayın derlemesine girmiyor**; girerse bu satır da yanlış
olur. Gönderilen AAB/IPA'nın Release olduğunu doğrulayın.

### Kullanıcı verisinin silinmesini isteyebilir mi? **Evet — ama uygulama içinden değil.**

Hesap sürücüye ait değil, işverenine ait: uygulamada kayıt ekranı olmadığı gibi hesap silme de yok.
Bu, Play'in **hesap silme** politikasının kapsamına girmiyor, çünkü o politika "uygulama içinde
hesap açılmasına izin veren" uygulamalar için. Yine de forma **Evet** demeyi ve bir talep adresi
vermeyi öneriyoruz: konum ve fotoğraf toplayan bir uygulamanın buraya "Hayır" yazması, doğru olsa
bile kötü okunur ve bir inceleme sorusunu davet eder.

Verilecek adres: gizlilik politikasındaki iletişim bölümü (**[YAYINLAYIN]**). Talebin gerçek muhatabı
sürücünün işvereni; sayfa bunu açıkça söylemeli ve yönlendirmeli.

### Play'in bağımsız güvenlik denetimi (independent security review)

İsteğe bağlı bir rozet. Böyle bir denetim yaptırılmadıysa işaretlenmez.

---

## Play politikası — konum için belirgin açıklama (eklendi)

Play'in Kullanıcı Verileri politikası, konum verisi cihazdan çıkıyorsa **sistem izin diyaloğundan
önce** uygulamanın kendi ekranında bir açıklama göstermeyi zorunlu tutar. Açıklama, gizlilik
politikasına bağlantı vermekle olmaz; ekranda şunları söylemesi gerekir. `LocationConsentPage`
dördünü de ayrı başlık altında yazıyor:

| Politikanın istediği | Ekrandaki başlık |
| --- | --- |
| Hangi veri toplanıyor | **NE TOPLANIYOR** — enlem, boylam, yön, hız |
| Ne zaman / ön planda mı arka planda mı | **NE ZAMAN** — vardiya boyunca 30 saniyede bir; uygulama arka plandayken, başka bir uygulamadayken ve ekran kapalıyken de (bu satır Android metni; iOS'ta ekran toplamanın nerede durduğunu söylüyor) |
| Ne için kullanılıyor | **NE İÇİN** — dispeçin canlı haritası, müşterinin takibi, teslimat konumunun kaydı |
| Cihazdan çıkıp nereye gidiyor | **NEREYE GİDİYOR** — yalnızca sürücünün kendi şirketinin Rota hesabına |
| Kabul / ret seçeneği | **İzin ver** ve **Şimdi değil**, aynı boyutta iki düğme |

Sırayı kod garanti ediyor, ekranın varlığı değil: `LocationConsent.EnsureAsync`, açıklama kabul
edilmeden `Permissions.RequestAsync` çağırmıyor. Reddedilirse sistem diyaloğu hiç görünmüyor.

İki yan etki, ikisi de kasıtlı:

* **`LocationReader.TryReadAsync` artık izin istemiyor, yalnızca bakıyor.** Öncesinde "Teslim
  ettim"e basıldığı anda `Geolocation` çağrısı sistem diyaloğunu kendiliğinden açabiliyordu — hem
  açıklamayı atlıyor hem de izin istemek için mümkün olan en kötü anı seçiyordu (müşterinin kapısı).
* **Görev listesinde "Konum paylaşımı kapalı — Aç" uyarısı.** Reddeden sürücünün geri dönüş yolu.
  Olmasaydı yanlışlıkla yapılan tek dokunuş, dispeçin dayandığı özelliği kalıcı olarak kapatırdı.

Aynı ekran Apple tarafında da işe yarıyor: iOS izin metninden önce bağlamı vermek, "neden bu izin"
sorusunun incelemeye gelmesini engelliyor.

## Arka plan konumu

Sürüm 1.0 (build 2) ile eklendi. Öncesinde konum yalnızca uygulama önündeyken gidiyordu ve dispeçin
haritası, sürücü telefonu cebine koyduğu anda donuyordu — "canlı" harita, uygulamayı açık tutmayı
hatırlayan sürücülerin haritasıydı.

**İki mağazada da bu ayrı bir beyan ve ayrı bir gerekçe istiyor.**

| | Android | iOS |
| --- | --- | --- |
| İzin | `ACCESS_BACKGROUND_LOCATION` | **yok** — yalnızca `NSLocationWhenInUseUsageDescription` |
| Mekanizma | `FOREGROUND_SERVICE_LOCATION` tipli ön plan servisi (`LocationForegroundService`) | **yok** — arka plan takibi kaldırıldı (build 8) |
| Kullanıcı görüyor mu | Evet — kaldırılamayan bildirim (`SetOngoing`) | Konum gönderilirken durum çubuğundaki konum simgesi |

**iOS'ta arka plan konumu 1.0 (8) ile kaldırıldı.** App Review 1.0 (7) sürümünü **Guideline
2.5.4**'ten geri çevirdi: `UIBackgroundModes` içinde "location" bildiren bir uygulamada, çalışan ve
teslimat takibi **dışında** kalıcı konum gerektiren bir özellik bulunmadığı için. Apple bunun için
iki yol bırakıyor — sürücüye dönük kalıcı konum özelliği eklemek ya da uygulamayı Custom App
(Apple Business Manager) olarak dağıtmak. Karar ve gerekçe
[`app-review-notes.md`](app-review-notes.md) içinde; Android tarafı değişmedi.

**Android 13+ için bir ek: bildirim izni de çalışma zamanında isteniyor.** Manifestte
`POST_NOTIFICATIONS` bulunması yetmiyor; istenmediğinde izin verilmemiş sayılıyor ve ön plan
servisi çalışmaya devam ederken **kalıcı bildirimi gölgeye hiç düşmüyor**. Yani yukarıdaki
"kullanıcı görüyor mu" satırı, izin istenmediği sürece Android tarafında yanlış oluyordu: konum
arka planda toplanıyor, sürücünün bunu gösteren tek işareti ise görünmüyordu.

`LocationConsent.EnsureNotificationAsync` bu yüzden konum izninden hemen sonra, arka plan
izninden önce bildirim iznini de istiyor. Reddedilirse takip sürüyor ve görev listesi "Takip
bildirimi kapalı" uyarısını gösteriyor — çubuğa dokunmak Ayarlar'ı açıyor, çünkü sistem
reddedilen bildirim istemini bir daha göstermiyor.

**Gerekçe (formlara yazılacak):** Sürücünün işvereni, sevkiyatın nerede olduğunu vardiya boyunca
bilmek zorunda; bu uygulamanın var olma sebebi. Takip yalnızca sürücü giriş yaptığında başlıyor ve
çıkış yaptığında bitiyor — kişisel zamanı kapsamıyor.

**İzin reddedilebilir ve reddedilince uygulama çalışmaya devam ediyor.** Arka plan izni ayrı
isteniyor (`LocationConsent.EnsureBackgroundAsync`), en fazla bir kez soruluyor ve verilmezse takip
ön planla sınırlı kalıyor. Görev listesi bunu "Arka planda takip kapalı" uyarısıyla söylüyor: sürücü
izin verdiğini sanıp haritada donmamalı. **İkisi de yalnızca Android'de**; iOS'ta ne izin isteniyor
ne de uyarı gösteriliyor (`BackgroundLocation.IsSupported`).

**Play Console'da ayrıca doldurulacak:** Data safety formunda Precise location için "Collected in the
background" işaretlenmeli, ve arka plan konumu kullanan uygulamalar için istenen kısa video
gerekçesi (uygulamanın özelliği ve iznin neden gerektiği) yüklenmeli. Bu ikisi eksik kalırsa yayın
reddediliyor — kodun doğru olması yetmiyor.

**App Store Connect'te:** Location → Precise Location "Evet" olarak kalıyor — konum hâlâ toplanıyor,
yalnızca uygulama ön plandayken. App Privacy formunda değişen bir şey yok; Apple ön plan/arka plan
ayrımını formda sormuyor. Ayrım `Info.plist` metninde ve inceleme notlarında.

---

## App Store — App Privacy

Apple'ın formu her veri türü için üç şey soruyor: toplanıyor mu, **kullanıcıya bağlı mı**, ve
**izleme (tracking)** için mi kullanılıyor.

| Apple kategorisi | Tür | Toplanıyor | Kullanıcıya bağlı | İzleme | Amaç |
| --- | --- | --- | --- | --- | --- |
| Contact Info | Email Address | Evet | Evet | Hayır | App Functionality |
| Location | Precise Location | Evet | Evet | Hayır | App Functionality |
| User Content | Photos or Videos | Evet | Evet | Hayır | App Functionality |
| User Content | Customer Support | Evet | Evet | Hayır | App Functionality |
| User Content | Other User Content | Evet | Evet | Hayır | App Functionality |
| Identifiers | User ID | Evet | Evet | Hayır | App Functionality |

* **Hepsi "kullanıcıya bağlı".** Uygulama kimlik doğrulamalı; gönderilen her şey o sürücünün
  kaydına yazılıyor. "Bağlı değil" demek, anonim bir veri akışı iddia etmek olurdu.
* **İzleme: hiçbiri.** Reklam kimliği istenmiyor, üçüncü tarafa veri gitmiyor, veri simsarı yok.
  Bu yüzden App Tracking Transparency uygulanmıyor ve **uygulama ATT istemini göstermemeli**.
* **Usage Data → Product Interaction: hayır.** İş adımları ürün kullanım analitiği olarak
  toplanmıyor; operasyon kaydının kendisi. Play tarafında aynı veri "Other actions" satırına
  yazılıyor çünkü Play'in formunda karşılığı orası; iki formun farklı yerlere koyması çelişki değil,
  kategori farkı.
* **Diagnostics: hayır.** Bağlı bir çökme raporlayıcı yok.

### Privacy manifest (`PrivacyInfo.xcprivacy`)

`NSPrivacyAccessedAPITypes` altında dört girdi var: dosya damgası, açılış zamanı, disk alanı ve
**`NSPrivacyAccessedAPICategoryUserDefaults`**. Sonuncusu artık gerekli, çünkü `LocationConsent`
sürücünün konum açıklamasına verdiği cevabı `Preferences` ile saklıyor ve MAUI bunu iOS'ta
`NSUserDefaults`'a yazıyor. Gerekçe `CA92.1` — uygulamanın yalnızca kendi verisine erişmesi.

Geriye bir şey kalıyor:

* **`NSPrivacyCollectedDataTypes`** — dosyada henüz yok. Yukarıdaki App Privacy tablosunu buraya da
  yazmak, Connect'teki cevaplarla ikizlenmesini sağlar; Apple ikisinin çelişmesini sevmiyor.

`Info.plist`'teki tek amaç metinleri `NSCameraUsageDescription` ve
`NSLocationWhenInUseUsageDescription`. İkisi de neden gerektiğini yazıyor — Apple'ın boş ya da
genel geçen metinleri reddettiği yer burası.

---

## KVKK — mağaza formunda sorulmuyor ama sözleşmede sorulacak

Türkiye'de bu veri akışının iki tarafı var ve ayrımı politikada yazılı olmalı:

* **Veri sorumlusu — sürücünün işvereni.** Sürücü kaydını o açıyor, konumun ne kadar saklanacağına
  o karar veriyor, aydınlatma yükümlülüğü onun. Sürücünün çalışma saatleri içinde konumunun
  izlenmesi bir işveren uygulamasıdır ve dayanağı iş sözleşmesi ile meşru menfaattir.
* **Veri işleyen — Dakicksoft.** Platformu işletiyor, veriyi işverenin talimatıyla tutuyor.

Bunun pratik sonucu: sürücü "verimi silin" dediğinde muhatap işverenidir, biz değiliz. Gizlilik
politikası bunu açıkça söylemeli, yoksa hem sürücü yanlış kapıyı çalar hem de mağaza formundaki
"silme talebi" cevabı boşa düşer.

---

## Satın alma ve abonelik

Rota Sürücü ücretsiz, uygulama içi satın alma ve abonelik yok. Rota aboneliğini şirket web üzerinden
alıyor; sürücü uygulamasında satılan bir şey yok. Apple tarafında bu **3.1.3(b) Multiplatform /
Enterprise Services** kapsamıdır ve IAP eklenmesini gerektirmez. İleride uygulama içinde satılan bir
şey olursa bu dosya da, açıklamalar da aynı anda değişir.
