# Rota

[![CI](https://github.com/dakicksoft/rota/actions/workflows/ci.yml/badge.svg)](https://github.com/dakicksoft/rota/actions/workflows/ci.yml)
[![CodeQL](https://github.com/dakicksoft/rota/actions/workflows/codeql.yml/badge.svg)](https://github.com/dakicksoft/rota/actions/workflows/codeql.yml)
[![Lisans: AGPL-3.0](https://img.shields.io/badge/lisans-AGPL--3.0-blue.svg)](LICENSE)

**Rota**, Türkiye'deki lojistik ve taşımacılık şirketleri için uçtan uca bir operasyon platformudur. Sipariş almaktan sevkiyata, yük planlamasından faturaya ve mevzuat bildirimlerine kadar bir nakliye işletmesinin günlük akışını tek yerde toplar.

Ürün Türkiye pazarı için tasarlandı: tutarlar kuruş, mesafeler metre, ölçüler milimetre cinsinden tutulur; KDV, Tekdüzen Hesap Planı, e-Fatura/e-İrsaliye, U-ETDS ve AETR çalışma-dinlenme kuralları veri modelinin parçasıdır.

**İçindekiler:** [Ne yapar](#ne-yapar) · [Mimari](#mimari) · [Dış entegrasyonlar](#dış-entegrasyonlar) · [Başlarken](#başlarken) · [Docker](#docker) · [Sürümler](#sürümler-ve-paketler) · [Katkı](#katkı-ve-güvenlik) · [Lisans](#lisans)

## Ne yapar

### Operasyon
- **Sipariş ve sevkiyat** — sipariş oluşturma, durum akışı (ara adım atlanamaz), sürükle-bırak sipariş panosu, takip numarasıyla giriş gerektirmeyen müşteri takibi.
- **Dispatch ve rota optimizasyonu** — atanmamış siparişleri müsait sürücülere toplu atama; durak sırası toplam mesafeyi azaltacak biçimde kurulur.
- **3B yük planlama** — kolileri araç kasasına yerleştirir; doluluk (hacim/ağırlık), aks dengesi, sığmayan parçalar ve yükleme sırası gösterilir. Paletleme, yükü birden çok araca bölme, Excel'den yük listesi alma ve adım adım 3B oynatma içerir.
- **Canlı harita** — sürücü konumları, hizmet bölgeleri ve geofence.
- **Teslim kanıtı** — imza veya fotoğraf.
- **Sürücü uygulaması** — Android ve iOS (.NET MAUI): görev listesi, barkod okuma, teslim kanıtı, konum paylaşımı ve operasyonla sohbet.
- **Müşteri portalı** — yük sahibinin sevkiyatını izlediği, belgelerine ulaştığı ve taşıma talebi açtığı ayrı web uygulaması.

### Filo ve mevzuat
- Araç, sürücü, filo ve kasa ölçüsü yönetimi.
- **U-ETDS bildirimi** — bakanlık eşya bildirimi, kuyruk durumu ve gecikmiş bildirim takibi.
- **AETR çalışma-dinlenme** — süre takibi, mola ve ihlal uyarıları.
- Muayene, sigorta ve SRC belgesi takibi; yola çıkabilirlik kontrolü.
- Bakım planı, arıza kaydı, yakıt raporu.

### Ticari ve finans
- Tarifeler (sabit / kilometre başına / durak başına), navlun tarife matrisi, ek hizmet ve yakıt farkı.
- Fiyat teklifi, sözleşme, cari risk ve kredi limiti.
- Taşıyıcı hakedişi, sefer kârlılığı ve standart maliyet.

### Muhasebe
- **Tekdüzen Hesap Planı** — tek tuşla kurulum; gelir tahakkuku otomatik işlenir (borç 120 / alacak 600 + 391).
- Fatura, tahsilat, banka mutabakatı, kambiyo değerlemesi, sabit kıymet, dönem kapanışı.
- **e-Fatura / e-Arşiv / e-İrsaliye** — UBL-TR belge üretimi. Gönderim varsayılan olarak kapalıdır; belge yalnızca hazırlanır.
- Ba/Bs formu, Muhtasar-SGK beyannamesi.

### Diğer
- Depo ve stok, satın alma ve üçlü fatura eşleştirmesi.
- Personel kartı, izin ve bordro.
- Mağaza (e-ticaret) — kapıda ödeme, iyzico ve PayTR; ödeme tamamlandığında sipariş ve teslimat otomatik oluşur.
- Operasyon asistanı (LLM) — soru sorar, atama önerir; önerdiği işlemi siz onaylamadan uygulamaz.
- **Akıllı raporlar** — yönetici sorusunu kendi cümleleriyle yazar ("bu hafta kaç aracım İngiltere'ye mal götürdü?"), yanıt tablo ve grafik olarak gelir. Rapor kaydedilip kontrol paneline sabitlenebilir, Excel/PDF indirilebilir.
- Roller ve izinler, denetim izi, API anahtarları, imzalı webhook'lar.

## Mimari

Clean Architecture prensiplerine göre katmanlandırılmış bir .NET 10 çözümü:

| Proje | Sorumluluk |
|---|---|
| `Rota.Domain` | Entity'ler, değer nesneleri, iş kuralları — dış bağımlılığı yok. |
| `Rota.Application` | CQRS handler'ları (Mediator), özellik dikeyleri, dış servis sözleşmeleri (port'lar). |
| `Rota.Infrastructure` | EF Core (PostgreSQL + PostGIS), port implementasyonları, PDF üretimi, arka plan işleri. |
| `Rota.Api` | Minimal API uç noktaları, ASP.NET Core Identity, izin tabanlı yetkilendirme. |
| `Rota.ClientApp` | Blazor WebAssembly (MudBlazor) — konsol arayüzü. |
| `Rota.PortalApp` | Blazor WebAssembly — kurumsal müşteri portalı. |
| `Rota.StoreApp` | Blazor WebAssembly — e-ticaret vitrini. |
| `Rota.UiKit` | Üç web uygulamasının ortak tasarım sistemi. |
| `Rota.Mobile` | .NET MAUI — sürücü uygulaması (Android, iOS). |
| `Rota.AppHost` | .NET Aspire orkestrasyonu — API ve konsolu birlikte ayağa kaldırır. |
| `Rota.ServiceDefaults` | Aspire ortak varsayılanları (resilience, telemetry, service discovery). |
| `Migrators.PostgreSQL` | EF Core migration'ları. |
| `Rota.Tests` | 2200+ test; PostgreSQL katmanı Testcontainers ile gerçek veritabanına karşı çalışır. |

### Bilinmesi gereken tasarım kararları

- **Çok kiracılılık** — her kayıt bir şirkete (tenant) bağlıdır; `ICompanyScoped` + global query filter ile ayrılır. Hesap açmak yeni bir kiracı açmak demektir ve şirket VKN ile tekildir.
- **İş kaynakları arasında yabancı anahtar yok** — araç, sürücü, sipariş gibi kaynaklar birbirine gevşek `Guid` bağlarıyla bakar (kimlik ve denetim tablolarında yabancı anahtar vardır). Bu yüzden silme koruması uygulama katmanında yapılır: geçmişi olan kayıt silinmez, pasife alınır.
- **Silme yerine damgalama** — `ISoftDelete` taşıyan kayıtlar silinmez, `Deleted` alanı damgalanır ve global süzgeçle gizlenir.
- **Para ve miktar tam sayıdır** — tutarlar kuruş (`long`), miktarlar binde (×1000). Kayan nokta yuvarlama hatası mali kayıtlara girmez.
- **Yapay zekâ SQL yazmaz** — doğal dil soruları, katalogda tanımlı veri kümeleri üzerinden yapılandırılmış bir *sorgu tarifine* çevrilir; sorguyu EF Core kurar. Ham SQL kiracı süzgecini atlardı, iş kaynakları arasında yabancı anahtar olmadığı için model join'leri uydururdu ve kuruş/binde/UTC ölçekleri sessizce yanlış sunulurdu.
- **Tarihler UTC saklanır** — veritabanındaki her `DateTime` UTC'dir. Kullanıcıya gösterilirken şirketin saat dilimine çevrilir (`ICompanyClock`), sunucununkine değil: sunucu konteyneri UTC çalışır ve `.ToLocalTime()` orada hiçbir şey çevirmez.

## Dış entegrasyonlar

Tümü **takılabilir port** olarak tasarlandı: sağlayıcı bağlı değilken kapalı bir adaptör devreye girer ve sahte veri üretmez.

| Servis | Amaç | Varsayılan |
|---|---|---|
| Resend | Kayıt onayı, şifre sıfırlama e-postaları | Anahtar gerektirir |
| Netgsm | SMS bildirimi | **Kapalı** |
| e-Fatura entegratörü | e-Fatura / e-Arşiv / e-İrsaliye gönderimi | **Kapalı** — belge yalnızca hazırlanır |
| U-ETDS | Bakanlık eşya bildirimi | **Kapalı** |
| GİB İnternet Vergi Dairesi | Kayıtta VKN'den unvan çözme | **Kapalı** — sabit oturum anahtarı gerektirir |
| iyzico, PayTR | Mağaza ödemeleri | Mağaza başına konsoldan tanımlanır |
| TCMB | Günlük döviz kurları | Açık |
| Nominatim | Adresten koordinat bulma | Açık — herkese açık sunucu |
| OSRM | Yol güzergâhı, isteğe bağlı mesafe matrisi | Açık — herkese açık sunucu; matris varsayılanı kuş uçuşu |
| VROOM | Rota optimizasyonu | **Kapalı** — varsayılan yerleşik çözücü, OR-Tools da seçilebilir |
| MinIO / S3 | Dosya deposu | **Kapalı** — varsayılan veritabanı |
| OpenAI, Anthropic, Google | Operasyon asistanı ve akıllı raporlar | Anahtar gerektirir |
| Google, Microsoft OAuth | Sosyal giriş | Anahtar gerektirir |

> Herkese açık Nominatim ve OSRM sunucularının kullanım sınırları vardır; üretimde `Geo:NominatimBaseUrl` ve `Geo:OsrmBaseUrl` ile kendi sunucunuzu gösterin.
>
> Gönderim yapan entegrasyonlar (SMS, e-Fatura, U-ETDS) geliştirmede bilinçli olarak kapalıdır: yanlışlıkla gerçek bir bildirim göndermek geri alınamaz.

## Başlarken

### Gereksinimler

- .NET 10 SDK
- Docker (PostgreSQL + PostGIS ve veritabanı testleri için)
- Yalnız sürücü uygulaması için: `dotnet workload install maui`

PostGIS zorunludur — model geometri sütunları içerir, düz `postgres` imajında migration'lar `type geometry does not exist` ile düşer.

### Veritabanı

```bash
docker run -d --name rota-postgis -p 5434:5432 \
  -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=rota_db \
  postgis/postgis:16-3.4
```

`appsettings.Development.json` bu kapsayıcıya göre ayarlıdır. Farklı bir veritabanı kullanıyorsanız:

```bash
dotnet user-secrets set "DatabaseSettings:ConnectionString" "<bağlantı dizesi>" --project src/Rota.Api
```

API açılırken bekleyen migration'ları uygular. Geliştirme ortamında ayrıca demo şirketi ve iki hesap oluşturur: `admin@rota.solutions` ve `demo@rota.solutions`, parola `P@ssw0rd!`.

> **Uyarı:** Demo hesapları herkesçe bilinir. Üretimde `ASPNETCORE_ENVIRONMENT` değerini `Development` yapmayın ve `Seed:DemoData` ayarını açmayın.

### Çalıştırma

**Aspire ile (API + konsol birlikte):**

```bash
dotnet run --project src/Rota.AppHost
```

**Ayrı ayrı** — CORS listesi `https://localhost:7823` içerdiği için konsolun `https` profiliyle açılması gerekir:

```bash
dotnet run --project src/Rota.Api --launch-profile https
```

```bash
dotnet run --project src/Rota.ClientApp --launch-profile https
```

Portal ve mağaza da aynı biçimde `src/Rota.PortalApp` ve `src/Rota.StoreApp` projelerinden açılır.

| Uygulama | Adres |
|---|---|
| API | `https://localhost:7342` (API belgesi: `/scalar/v1`) |
| Konsol | `https://localhost:7823` |
| Portal | `https://localhost:7145` |
| Mağaza | `https://localhost:7146` |

### Testler

```bash
dotnet test tests/Rota.Tests/Rota.Tests.csproj --filter "FullyQualifiedName!~Rota.Tests.E2e"
```

Veritabanı testleri Testcontainers ile gerçek bir PostGIS kapsayıcısı başlatır. Docker yoksa bu katman sessizce geçmez, nedeni yazılarak atlanır — yeşil bir suite'in o katmanı hiç çalıştırmamış olması görünür kalmalı. `E2e` katmanı ayrıca çalışan API, konsol ve Playwright tarayıcısı ister.

### Yapılandırma

`src/Rota.Api/appsettings.json` içinde kuruluma özel değerler **bilerek boştur**; üretimde ortam değişkeniyle verilir. Alan adları iki alt çizgiyle ayrılır:

| Ortam değişkeni | Amaç |
|---|---|
| `DatabaseSettings__ConnectionString` | **Zorunlu** — boşsa API açılmaz |
| `ClientBaseUrl` | **Zorunlu** — konsolun adresi; e-posta bağlantılarında kullanılır |
| `AllowedCorsOrigins` | **Zorunlu** — web uygulamalarınızın adresleri, virgülle ayrılmış |
| `Admin__Emails__0` | Platform yöneticisinin e-postası (`__1`, `__2` ile çoğaltılır) |
| `Resend__ApiKey`, `Resend__DefaultFromEmail` | E-posta; anahtar yoksa kayıt onayı gönderilemez |
| `Ai__Provider`, `Ai__ApiKey`, `Ai__Model` | Asistan ve akıllı raporlar |
| `Authentication__Google__ClientId`, `…__ClientSecret` | Google ile giriş |
| `Authentication__Microsoft__ClientId`, `…__ClientSecret`, `…__TenantId` | Microsoft ile giriş. `TenantId` boşsa her Microsoft hesabı kullanılabilir; yalnızca kendi kuruluşunuz için kiracı kimliğinizi yazın |

Aynı yöntemle ezilebilen diğer bölümler: `Sms`, `EInvoice`, `Uetds`, `VknLookup`, `FileStorage`, `Geo`, `Orchestration`, `Packing`, `DrivingHours`, `NightlyMaintenance`, `Serilog`.

> **Uyarı:** `appsettings*.json` sürüm kontrolündedir. Gerçek anahtarları oraya yazmayın; geliştirmede `dotnet user-secrets`, üretimde ortam değişkenlerini kullanın.

## Docker

`docker-compose.yml` yerelde denemek içindir: PostGIS, API, konsol, portal ve mağazayı ayağa kaldırır. İlk derleme WebAssembly nedeniyle uzun sürer.

```bash
cp sample.env .env
```

`.env` içinde `POSTGRES_PASSWORD` değerini doldurun, ardından:

```bash
docker compose up -d --build
```

Konsol `http://localhost:8081`, portal `http://localhost:8082`, mağaza `http://localhost:8083`, API `http://localhost:8080` adresindedir. Portlar yalnızca kendi makinenize açılır ve API demo verisiyle başlar.

Üretimde web imajlarına `ROTA_API_BASE_URL` ile kendi API adresinizi verin; verilmezse imaj `https://api.rota.solutions` adresine bağlanır. API'nin önünde TLS sonlandıran bir ters vekil bulunmalıdır.

## Sürümler ve paketler

`v1.2.3` biçiminde bir etiket gönderildiğinde testler çalışır, imajlar GitHub Container Registry'ye yüklenir ve derlenmiş arşivlerle bir [GitHub sürümü](https://github.com/dakicksoft/rota/releases) açılır.

| İmaj | İçerik |
|---|---|
| `ghcr.io/dakicksoft/rota-api` | API |
| `ghcr.io/dakicksoft/rota-console` | Konsol |
| `ghcr.io/dakicksoft/rota-portal` | Müşteri portalı |
| `ghcr.io/dakicksoft/rota-store` | Mağaza |

## Katkı ve güvenlik

Katkı için [CONTRIBUTING.md](CONTRIBUTING.md), davranış kuralları için [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) dosyasına bakın. Güvenlik açıklarını issue açmadan, [SECURITY.md](SECURITY.md) içindeki özel kanaldan bildirin.

## Lisans

Rota, [GNU AGPL-3.0](LICENSE) ile lisanslanmıştır. Yazılımı kullanabilir, değiştirebilir ve dağıtabilirsiniz; değiştirilmiş bir sürümü ağ üzerinden hizmet olarak sunarsanız o sürümün kaynak kodunu kullanıcılarına açmanız gerekir. QuestPDF için ek izin ve üçüncü taraf bildirimleri [NOTICE.md](NOTICE.md) dosyasındadır.
