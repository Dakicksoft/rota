# Rota Sürücü — App Store listing metni (tr)

Her bloğu App Store Connect → uygulama → **Türkçe** yerelleştirmesine yapıştırın. Karakter sınırları
Apple'ın kendi sınırlarıdır ve boşluklar sayılır; `store/check-lengths.py` bu dosyadaki her alanı
ölçer.

**Uygulama dili yalnızca Türkçe.** Bu yüzden listelemenin tek yerelleştirmesi var ve birincil dil
Türkçe. İkinci bir dil eklemek, uygulamanın konuşmadığı bir dilde indirme çekmek olurdu. Tek
istisna App Review notlarıdır — onlar kullanıcıya değil Apple'ın inceleme ekibine gider ve
İngilizce yazılır (bkz. [`app-review-notes.md`](app-review-notes.md)).

---

## Gönderimden önce kapatılması gereken iki şey

Bunlar metin sorunu değil; bu hâlleriyle gönderilirse red gelir.

* **İnceleme hesabı zorunlu.** Uygulama giriş duvarının arkasında ve içinde kayıt ekranı yok
  (hesabı şirketin yöneticisi açıyor). Apple, giriş isteyen her uygulamada çalışan bir demo hesabı
  ister — **Guideline 2.1** kapsamında en sık gelen red sebebi budur. Hesabın üzerinde görülecek iş
  de olmalı: boş bir görev listesi, inceleyen kişi için çalışmayan bir uygulamadan ayırt edilemez.
  Ayrıntı [`app-review-notes.md`](app-review-notes.md) içinde.
* **iPad ekran görüntüsü.** `UIDeviceFamily` hem `1` hem `2`, yani uygulama iPad'i destekliyor ve
  bu bilinçli bir karar. Connect bu durumda **13" iPad seti (2064×2752)** ister ve inceleme
  uygulamayı iPad'de açar. Set **gerçek iPad yakalamasından** üretilmeli; telefon panelini
  esnetmek doğrulayıcıyı geçip incelemede **Guideline 4.0 — Design** ile geri gelir.
  Düzen tarafı hazır: sayfalar iPad'de ortalanmış bir sütuna sıkışıyor (`Controls/WideScreen.cs`),
  yani yakalanacak ekran gerilmiş bir telefon değil.

## İnceleyenin ayrıca bakacağı iki şey

* **Konum izni — iOS'ta yalnızca "Uygulamayı Kullanırken".** Uygulama tek anahtar bildiriyor:
  `NSLocationWhenInUseUsageDescription`. `UIBackgroundModes` yok, `NSLocationAlways*` yok, "Her
  Zaman" izni hiç istenmiyor. Bu bilinçli ve geri alınmayacak bir karar: App Review 1.0 (7)
  sürümünü **Guideline 2.5.4**'ten geri çevirdi — arka plan konumu bildiren bir uygulamada,
  çalışan ve teslimat takibi dışında kalıcı konum gerektiren bir özellik bulunmadığı için. Kalıcı
  takip isteyen kurumsal müşteriler için yol Custom App (Apple Business Manager) dağıtımı;
  ayrıntısı [`app-review-notes.md`](app-review-notes.md).

  Sonuç: konum yalnızca uygulama ön plandayken 30 saniyede bir gidiyor, bir de durum
  geçişlerinde (yola çıkış, teslim) tek seferlik okunuyor. **Metinlerde arka plandan söz
  etmeyin** — binary'nin yapmadığı bir şeyi anlatan açıklama, 2.5.4'ün ikinci turu demektir.
  Sistem diyaloğundan önce uygulamanın kendi açıklama ekranı çıkıyor
  (`Pages/LocationConsentPage.xaml`); metni iOS'ta toplamanın nerede **durduğunu** söylüyor.
  Kapsamı da olduğu gibi yazın: takip **vardiyayla ve uygulamanın açık olduğu süreyle sınırlı** —
  girişte başlıyor, çıkışta bitiyor. "Sürekli takip" ya da "7/24" ima eden bir cümle yanlış olur
  ve kontrol edilebilir.

  Android'de arka plan takibi duruyor (ön plan servisi + kalıcı bildirim); Play bunu beyanla
  kabul ediyor. İki platformun davranışı bilerek farklı, metinleri de öyle.
* **Yaş sınırı: 4+.** İş uygulaması, herkese açık kullanıcı içeriği yok, tarayıcı yok, reklam yok.

Uygulama ücretsizdir ve uygulama içi satın alma yoktur. Rota bir işletme aboneliğidir; abonelik
şirket tarafından web üzerinden alınır ve sürücü uygulamasında satılan hiçbir şey yoktur. Bu,
Apple'ın **3.1.3(b) Multiplatform / Enterprise Services** istisnasına girer ve bu yüzden uygulamaya
IAP eklenmesi gerekmez — inceleme sorarsa cevap budur.

---

## Türkçe (birincil / tr)

**Uygulama adı** (≤30)

```
Rota Sürücü
```

**Alt başlık** (≤30)

```
Günün işleri, tek ekranda
```

**Tanıtım metni** (≤170)

```
Size atanan işler tek listede: adres, müşteri, barkod ve teslim kanıtı aynı yerde. Vardiya başında bir kez giriş yapın, gün boyu açık kalsın.
```

**Anahtar kelimeler** (≤100)

```
sevkiyat,teslimat,nakliye,lojistik,kurye,dağıtım,barkod,teslim kanıtı,imza,filo,sefer,irsaliye
```

**Açıklama** (≤4000)

```
Rota Sürücü, Rota lojistik operasyon sisteminin saha uygulamasıdır. Sürücünün günü boyunca sorduğu tek soruya cevap verir: şimdi ne yapacağım.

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

Konumunuz, siz izin verdiyseniz, uygulama açıkken otuz saniyede bir dispeçe bildirilir. Konsoldaki harita ve müşterinin takip ekranı bunu kullanır. Konum gönderilirken durum çubuğunda konum simgesi görünür; başka bir uygulamaya geçtiğinizde, telefonu cebinize koyduğunuzda ve çıkış yaptığınızda durur.

Ayrıca durum değiştirdiğiniz anda — yola çıktığınızda, teslim ettiğinizde — o anın konumu işin kaydına yazılır. Teslimatın nerede yapıldığı sonradan sorulduğunda cevabı olan tek kayıt budur.

SAHA KOŞULLARI İÇİN

• Kartlar ve düğmeler bilerek büyük: araç içinde küçük hedefe basmak zordur.
• Eylem düğmeleri ekranın altında: telefon tek elle tutulur, başparmak üst yarıya zor yetişir.
• Kapsama dışında kaldığınızda uygulama çökmez; ne olduğunu yazar ve tekrar denemenize izin verir.
• Vardiya başında bir kez giriş yapılır, gün boyu açık kalır. Oturum bilgisi cihazın güvenli deposunda (Keychain) tutulur.
• Koyu tema desteklenir.

GEREKENLER

• Rota kullanan bir şirkette açılmış sürücü hesabı.
• İnternet bağlantısı. Uygulama çevrimdışı çalışmaz; işler ve durum değişiklikleri sunucudan gelir ve sunucuya gider.
• Kamera izni — barkod okumak ve teslim fotoğrafı çekmek için. Vermezseniz barkodu elle yazabilirsiniz.
• Konum izni — teslimatın yapıldığı yeri kaydetmek ve uygulama açıkken haritada görünmek için. Vermezseniz işlerinizi görmeye ve tamamlamaya devam edersiniz.

Uygulama arayüzü Türkçedir.
```

**Yenilikler** (≤4000)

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

## Uygulama bilgileri (Connect'te tek sefer doldurulur)

| Alan | Değer |
| --- | --- |
| Birincil kategori | İş (Business) |
| İkincil kategori | Verimlilik (Productivity) — isteğe bağlı |
| Yaş sınırı | 4+ |
| Fiyat | Ücretsiz, IAP yok |
| Bundle ID | `com.mebasoft.rota` |
| Sürüm | 1.0 (build 1) |
| Desteklenen diller | Türkçe |
| En düşük iOS | 15.0 |
| Cihaz | iPhone ve iPad (`UIDeviceFamily` 1, 2) |
| Yönelim | iPhone: dikey + yatay · iPad: dört yön |
| Destek URL'si | **[DOLDURUN]** — çalışan bir sayfa olmalı, ana sayfa yeterli değil |
| Pazarlama URL'si | isteğe bağlı |
| Gizlilik politikası URL'si | **[YAYINLAYIN]** — önerilen: `https://rota.solutions/surucu/gizlilik`, sayfa [`rota-privacy-policy.html`](rota-privacy-policy.html) |

Gizlilik politikası URL'si giriş istemeden, yönlendirmesiz ve JavaScript kapalıyken de açılmalıdır:
her iki mağaza da o adresi tarayıcıyla değil, bir robotla çeker ve çözülmeyen adres gönderimi
durdurur. Kökte statik sayfa sunulmuyorsa `https://app.rota.solutions/surucu/gizlilik` de olur —
önemli olan adresin sabit kalması, çünkü Connect'e ve Play'e girilen adres sürüm üstü yaşar.

## App Privacy

Spoilarm'ın aksine bu uygulama **veri topluyor**: kimlik, konum, fotoğraf ve iş kayıtları sunucuya
gidiyor. Formun satır satır cevabı [`privacy-labels.md`](privacy-labels.md) içinde. "Data Not
Collected" cevabı burada yanlış olur ve sonradan düzeltilen bir bildirim, baştan doğru verilenden
her zaman pahalıdır.

## Ekran görüntüleri

**İki set gerekiyor: iPhone ve 13" iPad.** Connect'in bu kayıt için hangi iPhone yuvasını istediğine
yükleme ekranından bakın — hangi yuvanın isteneceği Apple'ın kararıdır ve değişir; 6.9" ve 6.5"
ikisi de aynı yakalamalardan üretiliyor. Üretim, boyutlar ve yakalama adımları için
[`screenshots/README.md`](screenshots/README.md).
