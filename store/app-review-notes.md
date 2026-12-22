# App Review — 1.0 (7) reddi ve yapılacaklar

Apple 1.0 (7) sürümünü tek maddeden geri çevirdi (19 Ağustos 2026, Submission ID
`6dc962e6-4f77-410c-a90b-89ab15cb9bed`).

| Madde | Apple ne dedi | Durum |
| --- | --- | --- |
| 2.5.4 | `UIBackgroundModes`'ta "location" var ama çalışan/teslimat takibi dışında kalıcı konum gerektiren bir özellik yok; arka plan konumunu yalnızca çalışan takibi için kullanmak uygun değil | **Kodda çözüldü** — build 8, arka plan konumu iOS'tan kaldırıldı |

Önceki turun iki maddesi (5.1.1(iv) izin ekranı, 2.1 demo video) kapandı; bu turda tekrarlanmadı.

Build 1.0 (9) yüklemede ayrıca **ITMS-90683** uyarısı aldı — bir kural maddesi değil, Apple'ın
yükleme taraması. Build 10'da çözüldü; ne olduğu ve yüklemeden önceki kontrolü Adım 2'de.

---

## Karar: iOS'ta arka plan konumu kaldırıldı

Bu bir metin sorunu değildi, bu yüzden metinle çözülmedi. İnceleme notlarında uygulamanın ne
yaptığını biz yazmıştık — "putting the driver on the dispatcher's live map ... backgrounded or
screen off" — ve 2.5.4'ün yasakladığı şey tam olarak bu. Aynı gerekçeyi yeniden yazmak ikinci bir
ret demekti.

Apple üç yol bırakıyor; seçilen birincisi:

1. **Arka plan konumunu kaldırmak** (yapıldı). iOS'ta takip uygulama ön plandayken sürüyor; sürücü
   telefonu cebine koyduğunda dispeçin gördüğü konum donuyor. Teslimat adımlarının konumu
   kaybolmuyor: durum geçişleri konumu ayrıca ve tek seferlik okuyor (`LocationReader`).
2. **Custom App (Apple Business Manager) dağıtımı.** Arka plan takibi korunur, uygulama App
   Store'da listelenmez ve her müşteri şirketin ABM hesabı açması gerekir. Kalıcı canlı takip
   isteyen kurumsal müşteriler için yol bu; dağıtım tipi app kaydı oluşturulurken seçildiği için
   ayrı bir bundle ID ister. **Unlisted App Distribution bunu çözmez** — o da normal App Store
   uygulaması sayılır, 2.5.4 aynen geçerlidir.
3. **Sürücüye dönük kalıcı konum özelliği eklemek** (uygulama içi navigasyon, kilometre günlüğü,
   güvenlik check-in) ve yeni bir ekran kaydıyla itiraz etmek. Haftalarca iş, sonucu belirsiz.

**Android değişmedi.** Play arka plan konumunu beyanla kabul ediyor ve beyan verilmiş durumda
([`play-background-location.md`](play-background-location.md)). İki platformun davranışı bilerek
farklı; metinleri de öyle.

### Build 8'de değişenler

| Dosya | Değişiklik |
| --- | --- |
| `Platforms/iOS/Info.plist` | `UIBackgroundModes`, `NSLocationAlwaysAndWhenInUseUsageDescription`, `NSLocationAlwaysUsageDescription` kaldırıldı; kalan tek konum anahtarı `NSLocationWhenInUseUsageDescription` |
| `Services/BackgroundLocation.cs` | iOS dalı (`CLLocationManager` + `AllowsBackgroundLocationUpdates`) tamamen kaldırıldı; `IsSupported` yalnızca Android'de `true` |
| `Services/LocationConsent.cs` | iOS'ta "Her Zaman" izni hiç istenmiyor |
| `Pages/TasksPage.xaml.cs` | "Arka planda takip kapalı" uyarısı yalnızca Android'de |
| `Pages/LocationConsentPage.xaml` | Açıklama metni platforma göre ayrıştı: iOS'ta toplamanın nerede **durduğunu** anlatıyor |
| `store/app-store-listing.md`, `store/privacy-labels.md` | Arka plan iddiaları iOS için kaldırıldı |

Cihazda doğrulandı (iPhone 17 Pro Max simülatörü, temiz kurulum): açıklama ekranı → tek "Devam"
düğmesi → **tek** sistem istemi ("Uygulamayı Kullanırken") → görev listesi. "Her Zaman" istemi
gelmiyor, görev listesinde arka plan uyarısı çıkmıyor.

---

## Adım 1 — Demo hesabındaki işleri geri aç

**Bunu atlamayın: her turda tekrarlanır.** İnceleyen işleri ilerletip kapatıyor ve görev listesi ucu
kapalı işleri döndürmüyor; bir sonraki inceleyen bomboş bir uygulama görürse 2.1'den ret gelir.

Önce bakın — kaç iş açık:

```sql
SELECT o.public_id, o.status, o.scheduled_at, p.barcode
FROM orders o JOIN parcels p ON p.payload_id = o.payload_id AND p.deleted IS NULL
WHERE o.driver_assigned_id = '019ffca1-1c7f-7808-991f-7ade8342a181'
  AND o.status NOT IN ('completed','canceled');
```

Üç satır dönmüyorsa üç işi geri açın:

```sql
UPDATE orders SET status='dispatched', started=false, started_at=NULL,
  scheduled_at = now() + (CASE public_id
    WHEN 'order_sp6l2s4l' THEN interval '2 days'
    WHEN 'order_nrcg30xt' THEN interval '3 days'
    ELSE interval '4 days' END),
  last_modified = now()
WHERE public_id IN ('order_sp6l2s4l','order_nrcg30xt','order_8gbhxtfi');
```

Üçünün kolisine demo barkodunu yazın:

```sql
UPDATE parcels SET barcode='RT-DEMO-0001', last_modified=now()
WHERE deleted IS NULL AND payload_id IN
  (SELECT payload_id FROM orders
   WHERE public_id IN ('order_sp6l2s4l','order_nrcg30xt','order_8gbhxtfi'));
```

Eski başarılı okutmaları silin — yoksa inceleyen barkodu okuttuğunda "Doğrulandı" değil
**"Zaten okutulmuş"** görür (`ScanVerifier` aynı koliyi ikinci kez mükerrer sayıyor):

```sql
DELETE FROM parcel_scans
WHERE result='Matched'
  AND order_id IN (SELECT id FROM orders WHERE public_id IN
    ('order_sp6l2s4l','order_nrcg30xt','order_8gbhxtfi'));
```

Son olarak uygulamaya demo hesapla bir kez girin: "Görevlerim"de üç iş görünmeli. Bu aynı zamanda
parolanın hâlâ geçerli olduğunu doğrular.

**`order_osp1fwaq`'a dokunmayın.** Üzerinde beş teslim kanıtı var; geri açılırsa inceleyen, teslim
edilmiş görünen tuhaf bir işle karşılaşır.

**Yeni iş gerekirse SQL yazmayın.** Sipariş grafiği (payload, duraklar, koliler, numara dizileri)
uygulama katmanında kuruluyor. Konsoldaki "Yeni sipariş" ekranını kullanın — koli barkodu alanı
orada var — ya da `POST /int/v1/orders` + `POST /int/v1/orders/{id}/assign`.

---

## Adım 2 — Build 1.0 (8)'i yükle

`ApplicationVersion` zaten 8. Release arşivini alıp App Store Connect'e yükleyin.

Yüklemeden önce **arşivin içindeki Info.plist'i açıp bakın**: `UIBackgroundModes` bulunmamalı.

```bash
plutil -p "$(ls -d ~/Library/Developer/Xcode/Archives/*/*.xcarchive | tail -1)/Products/Applications/Rota Sürücü.app/Info.plist" | grep -i "background\|location"
```

Yalnızca `NSLocationWhenInUseUsageDescription` satırı dönmeli. `UIBackgroundModes` görüyorsanız eski
binary'yi arşivliyorsunuz ve gönderim aynı maddeden geri gelir.

### İkilinin içine de bakın — ITMS-90683

Info.plist temiz olsa bile yetmiyor. Build 1.0 (9) yüklendiğinde Apple şu uyarıyı gönderdi:

> Missing purpose string in Info.plist … should contain a `NSLocationAlwaysAndWhenInUseUsageDescription`
> key with a user-facing purpose string.

Tarama Info.plist'i değil **ikiliyi** okuyor: derlemede `requestAlwaysAuthorization` selector'ü
duruyordu. Kaynağı `LocationConsent`'teki iki `Permissions.LocationAlways` başvurusuydu. Çalışma
zamanında iOS'ta hiçbiri çalışmıyordu (`BackgroundLocation.IsSupported` false), ama satırların
derlemede bulunması yetiyor: bağlayıcı MAUI'nin `LocationAlways`'ini, o da
`CLLocationManager.RequestAlwaysAuthorization`'ı ikilide tutuyor.

**Çözüm anahtarı geri koymak değildi.** İnceleyene "NSLocationAlways* açıklamaları bu derlemede yok"
diye yazdık; anahtarı geri koymak o cümleyi yalanlardı. Build 10'da başvurular `#if ANDROID` içine
alındı — Android tarafı aynen çalışıyor, iOS ikilisinde API hiç yok.

```bash
strings -a "src/Rota.Mobile/bin/Release/net10.0-ios/ios-arm64/Rota.Mobile.app/Rota.Mobile" \
  | grep -iE "requestAlwaysAuthorization|allowsBackgroundLocationUpdates"
```

Hiçbir şey dönmemeli. Aynı komut `requestWhenInUseAuthorization` için **dönmeli** — kullanılan izin
o; boş çıkarsa yanlış hedefi ya da derlenmemiş bir çıktıyı okuyorsunuz.

---

## Adım 3 — Yeni demo videoyu çek

**Eski video artık geçersiz** — arka planda takibin sürdüğünü gösteriyordu ve build 8 bunu
yapmıyor. Aynı bağlantıyı vermek, binary'nin yapmadığı bir şeyi kanıt diye sunmak olurdu.

**Fiziksel bir iPhone'da**, iOS'un kendi ekran kaydıyla. Simülatör kaydı kabul edilmiyor.
**Kayıttan önce uygulamayı silip yeniden kurun** — açıklama ekranı ve izin istemi yalnızca ilk
kurulumda çıkıyor.

Tek kesintisiz kayıt, bu sırayla:

1. **Ana ekran**, ikona dokunuş. Kayıt uygulamanın içinden başlarsa video yeniden istenir.
2. Giriş ekranı ve giriş.
3. **Konum açıklama ekranı** — yavaşça en alta kaydırın, metin okunacak kadar dursun.
4. **"Devam" → iOS konum istemi.** "Uygulamayı Kullanırken"i seçin. **Başka istem gelmiyor**;
   videonun bu turda göstermesi gereken şey de bu.
5. Görev listesi ve bir işin detayı.
6. "Barkod okut" — kamera izni istemi burada çıkıyor, kesmeyin — ve ekteki barkodun okutulması.
7. "Teslim ettim" → imza, fotoğraf, onay; listeye dönüş ve durumun değişmiş olması.

Dispeç konsolunun haritası videoya girecekse **yalnızca demo şirketin verisiyle** girsin; gerçek
müşteri kayıtları taşıyan bir ekran, mağazaya giden videoda geri alınamaz.

---

## Adım 4 — Videoyu yükle

Bağlantıyı açan kişi **giriş yapmadan** izleyebilmeli. YouTube "unlisted" ya da bağlantıya sahip
herkese açık Drive/Dropbox uygun; **private bağlantı verilmemiş video sayılır.**

Bağlantıyı bloğun 11. maddesindeki `[FILL IN: link]` yerine yazın. YouTube'u tercih edin: Notes
alanında sınırlı yer kaldı, uzun bir Drive bağlantısı sığmayabilir. Ölçmek için
`python3 store/check-lengths.py`.

---

## Adım 5 — Barkod ekini hazırla

```bash
python3 store/demo-barcode.py
```

`store/demo-barcode.png` üretiyor: aynı değeri (`RT-DEMO-0001`) taşıyan bir Code 128 ve bir QR.
Dosya yazılmadan önce ZXing ile geri okunuyor, yani gönderilen etiketin okunduğu doğrulanmış
oluyor. Connect'te **App Review Information → Attachment** alanına yükleyin.

Barkodu değiştirirseniz (`python3 store/demo-barcode.py TR-123456`) adım 1'deki SQL'i ve bloğun
3(e) maddesini de aynı anda güncelleyin.

---

## Adım 6 — Connect'i doldur ve gönder

1. **Açıklama metnini güncelleyin.** Connect'teki mevcut açıklama hâlâ arka planda takipten söz
   ediyor; binary'nin yapmadığı bir şeyi anlatan metin tek başına ret sebebi. Güncel hâli
   [`app-store-listing.md`](app-store-listing.md) içindeki "Açıklama" bloğu — **KONUM** paragrafı ve
   **GEREKENLER** listesindeki konum maddesi değişti.
2. **App Review Information → Notes**: aşağıdaki bloğu yapıştırın. Yapıştırmadan önce
   `[FILL IN: link]` dolu olmalı, 10. maddedeki cihaz gerçekten test ettiğiniz cihaz olmalı.
3. **Attachment**: `store/demo-barcode.png`.
4. Build 1.0 (8)'i sürüme bağlayın.
5. Rette gelen mesaja **App Store Connect'ten cevap yazın** (aşağıdaki taslak).
6. **Resubmit.**

Cevap taslağı:

```
Hello, and thank you for the clear explanation.

Guideline 2.5.4: we have removed background location from the app entirely. Build 1.0 (8) no longer declares the UIBackgroundModes key, no longer contains the NSLocationAlwaysAndWhenInUse/NSLocationAlways usage descriptions, and never requests Always authorisation. The only location key left is NSLocationWhenInUseUsageDescription.

Location is now reported only while the app is in the foreground, plus a single reading at each delivery step (departure, delivery) so that the proof of delivery records where it happened. We understand that using background location solely to track employees is not appropriate for App Store distribution, and we are not asking for that entitlement.

The App Store description and the in-app disclosure screen have been updated to match: neither mentions background collection any more. A new demo video recorded on a physical iPhone is linked in the Notes field; it shows that only the "When In Use" prompt appears.
```

---

## Yapıştırılacak blok

Bu blok **App Store Connect → Version → App Review Information → Notes** alanına gider.
**İngilizce**, çünkü kullanıcıya değil inceleme ekibine gidiyor; Türkçe yazılan bir not
cevaplanmamış not sayılır. Alanın **4000 karakter sınırı** var ve aşan yapıştırma sessizce
kesilir — `python3 store/check-lengths.py` bunu ölçüyor.

Göndermeden önce doldurulacaklar: 2. maddede demo hesabı doğrulayın, 10. maddede gerçek test
cihazı, 11. maddede video bağlantısı.

```
Rota Surucu is the driver companion for Rota, a logistics platform sold to freight companies in Turkey. It cannot be used without an employer-issued account.

THE USER INTERFACE IS IN TURKISH ONLY. Screen names are glossed below.

1. PURPOSE / AUDIENCE
Dispatchers assign delivery and pickup jobs in the web console; this app is how a driver sees them, advances them and files proof of delivery. Free, no in-app purchase, no ads: the subscription is bought by the company on the web (Guideline 3.1.3(b)).

2. DEMO ACCOUNT (the app has no sign-up)
   Email: <demo-hesap-e-postasi>
   Password:  <demo-hesap-parolasi>
The account has jobs assigned, one of them requiring proof of delivery.

3. TYPICAL FLOW
a) Launch. The sign-in screen appears ("Giris yap").
b) Sign in. Before iOS asks for location, the app shows its own disclosure screen - what is collected, when, why, where it goes. Its single button, "Devam" (Continue), always leads straight to the iOS prompt; the decision is made there. Denying leaves everything but live tracking working, and the job list shows a banner that opens Settings.
c) The job list ("Gorevlerim"): job number, status badge, pickup ("Alim") and dropoff ("Teslim") addresses, time, parcel count.
d) Tap a card to open the job. The bottom buttons are the currently possible steps - typically "Yola ciktim" (on my way) and "Teslim ettim" (delivered).
e) "Barkod okut" opens the camera scanner. A demo label is attached under App Review Information > Attachment; its Code 128 and QR both read RT-DEMO-0001, a parcel on every open job of this account, so whichever job is open the app answers "Dogrulandi" (verified). The value can also be typed in. A code matching no parcel reads "Taninmayan barkod" (unknown barcode) - expected, not a bug.
f) "Teslim ettim" on a job requiring proof opens the proof screen: sign in the white box, optionally add a photo and note, confirm.

4. EXTERNAL SERVICES
Only our own API at https://api.rota.solutions over HTTPS. No analytics, ads or crash-reporting SDK; barcode decoding (ZXing) runs on device. No advertising identifier, so ATT does not apply.

5. PERMISSIONS
Camera - scanning parcel barcodes and taking a delivery photo. Optional: barcodes can be typed.
Location, WHEN IN USE ONLY - recording where a delivery happened and showing the driver on the dispatcher's map while the app is open. Optional; the app works without it.
No contacts, calendar, photo library, microphone, motion or health access.

6. GUIDELINE 2.5.4 - RESOLVED IN THIS BUILD
Build 1.0 (7) declared UIBackgroundModes "location". Build 1.0 (8) does not: that key, the NSLocationAlways* descriptions and the code that kept a location manager alive in the background were all removed, and Always authorisation is never requested. Location is sent only while the app is in the foreground, plus one reading at each delivery step so the proof of delivery records where it happened. The description and the disclosure screen no longer mention background collection.

7. USER CONTENT
Drivers submit a signature image, a delivery photo, a short note and messages to their employer's dispatch desk ("Mesajlar"), into that employer's record only. Nothing public and no user-to-user surface, so Guideline 1.2 does not apply.

8. ACCOUNTS AND DELETION
The app creates no accounts, so Guideline 5.1.1(v) in-app deletion does not apply. Accounts belong to the employer and are disabled by its administrator; the privacy policy gives a contact for data requests.

9. REGIONAL DIFFERENCES: none. Turkey only, Turkish only, identical everywhere.

10. DEVICES
iPhone and iPad (UIDeviceFamily 1 and 2); iPad shows a centred column, not stretched.
Tested on: iPhone 17

11. DEMO VIDEO
[FILL IN: link] - viewable without signing in; recorded on a physical iPhone; shows sign-in, the disclosure screen and the single "When In Use" prompt. Valid for all storefronts.

Contact: muhammet.sahin@dakicksoft.com
```

---

## Play Console → App access

Aynı bilgi, Play'in kendi alanı için. Play adım listesi bekler, düzyazı değil. **Android'de arka
plan takibi duruyor**, bu yüzden metin de duruyor:

```
Sign-in is required. Accounts are created by the customer company's administrator; the app has no
registration screen.

  Email:    <demo-hesap-e-postasi>
  Password: <demo-hesap-parolasi>

1. Launch the app and sign in with the credentials above.
2. An in-app screen explains what location data is collected, when (including in the background),
   why and where it is sent, before the system location permission is requested. Either answer lets
   the app continue. Accepting leads to a second, separate prompt for always-authorisation; denying
   that one keeps the app working with foreground-only tracking.
3. The job list ("Görevlerim") shows jobs assigned to this driver.
4. Tap a job to see addresses, customer and the available next steps.
5. "Barkod okut" opens the barcode scanner; barcodes can also be typed by hand.
6. "Teslim ettim" opens the proof-of-delivery screen (signature, photo, note).

The interface is in Turkish only.
```

Play'de "Şimdi değil" düğmesi duruyor (Android'de kaldırılmadı), bu yüzden 2. madde iki cevabı da
anlatıyor. Arka plan konumu beyanı ayrı bir form: [`play-background-location.md`](play-background-location.md).
