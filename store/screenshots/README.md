# Ekran görüntüleri ve mağaza grafikleri

`ios-iphone/`, `ipad/` (ve isteğe bağlı `android-phone/`, `android-tablet/`) ham yakalamaları
tutuyor. `appstore/` ve `play/` altındaki her şey onlardan üretiliyor:

```bash
python3 store/screenshots/make_marketing.py
python3 store/screenshots/check_assets.py
```

| Çıktı | Boyut | Kaynak | Nerede kullanılıyor |
| --- | --- | --- | --- |
| `appstore/6.9-inch/tr-{n}-{key}.png` | 1320×2868 | `ios-iphone/` | App Store **6.9" iPhone** |
| `appstore/6.5-inch/tr-{n}-{key}.png` | 1284×2778 | `ios-iphone/` | App Store **6.5" iPhone** |
| `appstore/13-inch/tr-{n}-{key}.png` | 2064×2752 | `ipad/` | App Store **13" iPad** (zorunlu) |
| `play/tr-phone-{n}-{key}.png` | 1080×2160 | `android-phone/` → `ios-iphone/` | Play telefon (zorunlu) |
| `play/tr-tablet-{n}-{key}.png` | 1600×2560 | `android-tablet/` → `ipad/` | Play tablet (isteğe bağlı) |
| `play/tr-feature.png` | 1024×500 | — | Play öne çıkan görsel (zorunlu) |
| `play/play-icon-512.png` | 512×512 | — | Play uygulama ikonu (zorunlu) |

Anahtarlar sırasıyla: `1-gorevler`, `2-detay`, `3-kanit`, `4-sohbet`. Tek dil: `tr`.

**Dosya adındaki sayı, panelin anlatıdaki sırası.** Listeyi gör, işi aç, kanıtı bırak, gerekirse
sor. Sayı olmadan anahtarlar alfabetik sıralanıyor ve `detay`, `gorevler`in önüne geçiyor — set
mağazaya hikâyesi tersten anlatılmış hâlde yükleniyor. Yükleme ekranında sürükleyerek düzeltilebilir
ama düzeltilmesi gerektiği ancak sonuca bakınca fark ediliyor.

**Barkod paneli yok, ve bu bir karar.** Ekran uygulamada çalışıyor ama iOS Simulator'ın kamerası
olmadığı için önizleme siyah kalıyor; panelde bozuk bir kamera gibi görünüyordu. Tek kare için
fiziksel cihazdan ayrı bir yakalama turu açmak yerine özellik, detay panelinin cümlesine taşındı —
o karede "Barkod okut" düğmesi zaten görünüyor, yani panel söylediği şeyi gösteriyor. Geri getirmek
isterseniz `make_marketing.py` içindeki not, hazır metniyle birlikte duruyor.

---

## Yakalamadan önce: uygulamanın bir sunucuya bağlanması gerekiyor

Bu, Spoilarm'dan en büyük farkı. O uygulama çevrimdışıydı ve kurulur kurulmaz fotoğraflanabiliyordu.
Rota Sürücü'nün ekranlarında **veri olması** için çalışan bir API ve iş atanmış bir sürücü hesabı
gerekiyor. Sırasıyla:

1. **API'yi ayağa kaldırın** (`dotnet run --project src/Rota.AppHost`) ya da bir test ortamına
   bağlanın.
2. **`MauiProgram.ApiBaseUrl` doğru adresi göstersin.** Öykünücüde `localhost` çalışmaz; Android
   öykünücüsü ana makineye `10.0.2.2` üzerinden ulaşır, iOS simülatörü `localhost` ile ulaşır.
3. **Konsolda bir sürücü hesabı açın** ve ona en az dört iş atayın. Durumları farklı olsun: biri
   `dispatched`, biri `started`, en az biri **teslim kanıtı gerektiren** (`PodRequired`). Yoksa
   `04-proof` ekranı hiç açılmaz.
4. Adres, müşteri adı, telefon ve parça sayısı alanlarını **doldurun**. Boş bırakılan alan ekranda
   "Alım adresi girilmemiş — dispeçi arayın." gibi bir uyarıya dönüşüyor; doğru davranış ama mağaza
   panelinde arızalı bir uygulama gibi duruyor.

> **Panelde gerçek müşteri verisi olmasın.** İş adları, adresler ve telefonlar mağaza sayfasında
> herkese açık kalıyor. Uydurma ama gerçekçi kayıtlar kullanın: "ABC Lojistik", "Atatürk Cad. No:12,
> Kadıköy", `0555 000 00 00`. Gerçek bir müşterinin adresini yayımlamak, sonradan geri alınamaz.

## iOS setini yakalamak

**Release** derlemesi ve **iPhone 17 Pro Max** simülatörü (6.9" yuvasının doğal boyutu bu cihaz).

> **Yakalama turuna temiz derlemeyle başlayın.** `bin` ve `obj`'un iOS hedefi silinmeden yapılan
> artımlı derleme **Info.plist değişikliklerini pakete almıyor** ve sonuç, kaynakta düzeltilmiş
> hataların cihazda yaşamaya devam etmesi oluyor. Bu bir kez üç ayrı belirti olarak geri döndü:
> "Mesajlar"a dokununca çöken uygulama, Ayarlar'da "Her Zaman" yazarken bile duran "arka planda
> takip kapalı" uyarısı ve hiçbir şey yapmayan "Aç" düğmesi — hepsi `039630f`'te düzeltilmişti,
> hepsi bayat `.app` yüzünden ekrandaydı. Panelde uygulamayı arızalı gösteren bir uyarı çubuğu
> görüyorsanız, önce derlemenin tarihine bakın.

```bash
rm -rf src/Rota.Mobile/bin/Release/net10.0-ios src/Rota.Mobile/obj/Release/net10.0-ios
dotnet build src/Rota.Mobile/Rota.Mobile.csproj -f net10.0-ios -c Release \
  -p:RuntimeIdentifier=iossimulator-arm64
xcrun simctl install <udid> src/Rota.Mobile/bin/Release/net10.0-ios/iossimulator-arm64/Rota.Mobile.app
```

Kurulumdan sonra, konum uyarısının panele girmemesi için izni önden verin — `install` üstüne
yazdığında oturum korunuyor, yani yeniden giriş gerekmiyor:

```bash
xcrun simctl privacy <udid> grant location-always com.mebasoft.rota
```

`capture_ios.sh <udid> <anahtar>` tek bir dosya yazıyor. Dört ekran:

| Anahtar | Ekran | Nasıl gelinir |
| --- | --- | --- |
| `01-list` | Görevlerim | Giriş yaptıktan sonraki ilk ekran |
| `02-detail` | Görev detayı | Listeden **"Yola çıktı"** durumundaki bir işe dokunun — teslim kanıtı ekranına ancak o durumdan geçiliyor |
| `04-proof` | Teslim kanıtı | Detayda "Teslim ettim" — imza alanına birkaç çizgi atın, boş bir imza kutusu panelde boş görünüyor |

```bash
./store/screenshots/capture_ios.sh <udid> 01-list iphone
```

Üçüncü argüman cihaz sınıfı: `iphone` (varsayılan) `ios-iphone/` klasörüne, `ipad` ise `ipad/`
klasörüne yazıyor ve boyutu ona göre denetliyor.

**Konum açıklaması ekranı ilk girişte çıkıyor** ve görev listesinin üstünü kaplıyor. Yakalamadan
önce cevaplayın; `01-list` karesinde onun görünmesi istenmiyor. (O ekranın kendisi mağaza paneline
konulmuyor: bir izin ekranı, uygulamanın ne yaptığını değil, ne sorduğunu gösterir.)

İlk seferde vakit yiyen şeyler:

* **Temiz kurulum konum iznini sıfırlar.** Sonraki açılışta sistem diyaloğu tam da fotoğraflamak
  istediğiniz şeyin üstüne geliyor. İzni verin, uygulamayı yeniden başlatın, sonra yakalayın.
* **`simctl io screenshot` üstüne yazmıyor.** Reddi "Operation not permitted" diye bildiriyor — bu
  bir sandbox sorunu gibi okunuyor ama değil. Betik dosyayı önce siliyor.
* **Simülatör başka projelerle paylaşılıyor.** Araya başka bir uygulama girip durum çubuğunda
  "uygulamaya dön" hapını bırakabiliyor — ve alarmlı bir uygulama (Spoilarm) uygulama kapalıyken
  bile ekranın üstüne bildirim atıyor. Kapatmak yetmiyor; o simülatörden **kaldırmak** gerekti.
* **Simülatörün sistem dili Türkçe olmalı.** Arapça kaldığında iOS izin diyalogları Arapça çıkıyor.
  Uygulamanın kendi ekranları etkilenmiyor ama App Review için alınacak ekran kaydında sistem
  diyaloğunun Türkçe olması gerekiyor:

  ```bash
  xcrun simctl spawn <udid> defaults write -g AppleLanguages -array "tr-TR"
  xcrun simctl spawn <udid> defaults write -g AppleLocale -string "tr_TR"
  xcrun simctl shutdown <udid> && xcrun simctl boot <udid>
  ```

  Yeniden başlatma durum çubuğu geçersiz kılmasını düşürüyor; `capture_ios.sh` onu her seferinde
  yeniden uyguluyor ama elle yakalama yapıyorsanız hatırlayın.
* **Klavye düzeni tutmuyor.** Mac'in Türkçe düzeni simülatöre yanlış eşleniyor: `@` → `'`,
  `-` → `*`, `.` → `ç`, `i` → `ı`. Yani `parola.1` yazmaya çalışırken nokta hiç girilemiyor.

  **Kalıcı çözümü donanım klavyesini kapatmak**, çünkü sorun eşlemede; kapatınca iOS kendi Türkçe
  klavyesini çiziyor ve `@` ile `.` gerçek tuşlar oluyor:

  ```bash
  defaults write com.apple.iphonesimulator ConnectHardwareKeyboard -bool NO
  killall Simulator
  ```

  Tek seferlik bir alan için pano da yeterli — alana uzun basıp **Paste**. (Simulator yeniden
  başlatılınca pano siliniyor, yani kopyalamayı yeniden başlatmadan **sonra** yapın.)

  ```bash
  printf '%s' 'e-posta@adres' | xcrun simctl pbcopy <udid>
  ```

## Android seti (isteğe bağlı ama tercih edilir)

```bash
./store/screenshots/capture_android.sh 01-list
```

`android-phone/` doluysa **Play panelleri oradan** üretiliyor. Boşsa iOS yakalamaları kullanılıyor:
Play bunu reddetmiyor, ama uygulamayı ekibine Android telefonlarla kuracak olan operasyon müdürü,
baktığı ekranın kendi telefonuna benzemediğini fark ediyor.

Betik SystemUI'nin gösteri modunu açıyor: saat 09:41, pil dolu, bildirim simgeleri gizli. Sürücü
telefonunda biriken bildirimler paneli hem okunmaz yapıyor hem de mağaza görüntüsüne başka
uygulamaların adını sokuyor.

## iPad setini yakalamak

**iPad destekleniyor** (`UIDeviceFamily` `1` ve `2`), yani Connect 13" seti isteyecek ve inceleme
uygulamayı iPad'de açacak. Set **gerçek iPad yakalamasından** üretiliyor; `make_marketing.py`,
`ipad/` klasörü boşsa 13" panelini uydurmuyor. Telefon panelini 2064×2752'ye esnetmek yükleyiciyi
memnun eder, incelemeyi etmez: sonuç **Guideline 4.0 — Design** ile geri gelir.

Cihaz: **iPad Pro 13-inch**, doğal boyutu 2064×2752.

```bash
xcrun simctl boot "iPad Pro 13-inch (M5)"
xcrun simctl install <udid> src/Rota.Mobile/bin/Release/net10.0-ios/iossimulator-arm64/Rota.Mobile.app
./store/screenshots/capture_ios.sh <udid> 01-list ipad
```

Düzen hazır: sayfalar iPad'de `Controls/WideScreen.cs` ile ortalanmış bir sütuna sıkışıyor (form
420, liste ve detay 640 puan), yani yakalanacak ekran gerilmiş bir telefon değil. Ölçü pencereden
okunuyor, cihaz türünden değil — iPad çoklu görevde pencere 320 puana kadar iniyor ve sabit bir
genişlik orada taşardı.

`UIDeviceFamily` ileride değişirse **derlenmiş** plist'e bakın, kaynağa değil — bayat bir `obj/`
eskisini servis etmeye devam ediyor:

```bash
plutil -extract UIDeviceFamily xml1 -o - <yol>/Rota.Mobile.app/Info.plist
```

## Neden Play panelleri ayrıca üretiliyor

Apple'ın en-boy oranı sınırı yok. Play'in var: telefon görüntüleri **2:1'i geçemiyor** ve 1320×2868
bir iPhone yakalaması 2.17:1. Yani ham yakalama Play'e hiç yüklenemiyor. Paneller bu yüzden
1080×2160 kuruluyor — tam olarak 2:1.

## Panelde ne olabilir, ne olamaz

* **Gerçek müşteri verisi olamaz.** Yukarıdaki uyarı.
* **Var olmayan bir ekranın maketi olamaz.** Paneller gerçek yakalamalardan kuruluyor; uygulamanın
  yapmadığı bir şeyi gösteren bir panel, hem mağaza kuralı ihlali hem de ilk kullanımda hayal
  kırıklığı.
* Başlıklar özellik adı değil, sürücünün o ekranda ne yaptığını söylüyor. Paneli okuyan çoğu zaman
  sürücünün kendisi değil, uygulamayı ekibine kuracak olan kişi.

## İkon

`make_marketing.py`, `play-icon-512.png` dosyasını uygulamanın kendi `appiconfg.svg` dosyasından
üretiyor — `rsvg-convert` kuruluysa onunla, değilse aynı yolu Pillow'la çizerek. Böylece mağazadaki
ikon ana ekrandaki ikondan ayrışamıyor.

İşaretin tuvaldeki payı (`ICON_MARK_RATIO = 0.625`) tahmin değil, ölçüm: derlenmiş iOS ikonunda
(`bin/…/Rota.Mobile.app/appicon60x60@2x.png`) işaretin sınırlayıcı kutusu tuvalin %62,5'ini
kaplıyor. SVG'yi tuvale sığdırıp bırakmak, kenar boşluksuz ve gereğinden iri bir ikon üretiyordu.

Play, düz 512×512 ve **alfa kanalsız** istiyor; alfa taşıyan "neredeyse opak" bir PNG reddediliyor.
Bu yüzden görüntü yalnızca dolu görünmüyor, marka zeminine gerçekten düzleştiriliyor.
