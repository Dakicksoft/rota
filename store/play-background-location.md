# Play Console — Konum izinleri beyanı (arka plan konumu)

Play Console → **App content → Sensitive app permissions → Location permissions** altındaki formun
cevapları. Form, `ACCESS_BACKGROUND_LOCATION` manifestte olduğu için çıkıyor ve doldurulmadan sürüm
yayına alınmıyor: manifestin ve kodun doğru olması yetmiyor.

Formun istediği üç şey var — **uygulamanın ana amacı**, **arka plana ihtiyaç duyan tek bir konum
özelliği** ve **o özelliği adım adım gösteren bir video**. Üçü de aşağıda.

Alanların 500 karakterlik sınırı boşlukları da sayıyor; `store/check-lengths.py` bu dosyayı da
ölçüyor.

**Dil:** metinler Türkçe, çünkü kaydın varsayılan dili Türkçe ve uygulama başka dil konuşmuyor.
Politika ekibi İngilizce isterse hazır çeviri bu dosyanın sonunda.

---

## Uygulamanın amacı — "Uygulamanızın ana amacı nedir?"

**Uygulamanın amacı** (≤500)

```
Rota Sürücü, lojistik şirketlerinin saha uygulamasıdır; sürücüler işverenlerinin açtığı hesapla giriş yapar, uygulamada kayıt ekranı yoktur. Sürücü kendisine atanan sevkiyatları görür (alım ve teslim adresi, planlanan saat, parça sayısı), parçaları barkodla doğrular, teslimde imza ve fotoğraf yükler, dispeçle yazışır. Şirketin dispeç merkezi de sevkiyatın nerede olduğunu vardiya boyunca canlı haritada izler. Uygulamanın amacı bu sahayı yönetmektir; tüketiciye açık bir uygulama değildir.
```

"Kayıt ekranı yoktur" cümlesi buraya bilerek konuyor: inceleme, giriş duvarının arkasındaki bir
uygulamada takıldığında ilk sorduğu şey bu oluyor ve cevabı App access formundaki demo hesabı.

## Konum erişimi — arka plana ihtiyaç duyan **tek** özellik

Form açıkça tek özellik istiyor: birden fazla varsa arka plan konumunu en çok kullanan seçilecek.
Burada seçilen özellik **canlı sevkiyat takibi**; diğer konum kullanımı (durum değişiminde ve barkod
okutmada alınan tek seferlik konum) ön planda oluyor, yani bu alana girmiyor.

**Konum erişimi** (≤500)

```
Özellik: vardiya boyunca canlı sevkiyat takibi. Sürücü giriş yaptığında uygulama konumu otuz saniyede bir yalnızca kendi şirketinin dispeç merkezine gönderir; dispeçin canlı haritası ve müşterinin sevkiyat takip sayfası bunu gösterir. Araç, sürücünün telefonu cebindeyken ve ekranı kapalıyken de yolda olduğu için konum arka planda gerekir; ön planla sınırlı kalsaydı harita uygulamayı açık tutmayan her sürücüde donardı. Takip çıkışta durur ve sürerken kaldırılamayan bir bildirimle görünür.
```

Formun kendi notu, açıklanan özelliğin **kullanıcılara gösterilen belirgin açıklamada da yer
almasını** istiyor. Yer alıyor: `Pages/LocationConsentPage.xaml` → "Ne için" başlığı aynı özelliği
aynı kelimelerle söylüyor. İkisinin farklı şeyler söylemesi, formun kendi içinde çelişmesi demek
olurdu.

---

## Video

Alan bir **YouTube bağlantısı** istiyor; dosya yüklenmiyor. Video herkese açık olmak zorunda değil,
**"Bağlantıya sahip olan herkes" (unlisted)** yeterli ve tercih edilir — mağaza sayfasında görünmez,
yalnızca inceleme açar. Bağlantı `youtu.be/...` ya da `youtube.com/watch?v=...` biçiminde olmalı;
Shorts bağlantısı ve gizli (private) video reddediliyor.

Videonun karşılaması gereken şey iki cümlede: **çalışma zamanı izin isteminden önce gösterilen
belirgin açıklama ekranı görünecek**, ve **arka plan konumunu kullanan özellik uygulamada
çalışırken gösterilecek**. Sesli anlatım istenmiyor; yazılı üst bant yeterli ve videonun sessiz
izleneceği varsayılmalı.

### Çekilmiş hâli

`store/screenshots/video/rota-arka-plan-konumu.mp4` — 1080×2784, **26 saniye**, 1,6 MB, sessiz.

İki adımda üretiliyor:

```bash
./store/record_location_video.sh        # ham kayıt  → store/screenshots/video/raw.mp4
python3 store/caption_video.py          # üst bantlar → rota-arka-plan-konumu.mp4
```

Öykünücüde çekiliyor, gerçek telefonda değil: kare tam 1080×2400 ve durum çubuğu gösteri modunda
(saat 09.41, tam pil, başka uygulamanın bildirimi yok) — video Google'a gidiyor, içinde başka
uygulamaların adı olmamalı.

Betik, çekimden önce konum onayını ve izinleri sıfırlıyor ama **oturuma dokunmuyor**: belirgin
açıklama ekranı yalnızca ilk kez çıktığı için sıfırlanmadan çekilen kayıtta izin ekranı hiç
görünmüyor, `pm clear` ise sürücüyü uygulamadan atıp kaydın başına parola tuşlamayı sokuyor.

### Sahneler

Zamanlar bitmiş videoda. Kaynak kesitleri ve altyazılar `store/video-scenes.tsv` içinde.

| # | Süre | Ekranda | Üst bant (TR/EN) |
| --- | --- | --- | --- |
| 1 | 0–3 sn | Görev listesi | Lojistik şirketlerinin sürücüleri için iş uygulaması |
| 2 | 3–8 sn | **Belirgin açıklama ekranı**, üst yarısı | Sistem izin isteminden ÖNCE: ne toplanıyor, ne zaman — arka planda ve ekran kapalıyken de |
| 3 | 8–13 sn | Aynı ekran, alt yarısı | Ne için, nereye gittiği ve reddedilebildiği |
| 4 | 13–15,5 sn | Sistem konum izni istemi | Ancak açıklama kabul edildikten sonra isteniyor |
| 5 | 15,5–17,7 sn | Bildirim izni istemi | Takibin görünür olması için |
| 6 | 17,7–21 sn | Ayarlar → "Her zaman izin ver" seçiliyor | Arka plan izni ayrıca isteniyor |
| 7 | 21–26 sn | Ana ekran, bildirim gölgesi: "Vardiya açık — Konumunuz dispeçe iletiliyor" | Uygulama arka plandayken takip sürüyor ve kaldırılamayan bir bildirimle görünüyor |

Sahne 2 ve 3 kasten uzun ve açıklama ekranını ikiye bölüyor. Bir saniyede geçilseydi video, izin
isteminden önce bir ekran gösterildiğini kanıtlar ama **ne yazdığını** kanıtlamazdı — formun saydığı
şey metnin kendisi.

**Sahne 7 videoyu tamamlayan kare.** 1–6 arası uygulamanın ne sorduğunu gösteriyor, 7 ise izin
verildikten sonra ne olduğunu: takip sürüyor ve sürücü bunu görüyor. O olmadan video "izin
istiyoruz" diyor, "izin şuna yarıyor" demiyor.

**Dispeçin canlı haritası videoda yok.** Konsol ekranı sürücü uygulamasının dışında ve gerçek
müşteri kayıtları taşıyor; mağazaya giden bir videoya girmesi geri alınamaz. Özelliğin ne olduğu
yukarıdaki "Konum erişimi" metninde yazılı, videonun kanıtladığı şey ise iznin nasıl istendiği —
formun sorduğu da bu.

### Üst bantlar iki dilli

Ekrandaki her şey Türkçe, çünkü uygulama Türkçe. Bant ayrıca İngilizce satır taşıyor: politikayı
inceleyen ekip metni İngilizce okuyor ve Türkçe arayüzün ne dediğini başka türlü bilemiyor.

Bant videonun üstüne binmiyor, karenin üstüne ekleniyor (1080×2400 → 1080×2784). Açıklama ekranının
bir köşesini kapatan bant, videoyu tam da kanıtlaması gereken yerde eksik bırakırdı.

### Yükledikten sonra

Bağlantı üç yere aynı anda giriyor; biri unutulursa formlar birbiriyle çelişir:

1. Bu formdaki **Video talimatları** alanı.
2. `store/app-review-notes.md` — aynı bağlantı, incelemenin sorusuna hazır cevap olarak.
3. Bu dosyanın altındaki kayıt (aşağıda), sonraki sürümde yeniden çekilmesi gerekip gerekmediği
   anlaşılsın diye.

| Alan | Değer |
| --- | --- |
| YouTube bağlantısı | **[YÜKLEYİN]** |
| Görünürlük | Bağlantıya sahip olan herkes (unlisted) |
| Çekildiği sürüm | 1.0 (build 2) |

**Video, konum akışı değiştiğinde yeniden çekilir.** Açıklama ekranının metni ya da izin sırası
değişirse eskisi, uygulamanın artık göstermediği bir ekranı gösteriyor olur — inceleme bunu
uyuşmazlık olarak okuyor.

---

## Aynı gönderimde tutarlı kalması gereken üç yer

Bu formu doldurmak tek başına yetmiyor; aşağıdakiler birbiriyle çelişirse yayın reddediliyor.

| Nerede | Ne yazmalı |
| --- | --- |
| Data safety → Location → Precise location | **Collected in the background** işaretli |
| Belirgin açıklama ekranı (`LocationConsentPage`) | Formda anlatılan özelliğin aynısı |
| Gizlilik politikası | Arka planda konum toplandığı ve nereye gittiği yazılı |

Ayrıntı: [`privacy-labels.md`](privacy-labels.md) → "Arka plan konumu".

---

## İngilizce çeviri (politika ekibi isterse)

Türkçe metinler asıl; bunlar yalnızca istendiğinde yapıştırılmak için. İkisi de 500 karakterin
altında.

**App purpose (EN)** (≤500)

```
Rota Sürücü is a field app for logistics companies' drivers. Drivers sign in with an account created by their employer; the app has no sign-up screen. A driver sees the shipments assigned to them (pickup and delivery address, scheduled time, piece count), verifies pieces by barcode, uploads a signature and photo as proof of delivery, and messages dispatch. The company's dispatch desk follows where each shipment is on a live map during the shift. It is a business app, not a consumer app.
```

**Location access (EN)** (≤500)

```
Feature: live shipment tracking during a shift. Once the driver signs in, the app sends its location every 30 seconds to the driver's own company dispatch desk; the dispatcher's live map and the customer's shipment tracking page display it. The vehicle is on the road while the phone is in the driver's pocket and the screen is off, so location is needed in the background; limited to the foreground, the map would freeze for every driver who doesn't keep the app open. Tracking stops at sign-out.
```
