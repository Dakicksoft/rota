using System.Security.Claims;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Common;
using Rota.Domain.Compliance;
using Rota.Domain.Credit;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Flow;
using Rota.Domain.Inventory;
using Rota.Domain.Identities;
using Rota.Domain.Ledger;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Rota.Infrastructure.Persistence.Seed;

public class ApplicationDbContextInitializer(
    ILogger<ApplicationDbContextInitializer> logger,
    ApplicationDbContext context,
    UserManager<ApplicationUser> userManager,
    RoleManager<ApplicationRole> roleManager,
    IApiKeyService apiKeyService)
{
    /// <summary>
    /// PostgreSQL 18 öncesinde <c>uuidv7()</c> yerleşik değildir. Neredeyse her tablonun
    /// birincil anahtarı bu fonksiyonu varsayılan değer olarak kullandığı için,
    /// migration'lardan <b>önce</b> var olmalı — yoksa temiz bir veritabanına kurulum
    /// ilk tabloda düşer.
    ///
    /// <para>Test katmanı da boş bir veritabanına göç uyguluyor ve aynı önkoşula
    /// ihtiyaç duyuyor; SQL kopyalanmasın diye burada paylaşılıyor.</para>
    /// </summary>
    internal const string EnsureUuidV7Sql = """
        CREATE OR REPLACE FUNCTION public.uuidv7() RETURNS uuid
        LANGUAGE sql AS $$
          SELECT encode(
            set_bit(
              set_bit(
                overlay(uuid_send(gen_random_uuid())
                  placing substring(int8send(floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint) from 3)
                  from 1 for 6),
                52, 1),
              53, 1), 'hex')::uuid;
        $$;
        """;

    public async Task InitialiseAsync()
    {
        try
        {
            if (context.Database.IsRelational())
            {
                await context.Database.ExecuteSqlRawAsync(EnsureUuidV7Sql);
                await context.Database.MigrateAsync();
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An error occurred while initialising the database");
            throw;
        }
    }

    /// <summary>
    /// Sistem rollerini her ortamda, demo verisini yalnızca istendiğinde kurar.
    /// </summary>
    public async Task SeedAsync(bool includeDemoData)
    {
        try
        {
            await SeedRolesAsync();
            if (!includeDemoData) return;

            await SeedUsersAsync();
            await SeedDataAsync();
            // Storefront seed'i ayrı çağrılır: Fleet-Ops verisi zaten mevcut bir kurulumda da
            // (guard nedeniyle SeedDataAsync erken dönerken) mağaza demosunun eklenmesi gerekir.
            await SeedStorefrontAsync();
            // Vitrin verisi ayrı çağrılır ve her blok kendi guard'ını taşır: mevcut bir
            // kurulumda yalnızca eksik olan alanlar doldurulur, var olanlar çoğaltılmaz.
            await SeedDemoShowcaseAsync();
            context.ChangeTracker.Clear();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An error occurred while seeding the database");
            throw;
        }
    }

    /// <summary>
    /// Yerleşik (sistem) rolleri ASP.NET Identity rolleri olarak, izinleri de rol claim'leri
    /// (ClaimType "Permission") olarak idempotent seed eder. Roller globaldir; şirket-başı atama
    /// <see cref="CompanyUser.Role"/> ile yapılır. Fleetbase'in <c>create-permissions</c> karşılığı.
    /// </summary>
    private async Task SeedRolesAsync()
    {
        foreach (var def in SystemRoles.All)
        {
            var role = await roleManager.FindByNameAsync(def.Name);
            if (role is null)
            {
                role = new ApplicationRole(def.Name)
                {
                    DisplayName = def.DisplayName,
                    Description = def.Description,
                    IsSystem = true,
                };

                var result = await roleManager.CreateAsync(role);
                if (!result.Succeeded)
                {
                    logger.LogError("Rol '{Role}' oluşturulamadı: {Errors}", def.Name,
                        string.Join("; ", result.Errors.Select(e => e.Description)));
                    continue;
                }
            }

            // İzinleri (Permission claim'leri) idempotent ekle.
            var existing = (await roleManager.GetClaimsAsync(role))
                .Where(c => c.Type == Permissions.ClaimType)
                .Select(c => c.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var permission in def.Permissions)
            {
                if (existing.Contains(permission)) continue;
                await roleManager.AddClaimAsync(role, new Claim(Permissions.ClaimType, permission));
            }
        }
    }

    private async Task SeedUsersAsync()
    {
        if (await userManager.Users.AnyAsync()) return;
        var defaultPassword = "P@ssw0rd!";
        logger.LogInformation("Seeding users...");
        var adminUser = new ApplicationUser
        {
            UserName = "Administrator",
            FirstName = "Yönetici",
            LastName = "Rota",
            Provider = "Local",
            Email = "admin@rota.solutions",
            EmailConfirmed = true,
            TwoFactorEnabled = false,
            TimeZoneId = "Europe/Istanbul",
        };

        var demoUser = new ApplicationUser
        {
            UserName = "Demo",
            FirstName = "Demo",
            LastName = "Kullanıcı",
            Provider = "Local",
            Email = "demo@rota.solutions",
            EmailConfirmed = true,
            TimeZoneId = "Europe/Istanbul",
            TwoFactorEnabled = false,
        };

        await userManager.CreateAsync(adminUser, defaultPassword);
        await userManager.CreateAsync(demoUser, defaultPassword);

        // Demo tenant + üyelikler — çok-kiracılık akışını (login → CompanyId claim → query filter)
        // uçtan uca testlenebilir kılar. Role slug'ları SeedRolesAsync'teki global rollere işaret eder.
        // Demo kiracısı da gerçek akışın kullandığı üreticiden geçiyor: VKN'siz bir demo
        // şirketi, kayıt akışının ürettiğinden farklı bir kiracı sınardı.
        // 4540536920 algoritmik olarak geçerli, yalnızca geliştirme tohumunda kullanılan
        // bir numaradır.
        var company = Company.Register("Rota Demo Lojistik", "4540536920", "company_demo");
        context.Companies.Add(company);
        context.CompanyUsers.Add(CompanyUser.Create(adminUser.Id, company.Id, SystemRoles.Owner, isDefault: true));
        context.CompanyUsers.Add(CompanyUser.Create(demoUser.Id, company.Id, SystemRoles.Member, isDefault: true));
        await context.SaveChangesAsync();

        // Demo test API anahtarı (YALNIZCA geliştirme seed'i) — public /v1 API'yi test edilebilir kılar.
        // Sabit/bilinen anahtar; seed yalnızca geliştirmede ya da Seed:DemoData=true iken çalışır (bkz. InitializeDatabaseAsync).
        const string demoApiKey = "rota_test_demoSeedKeyForLocalDevelopmentOnly";
        var apiKey = ApiKey.Create(
            "Demo Test Anahtarı", ApiKeyEnvironment.Test, SystemRoles.Admin,
            demoApiKey[..20], apiKeyService.ComputeHash(demoApiKey));
        apiKey.CompanyId = company.Id;
        context.ApiKeys.Add(apiKey);

        // Varsayılan sipariş yapılandırması (standart teslimat akışı) — sipariş oluşturmayı
        // config-güdümlü akışla test edilebilir kılar.
        var orderConfig = OrderConfig.Create(
            "Standart Teslimat", "standart-teslimat", flow: OrderFlow.DefaultJson(), coreService: true);
        orderConfig.CompanyId = company.Id;
        context.OrderConfigs.Add(orderConfig);

        await context.SaveChangesAsync();
        logger.LogWarning("Demo API anahtarı (yalnızca dev): {ApiKey}", demoApiKey);
    }

    /// <summary>
    /// Geliştirme/demo Fleet-Ops verisi (İstanbul): adresler, müşteriler, araç/sürücü filosu, tarifeler
    /// ve farklı durumlarda siparişler. Konsol ekranlarını (pano, harita, dispatch) boş olmayan gerçekçi
    /// veriyle ayağa kaldırır ve PostGIS geometri sütunlarını canlı doğrular. Idempotent.
    /// </summary>
    private async Task SeedDataAsync()
    {
        if (await context.Places.IgnoreQueryFilters().AnyAsync()) return;

        var company = await context.Companies.IgnoreQueryFilters().FirstOrDefaultAsync();
        if (company is null) return;

        var companyId = company.Id;
        var orderConfigId = (await context.OrderConfigs.IgnoreQueryFilters().FirstOrDefaultAsync())?.Id;
        logger.LogInformation("Seeding data...");

        // Kiracı-kapsamlı entity'ler seed sırasında HTTP bağlamı (CompanyId claim'i) olmadan eklendiği
        // için TenantInterceptor devreye giremez; CompanyId'yi burada elle bağlıyoruz.
        var scoped = new List<ICompanyScoped>();
        T Track<T>(T entity) where T : ICompanyScoped
        {
            entity.CompanyId = companyId;
            scoped.Add(entity);
            return entity;
        }

        // --- Adresler (İstanbul) — konumlar PostGIS Point olarak yazılır.
        var places = new (string Name, string Type, string District, double Lng, double Lat)[]
        {
            ("Kadıköy Ana Depo", "warehouse", "Kadıköy", 29.0245, 40.9900),
            ("Levent Ofis", "office", "Beşiktaş", 29.0100, 41.0820),
            ("Beşiktaş Şube", "store", "Beşiktaş", 29.0060, 41.0430),
            ("Üsküdar Teslim Noktası", "customer", "Üsküdar", 29.0150, 41.0250),
            ("Maslak Plaza", "customer", "Sarıyer", 29.0180, 41.1100),
            ("Ataşehir Merkez", "customer", "Ataşehir", 29.1270, 40.9920),
        }.Select(p =>
        {
            var place = Place.Create(
                p.Name,
                new PlaceAddress(District: p.District, City: "İstanbul", Province: "İstanbul", Country: "TR"),
                p.Type);
            place.SetLocation(p.Lng, p.Lat);
            return Track(place);
        }).ToList();

        var depot = places[0];

        // --- Müşteriler ve tedarikçi
        var contacts = new[]
        {
            Contact.Create("Ayşe Yılmaz", "customer", "ayse@ornek.com", "+90 532 000 0001", placeId: places[3].Id),
            Contact.Create("Mehmet Demir", "customer", "mehmet@ornek.com", "+90 532 000 0002", placeId: places[4].Id),
            Contact.Create("Zeynep Kaya", "customer", "zeynep@ornek.com", "+90 532 000 0003", placeId: places[5].Id),
        }.Select(Track).ToList();

        var vendor = Track(Vendor.Create(
            "Anadolu Kargo A.Ş.", "carrier", "info@anadolukargo.com", "+90 212 000 0000",
            businessId: "1234567890", placeId: depot.Id));

        // --- Araçlar ve sürücüler (depo çevresine dağıtılmış canlı konumlar)
        var now = DateTime.UtcNow;
        var vehicleSpecs = new (string Name, string Plate, string Make, string Model, int Year, double Lng, double Lat)[]
        {
            ("Panelvan 1", "34 RTA 001", "Ford", "Transit", 2022, 29.0245, 40.9900),
            ("Panelvan 2", "34 RTA 002", "Mercedes", "Sprinter", 2021, 29.0310, 41.0050),
            ("Kamyonet 1", "34 RTA 003", "Iveco", "Daily", 2023, 28.9950, 41.0350),
            ("Motosiklet 1", "34 RTA 004", "Honda", "PCX", 2024, 29.0120, 41.0180),
        };

        var vehicles = vehicleSpecs.Select(v =>
        {
            var vehicle = Vehicle.Create(v.Name, v.Plate, v.Make, v.Model, v.Year);
            vehicle.UpdateLocation(v.Lng, v.Lat, now);
            vehicle.SetOnline(true);
            return Track(vehicle);
        }).ToList();

        // TCKN'ler algoritmik olarak geçerli test değerleridir, gerçek kişilere ait değildir —
        // e-İrsaliye şoför kimliği zorunlu tuttuğu için demo veride de dolu olmalı.
        var driverSpecs = new (string Name, string Phone, string License, string NationalId)[]
        {
            ("Ali Vural", "+90 533 000 0011", "34ABC001", "10000000146"),
            ("Hasan Çelik", "+90 533 000 0012", "34ABC002", "11111111110"),
            ("Emre Şahin", "+90 533 000 0013", "34ABC003", "12345678950"),
            ("Burak Aydın", "+90 533 000 0014", "34ABC004", "22222222220"),
        };

        var drivers = driverSpecs.Select((d, i) =>
        {
            var driver = Driver.Create(d.Name, d.Phone, null, d.License, vehicleId: vehicles[i].Id);
            driver.SetNationalId(d.NationalId);
            driver.UpdateLocation(vehicleSpecs[i].Lng, vehicleSpecs[i].Lat, now);
            // Çevrimiçilik artık son isteğin zamanından türetiliyor. Eskiden burada
            // SetOnline(true) vardı ve demo sürücüleri kalıcı olarak "çevrimiçi" gösteriyordu —
            // gerçek sürücüler ise hiç öyle görünemiyordu. Damga seed anına konuyor: demo
            // kurulumdan hemen sonra çalışır, sonra dürüstçe eskir.
            driver.Touch(now);
            driver.SetStatus("available");
            return Track(driver);
        }).ToList();

        // --- Filo + üyelikler
        var fleet = Track(Fleet.Create("İstanbul Avrupa Yakası", "delivery", "#1976d2"));
        var memberships = drivers.Select(d => FleetDriver.Create(fleet.Id, d.Id)).Cast<ICompanyScoped>()
            .Concat(vehicles.Select(v => FleetVehicle.Create(fleet.Id, v.Id)).Cast<ICompanyScoped>())
            .ToList();
        foreach (var m in memberships) m.CompanyId = companyId;

        // --- Tarifeler
        var rates = new[]
        {
            // 30 TL taban + km başına 10 TL (metre başına 1 kuruş) — TR şehir içi kurye fiyatına yakın.
            ServiceRate.Create("Şehir İçi Standart", RateCalculationMethod.PerMeter, baseFee: 3000,
                perUnitFee: 1, perUnitType: "m", serviceType: "delivery", orderConfigId: orderConfigId, estimatedDays: 1),
            ServiceRate.Create("Aynı Gün Ekspres", RateCalculationMethod.FixedRate, baseFee: 25000,
                serviceType: "delivery", orderConfigId: orderConfigId, estimatedDays: 1),
        }.Select(Track).ToList();

        // --- Ek hizmet tarifeleri (TR piyasa değerlerine yakın örnekler)
        var accessorialTariffs = new[]
        {
            // İlk 2 saat ücretsiz, sonrası saat başı 150 TL, günlük tavan 1.200 TL.
            AccessorialTariff.Create(AccessorialType.Detention, 15_000, "hour",
                freeUnits: 2, minimumCharge: 7_500, maximumCharge: 120_000),
            AccessorialTariff.Create(AccessorialType.ExtraStop, 20_000, "stop"),
            AccessorialTariff.Create(AccessorialType.Loading, 5_000, "item"),
            AccessorialTariff.Create(AccessorialType.Unloading, 5_000, "item"),
            AccessorialTariff.Create(AccessorialType.Tarp, 35_000, "trip"),
            AccessorialTariff.Create(AccessorialType.Hazmat, 75_000, "trip"),
            AccessorialTariff.Create(AccessorialType.CancelledOnArrival, 100_000, "trip"),
        }.Select(Track).ToList();

        // --- Yakıt farkı: motorin fiyat kademelerine göre navlun zammı
        // Fiyatlar kuruş/litre: 52,00 TL = 5.200 kuruş.
        var fuelSchedule = Track(FuelSurchargeSchedule.Create("Standart yakıt farkı", 52_00));
        var fuelBrackets = new[]
        {
            FuelSurchargeBracket.Create(fuelSchedule.Id, 0, 40_00, 0m),
            FuelSurchargeBracket.Create(fuelSchedule.Id, 40_00, 50_00, 4m),
            FuelSurchargeBracket.Create(fuelSchedule.Id, 50_00, 60_00, 8m),
            FuelSurchargeBracket.Create(fuelSchedule.Id, 60_00, null, 12m),
        }.Select(Track).ToList();

        // --- Yakıt ve arıza kayıtları
        var fuelReports = new[]
        {
            FuelReport.Create(vehicles[0].Id, drivers[0].Id, 45.5, "L", 92000, odometer: 128400,
                longitude: 29.0245, latitude: 40.9900),
            FuelReport.Create(vehicles[2].Id, drivers[2].Id, 62.0, "L", 125000, odometer: 96700,
                longitude: 28.9950, latitude: 41.0350),
        }.Select(Track).ToList();

        var issues = new[]
        {
            Issue.Create("Ön fren balatası aşınmış", "vehicle", "mechanical", "high",
                "Rutin kontrolde tespit edildi.", vehicles[1].Id, drivers[1].Id, longitude: 29.0310, latitude: 41.0050),
            Issue.Create("Soğutucu ünite arızası", "vehicle", "equipment", "medium",
                "Sıcaklık hedefin üzerinde seyrediyor.", vehicles[2].Id, drivers[2].Id),
        }.Select(Track).ToList();

        context.Places.AddRange(places);
        context.Contacts.AddRange(contacts);
        context.Vendors.Add(vendor);
        context.Vehicles.AddRange(vehicles);
        context.Drivers.AddRange(drivers);
        context.Fleets.Add(fleet);
        context.FleetDrivers.AddRange(memberships.OfType<FleetDriver>());
        context.FleetVehicles.AddRange(memberships.OfType<FleetVehicle>());
        context.ServiceRates.AddRange(rates);
        context.AccessorialTariffs.AddRange(accessorialTariffs);
        context.FuelSurchargeSchedules.Add(fuelSchedule);
        context.FuelSurchargeBrackets.AddRange(fuelBrackets);
        context.FuelReports.AddRange(fuelReports);
        context.Issues.AddRange(issues);
        await context.SaveChangesAsync();

        await SeedDemoOrdersAsync(companyId, orderConfigId, places, contacts, drivers, vehicles);
    }

    /// <summary>Demo mağazayı bir kez ekler; şirket veya adres yoksa (Fleet-Ops seed'i yapılmamışsa) atlar.</summary>
    private async Task SeedStorefrontAsync()
    {
        if (await context.Stores.IgnoreQueryFilters().AnyAsync()) return;

        var company = await context.Companies.IgnoreQueryFilters().FirstOrDefaultAsync();
        if (company is null) return;

        var places = await context.Places.IgnoreQueryFilters().OrderBy(p => p.Created).ToListAsync();
        var contacts = await context.Contacts.IgnoreQueryFilters().OrderBy(c => c.Created).ToListAsync();
        if (places.Count == 0 || contacts.Count == 0) return;

        await SeedDemoStorefrontAsync(company.Id, places, contacts);
    }

    /// <summary>
    /// Demo mağaza + katalog + ödeme geçidi (geliştirme). Müşteriye dönük <c>/storefront/v1</c>
    /// API'sini sabit bir mağaza anahtarıyla test edilebilir kılar; konsoldaki mağaza ekranlarını da
    /// doldurur. Anahtar sabittir ve yalnızca Development seed'inde üretilir.
    /// </summary>
    private async Task SeedDemoStorefrontAsync(
        Guid companyId, IReadOnlyList<Place> places, IReadOnlyList<Contact> contacts)
    {
        const string demoStoreKey = "store_demoStorefrontKeyForLocalDev";

        var store = Store.Create(
            "Rota Demo Market", demoStoreKey,
            "Geliştirme ortamı için örnek mağaza.", "TRY", "Europe/Istanbul", podMethod: "signature");
        store.CompanyId = companyId;
        store.SetOptions("""{"autoAccept":true,"autoDispatch":false}""");
        context.Stores.Add(store);

        // Şube: Kadıköy deposu — checkout'ta alım (pickup) adresi olarak kullanılır.
        var location = StoreLocation.Create(store.Id, places[0].Id, "Kadıköy Şube");
        location.CompanyId = companyId;
        context.StoreLocations.Add(location);

        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var hour = StoreHour.Create(location.Id, day, new TimeOnly(9, 0), new TimeOnly(22, 0));
            hour.CompanyId = companyId;
            context.StoreHours.Add(hour);
        }

        var category = Category.Create("Market", ownerId: store.Id, ownerType: "store");
        category.CompanyId = companyId;
        context.Categories.Add(category);

        var productSpecs = new (string Name, long Price, double Weight, string? Sku)[]
        {
            ("Su (5 L)", 4_500, 5.0, "SU-5L"),
            ("Ekmek", 1_500, 0.4, "EKM-01"),
            ("Süt (1 L)", 3_200, 1.0, "SUT-1L"),
            ("Yumurta (10'lu)", 8_900, 0.7, "YUM-10"),
        };

        foreach (var p in productSpecs)
        {
            var product = Product.Create(
                store.Id, p.Name, p.Price, categoryId: category.Id, sku: p.Sku,
                weight: p.Weight, weightUnit: "kg", status: ProductStatus.Published);
            product.CompanyId = companyId;
            product.SetAvailability(true);
            context.Products.Add(product);
        }

        // Kapıda ödeme: sağlayıcı yapılandırması gerektirmez, uçtan uca akış hemen denenebilir.
        var cashGateway = Gateway.Create(store.Id, "Kapıda Ödeme", "kapida-odeme", GatewayType.Cash, sandbox: false);
        cashGateway.CompanyId = companyId;
        context.Gateways.Add(cashGateway);

        // Mağaza sipariş akışı (kabul → hazırlanıyor → hazır → kurye → teslim).
        var storefrontConfig = OrderConfig.Create(
            "Mağaza Siparişi", "storefront", flow: OrderFlow.StorefrontJson(), coreService: false);
        storefrontConfig.CompanyId = companyId;
        context.OrderConfigs.Add(storefrontConfig);
        store.SetOrderConfig(storefrontConfig.Id);

        // Demo sepet — müşteri tarafı akışını (sepet → teklif → ödeme) hazır bulur.
        var cart = Cart.Create("demo-device", DateTime.UtcNow, "TRY", contacts[0].Id);
        cart.CompanyId = companyId;
        context.Carts.Add(cart);

        await context.SaveChangesAsync();
        logger.LogWarning("Demo mağaza anahtarı (yalnızca dev): {StoreKey}", demoStoreKey);
    }

    /// <summary>
    /// Farklı akış durumlarında demo siparişler üretir (created → dispatched → completed) — Kanban panosu
    /// ve dispatch ekranı dolu görünsün diye. <c>CreateOrderHandler</c> ile aynı nesne zincirini kurar.
    /// </summary>
    private async Task SeedDemoOrdersAsync(
        Guid companyId, Guid? orderConfigId,
        IReadOnlyList<Place> places, IReadOnlyList<Contact> contacts,
        IReadOnlyList<Driver> drivers, IReadOnlyList<Vehicle> vehicles)
    {
        var depot = places[0];
        var now = DateTime.UtcNow;

        var specs = new (string Status, int DropoffIndex, int CustomerIndex, int? DriverIndex, string Parcel, long Cod)[]
        {
            ("created",    3, 0, null, "Elektronik kutu",  45000),
            ("created",    4, 1, null, "Kırılabilir paket", 0),
            ("dispatched", 5, 2, 0,    "Gıda kolisi",      32000),
            ("started",    3, 0, 1,    "Yedek parça",       0),
            ("completed",  4, 1, 2,    "Ofis malzemesi",   18000),
        };

        foreach (var s in specs)
        {
            var payload = Payload.Create(
                depot.Id, places[s.DropoffIndex].Id, null, "package",
                s.Cod > 0 ? s.Cod : null, s.Cod > 0 ? "TRY" : null, null, s.Cod > 0 ? "cash" : "prepaid");
            payload.CompanyId = companyId;

            var order = Order.Create(
                payload.Id, "delivery", orderConfigId,
                contacts[s.CustomerIndex].Id, "contact",
                scheduledAt: now.AddHours(2), podRequired: true, podMethod: "signature");
            order.CompanyId = companyId;

            var tracking = TrackingNumber.Create(order.Id, "order");
            tracking.CompanyId = companyId;
            order.SetTrackingNumber(tracking.Id);

            var parcel = Parcel.Create(payload.Id, s.Parcel, "package", null, 3.2, "kg");
            parcel.CompanyId = companyId;

            var waypoints = new[]
            {
                Waypoint.Create(payload.Id, depot.Id, 1, "pickup", podRequired: false),
                Waypoint.Create(payload.Id, places[s.DropoffIndex].Id, 2, "dropoff", podRequired: true, podMethod: "signature"),
            };
            foreach (var w in waypoints) w.CompanyId = companyId;

            var statuses = new List<TrackingStatus>
            {
                TrackingStatus.Create(tracking.Id, "Oluşturuldu", "CREATED", "Sipariş oluşturuldu."),
            };

            // Durum ilerledikçe sürücü/araç ataması ve takip geçmişi birlikte ilerler.
            if (s.DriverIndex is { } di)
            {
                order.Assign(drivers[di].Id, vehicles[di].Id);
                order.Dispatch(now.AddMinutes(-90));
                statuses.Add(TrackingStatus.Create(tracking.Id, "Sevk Edildi", "DISPATCHED", "Sürücüye atandı."));

                if (s.Status is "started" or "completed")
                {
                    order.Start(now.AddMinutes(-60));
                    statuses.Add(TrackingStatus.Create(tracking.Id, "Yolda", "STARTED", "Sürücü yola çıktı."));
                }

                if (s.Status == "completed")
                {
                    order.Complete();
                    statuses.Add(TrackingStatus.Create(tracking.Id, "Teslim Edildi", "COMPLETED", "Teslimat tamamlandı."));
                }
            }

            foreach (var st in statuses) st.CompanyId = companyId;

            context.Payloads.Add(payload);
            context.Orders.Add(order);
            context.TrackingNumbers.Add(tracking);
            context.Parcels.Add(parcel);
            context.Waypoints.AddRange(waypoints);
            context.TrackingStatuses.AddRange(statuses);
        }

        await context.SaveChangesAsync();
        logger.LogInformation("Demo Fleet-Ops verisi eklendi ({Orders} sipariş).", specs.Length);
    }

    /// <summary>
    /// Panel ekranlarının boş açılmaması için vitrin verisi.
    ///
    /// <para>Her blok kendi guard'ını taşır: hem sıfırdan kurulumda hem de zaten veri
    /// bulunan bir veritabanında çalışır, yalnızca eksik olan alanı doldurur. Tek bir
    /// "veri var mı" kontrolüne bağlamak, sonradan eklenen özelliklerin ekranını
    /// sonsuza kadar boş bırakırdı.</para>
    /// </summary>
    private async Task SeedDemoShowcaseAsync()
    {
        var company = await context.Companies.IgnoreQueryFilters().FirstOrDefaultAsync();
        if (company is null) return;

        var companyId = company.Id;
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);

        T Scope<T>(T entity) where T : ICompanyScoped
        {
            entity.CompanyId = companyId;
            return entity;
        }

        var contacts = await context.Contacts.IgnoreQueryFilters()
            .Where(c => c.CompanyId == companyId).OrderBy(c => c.Created).ToListAsync();
        var drivers = await context.Drivers.IgnoreQueryFilters()
            .Where(d => d.CompanyId == companyId).OrderBy(d => d.Created).ToListAsync();
        var orders = await context.Orders.IgnoreQueryFilters()
            .Where(o => o.CompanyId == companyId).OrderBy(o => o.Created).ToListAsync();
        var vendor = await context.Vendors.IgnoreQueryFilters()
            .FirstOrDefaultAsync(v => v.CompanyId == companyId);

        await SeedFreightMatrixAsync(companyId, Scope);
        await SeedCreditRiskAsync(companyId, contacts, today, now, Scope);
        await SeedShipmentExceptionsAsync(companyId, orders, now, Scope);
        await SeedDiscountsAsync(companyId, now, Scope);
        await SeedDriverChatAsync(companyId, drivers, orders, now, Scope);
        await SeedAlertRulesAsync(companyId, Scope);
        await SeedNotificationsAsync(companyId, contacts, orders, now, Scope);
        await SeedWebhooksAsync(companyId, now, Scope);
        await SeedOrderReferencesAsync(companyId, orders, Scope);
        await SeedParcelScansAsync(companyId, orders, now, Scope);
        await SeedDelaysAsync(companyId, orders, now, Scope);
        await SeedSettlementAsync(companyId, vendor, today, now, Scope);
        await SeedBankingAsync(companyId, today, Scope);
        await SeedExchangeRatesAsync(companyId, today, Scope);
        await SeedFxInvoiceAsync(companyId, contacts, today, now, Scope);
        await SeedExpensesAsync(companyId, drivers, today, now, Scope);
        await SeedFixedAssetsAsync(companyId, today, Scope);
        await SeedTaxNumbersAsync(companyId);
        await SeedComplianceDocumentsAsync(companyId, drivers, today, Scope);
        await SeedDutyRecordsAsync(companyId, drivers, now, Scope);
        await SeedContractsAsync(companyId, contacts, vendor, today, now, Scope);
        await SeedEmployeesAsync(companyId, drivers, today, now, Scope);
        await SeedInventoryAsync(companyId, vendor, today, Scope);
        await SeedPurchaseOrdersAsync(companyId, vendor, today, Scope);
        await SeedPayrollParametersAsync(companyId, today, Scope);
        await SeedQuotationsAsync(companyId, contacts, today, now, Scope);
        await SeedReconciliationAsync(companyId, contacts, today, now, Scope);
        await SeedTripExpensesAsync(companyId, drivers, now, Scope);
    }

    /// <summary>
    /// Bordro parametreleri (asgari ücret, SGK/işsizlik oranları, gelir vergisi dilimleri).
    ///
    /// <para><b>Neden tohumlanıyor:</b> parametre yokken bordro ekranı hiçbir şey
    /// hesaplayamıyor — "parametreler tanımlı değil" deyip duruyordu. Bu değerler her yıl
    /// değişir; buradakiler <b>örnek</b>, gerçek kurulumda muhasebeciden alınıp ekrandan
    /// güncellenir.</para>
    /// </summary>
    private async Task SeedPayrollParametersAsync(
        Guid companyId, DateOnly today, Func<PayrollParameterSet, PayrollParameterSet> scope)
    {
        var year = today.Year;

        if (await context.PayrollParameterSets.IgnoreQueryFilters()
                .AnyAsync(p => p.CompanyId == companyId && p.Year == year)) return;

        context.PayrollParameterSets.Add(scope(PayrollParameterSet.Create(
            year, minimumWageGross: 26_005_50, sgkEmployeeRate: 0.14m,
            unemploymentEmployeeRate: 0.01m, sgkEmployerRate: 0.2075m,
            unemploymentEmployerRate: 0.02m, stampDutyRate: 0.00759m,
            severanceCeiling: 53_919_68,
            notes: "Örnek değerler — her yıl güncellenmeli.")));

        // Artan oranlı gelir vergisi tarifesi; üst dilimin tavanı yoktur.
        (long? Upper, decimal Rate)[] brackets =
        [
            (158_000_00, 0.15m), (330_000_00, 0.20m), (800_000_00, 0.27m),
            (4_300_000_00, 0.35m), (null, 0.40m),
        ];

        context.PayrollTaxBrackets.AddRange(brackets.Select((bracket, index) =>
        {
            var row = PayrollTaxBracket.Create(year, index, bracket.Upper, bracket.Rate);
            row.CompanyId = companyId;
            return row;
        }));

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Fiyat teklifleri — kazanma oranının ve kayıp nedeni dökümünün dolu görünmesi için
    /// dört farklı durumda: kabul, ret, açık ve revizyon zinciri.
    /// </summary>
    private async Task SeedQuotationsAsync(
        Guid companyId, IReadOnlyList<Contact> contacts, DateOnly today, DateTime now,
        Func<Quotation, Quotation> scope)
    {
        if (contacts.Count == 0) return;
        if (await context.Quotations.IgnoreQueryFilters().AnyAsync(q => q.CompanyId == companyId)) return;

        var sequence = 1;
        var lines = new List<QuotationLine>();

        Quotation Add(Contact customer, string title, string origin, string destination,
            long unitPrice, int quantity, int issuedDaysAgo, int validDays)
        {
            var issued = today.AddDays(-issuedDaysAgo);

            var quotation = scope(Quotation.Create(
                DocumentNumbers.Quotation(today.Year, sequence++), customer.Id, customer.Name,
                title, issued, issued.AddDays(validDays)));

            var line = QuotationLine.Create(
                quotation.Id, $"{origin}–{destination} parsiyel taşıma",
                quantity * 1000, unitPrice, VatRates.Standard, origin, destination, "sefer");

            line.CompanyId = companyId;
            lines.Add(line);
            quotation.Recalculate([line]);

            context.Quotations.Add(quotation);
            return quotation;
        }

        // Kabul edilen: kazanma oranının payı.
        var won = Add(contacts[0], "Yıllık parsiyel taşıma", "İstanbul", "Ankara",
            18_500_00, 40, issuedDaysAgo: 45, validDays: 30);
        won.Send(now.AddDays(-44));

        // Geçerlilik kabul anına göre sınanır: bugünü geçirmek, süresi o gün dolmamış
        // ama bugün dolmuş bir teklifi "kabul edilemez" yapardı.
        won.Accept(now.AddDays(-40), today.AddDays(-40));

        // Fiyattan kaybedilen: kayıp nedeni dökümü boş kalmasın.
        var lost = Add(contacts[Math.Min(1, contacts.Count - 1)], "Soğuk zincir sevkiyatı",
            "İzmir", "Bursa", 24_000_00, 24, issuedDaysAgo: 30, validDays: 21);
        lost.Send(now.AddDays(-29));
        lost.Reject(QuotationLossReason.Price, "Rakip sefer başına 2.000 ₺ altında verdi.", now.AddDays(-24));

        // Cevap bekleyen: açık teklif tutarı görünsün.
        var open = Add(contacts[Math.Min(2, contacts.Count - 1)], "Proje taşıması — 3 ay",
            "Kocaeli", "Adana", 31_000_00, 18, issuedDaysAgo: 6, validDays: 30);
        open.Send(now.AddDays(-5));

        context.QuotationLines.AddRange(lines);
        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Gönderilmiş bir mutabakat talebi — mektup PDF'i ve jeton akışı denenebilsin.
    /// </summary>
    private async Task SeedReconciliationAsync(
        Guid companyId, IReadOnlyList<Contact> contacts, DateOnly today, DateTime now,
        Func<ReconciliationRequest, ReconciliationRequest> scope)
    {
        if (contacts.Count == 0) return;
        if (await context.ReconciliationRequests.IgnoreQueryFilters()
                .AnyAsync(r => r.CompanyId == companyId)) return;

        var previous = today.AddMonths(-1);
        var customer = contacts[0];

        var request = scope(ReconciliationRequest.Create(
            $"MUT-{previous.Year}-0001", ReconciliationKind.CurrentAccount, customer.Id,
            "contact", customer.Name, previous.Year, previous.Month, 148_750_00, now.AddDays(-3),
            notes: "Dönem sonu cari mutabakatı."));

        request.Send(now.AddDays(-3));
        context.ReconciliationRequests.Add(request);

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Sefer masrafları — yakıt, köprü, harcırah. Kârlılık ekranındaki masraf sekmesi
    /// ve fiş ekleme bunlar olmadan boş kalıyordu.
    /// </summary>
    private async Task SeedTripExpensesAsync(
        Guid companyId, IReadOnlyList<Driver> drivers, DateTime now,
        Func<TripExpense, TripExpense> scope)
    {
        if (await context.TripExpenses.IgnoreQueryFilters().AnyAsync(e => e.CompanyId == companyId)) return;

        var manifest = await context.Manifests.IgnoreQueryFilters()
            .Where(m => m.CompanyId == companyId).OrderBy(m => m.Created).FirstOrDefaultAsync();

        if (manifest is null) return;

        var driverId = drivers.Count > 0 ? drivers[0].Id : (Guid?)null;

        (TripExpenseType Type, long Amount, string Description)[] rows =
        [
            // Yakıt ayrı tutuluyor (yakıt kaydı), buradakiler seferin üstüne binen
            // diğer kalemler.
            (TripExpenseType.Toll, 1_180_00, "Osmangazi + Kuzey Marmara HGS"),
            (TripExpenseType.PerDiem, 1_500_00, "Sürücü harcırahı — 2 gün"),
            (TripExpenseType.Parking, 220_00, "Ankara lojistik merkezi otopark"),
            (TripExpenseType.Accommodation, 1_950_00, "Sürücü konaklaması — 1 gece"),
        ];

        context.TripExpenses.AddRange(rows.Select((row, index) => scope(TripExpense.Create(
            manifest.Id, row.Type, row.Amount, now.AddDays(-4).AddHours(index * 3),
            row.Description, driverId, isReimbursable: row.Type == TripExpenseType.PerDiem))));

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Banka hesabı ve ekstre. Hareketler yalnızca <c>Unmatched</c>/<c>Suggested</c>
    /// bırakılır: "eşleşti" demek yevmiye kaydı doğurur, tohumlamada defter yazılmaz.
    /// </summary>
    private async Task SeedBankingAsync(
        Guid companyId, DateOnly today, Func<BankTransaction, BankTransaction> scope)
    {
        if (await context.BankAccounts.IgnoreQueryFilters().AnyAsync(a => a.CompanyId == companyId)) return;

        var account = BankAccount.Create(
            "Ana hesap", "Ziraat Bankası", "Kadıköy", "TR33 0006 1005 1978 6457 8413 26");
        account.CompanyId = companyId;

        context.BankAccounts.Add(account);
        await context.SaveChangesAsync();

        // Açık faturalar aday havuzu; ekstre satırları bunlara karşılık gelir.
        var invoices = await context.LedgerInvoices.IgnoreQueryFilters()
            .Where(i => i.CompanyId == companyId && i.Balance > 0)
            .ToListAsync();

        var candidates = invoices
            .Select(i => new MatchCandidate(i.Id, "invoice", i.Number, "", i.Balance, i.DueDate))
            .ToList();

        var rows = new List<BankTransaction>();

        // Belge numarası açıklamada: motorun kesin bulduğu satır.
        if (invoices.FirstOrDefault(i => i.Number.EndsWith("0041", StringComparison.Ordinal)) is { } cited)
            rows.Add(BankTransaction.Create(account.Id, today.AddDays(-3),
                $"GELEN HAVALE {cited.Number} FATURA ODEMESI", cited.Balance, "DEK-884213"));

        // Aynı tutar ama açıklamada iz yok: kullanıcı onayı bekleyen satır.
        if (invoices.FirstOrDefault(i => i.Number.EndsWith("0052", StringComparison.Ordinal)) is { } plain)
            rows.Add(BankTransaction.Create(account.Id, today.AddDays(-1),
                "GELEN HAVALE", plain.Balance, "DEK-884517"));

        rows.Add(BankTransaction.Create(account.Id, today.AddDays(-2),
            "EFT MASRAFI", -12_50, "MSR-1102"));
        rows.Add(BankTransaction.Create(account.Id, today.AddDays(-6),
            "AKARYAKIT ODEMESI POS", -8_450_00, "POS-77120"));

        foreach (var row in rows)
        {
            scope(row);

            var suggestion = BankStatementMatcher.Suggest(
                new BankLine(row.TransactionDate, row.Description, row.Amount, row.Reference), candidates);

            // Kesin olan da öneri olarak bırakılır; onayı kullanıcı verir, kayıt o an düşer.
            if (suggestion is not null)
                row.Suggest(suggestion.Candidate.TargetId, suggestion.Candidate.TargetType, suggestion.Reason);
        }

        context.BankTransactions.AddRange(rows);
        account.ApplyStatement(rows.Sum(r => r.Amount), rows.Max(r => r.TransactionDate));

        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Kur tablosu tohumu. TCMB'ye çıkmadan da döviz ekranı ve dönem sonu değerleme
    /// çalışabilsin diye son on iş gününe yaklaşık kurlar yazılır — kaynak <c>manual</c>
    /// işaretlenir ki gerçek bültenle karışmasın.
    /// </summary>
    private async Task SeedExchangeRatesAsync(
        Guid companyId, DateOnly today, Func<ExchangeRate, ExchangeRate> scope)
    {
        if (await context.ExchangeRates.IgnoreQueryFilters().AnyAsync(r => r.CompanyId == companyId)) return;

        // Hafta sonu atlanır: TCMB o günler bülten yayımlamaz, geri düşme kuralı da
        // ancak boşluk varsa görülebilir.
        var seeds = new (string Currency, decimal Start, decimal Step)[]
        {
            ("USD", 34.1200m, 0.0450m),
            ("EUR", 37.4500m, 0.0620m),
            ("GBP", 43.2000m, 0.0380m),
        };

        var records = new List<ExchangeRate>();
        var day = today;
        var written = 0;

        while (written < 10)
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                day = day.AddDays(-1);
                continue;
            }

            foreach (var (currency, start, step) in seeds)
            {
                var buying = start - step * written;
                records.Add(scope(ExchangeRate.Create(
                    currency, day, decimal.Round(buying, 4), decimal.Round(buying * 1.002m, 4),
                    decimal.Round(buying * 0.999m, 4), decimal.Round(buying * 1.004m, 4),
                    source: ExchangeRate.SourceManual)));
            }

            written++;
            day = day.AddDays(-1);
        }

        context.ExchangeRates.AddRange(records);
        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Döviz faturası. Kur tablosu dolu olsa bile açık bir döviz belgesi yoksa dönem sonu
    /// değerleme ekranı boş açılır ve kur farkının çalıştığı görülmez.
    /// </summary>
    private async Task SeedFxInvoiceAsync(
        Guid companyId, IReadOnlyList<Contact> contacts, DateOnly today, DateTime now,
        Func<LedgerInvoice, LedgerInvoice> scope)
    {
        if (await context.LedgerInvoices.IgnoreQueryFilters()
                .AnyAsync(i => i.CompanyId == companyId && i.Currency != ExchangeRate.BaseCurrency)) return;

        var customer = contacts.FirstOrDefault(c => c.IsCustomer);
        if (customer is null) return;

        // Kayıt kuru en eski tohum kurudur; bugünkü kurla arada gerçek bir fark oluşur.
        var booked = await context.ExchangeRates.IgnoreQueryFilters()
            .Where(r => r.CompanyId == companyId && r.Currency == "USD")
            .OrderBy(r => r.RateDate)
            .FirstOrDefaultAsync();

        if (booked?.PerUnit() is not { } bookedRate) return;

        var invoice = scope(LedgerInvoice.Create(
            "FTR-2026-0061", booked.RateDate, customer.Id, "contact",
            dueDate: today.AddDays(30), currency: "USD"));

        invoice.Recalculate([LedgerInvoiceItem.Create(
            invoice.Id, "Uluslararası taşıma bedeli", 12_500_00, taxRate: 0)]);

        invoice.MarkSent(now.AddDays(-10));
        invoice.SetExchangeRate(bookedRate);

        context.LedgerInvoices.Add(invoice);
        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Masraf fişi ve yol avansı. Her durumdan birer örnek: onay bekleyen, onaylanıp
    /// ödenmemiş ve avanstan mahsup edilmiş. Tohumda muhasebe kaydı yazılmaz — deftere
    /// giriş servisin işidir; fişler bu yüzden Draft/Submitted bırakılır.
    /// </summary>
    private async Task SeedExpensesAsync(
        Guid companyId, IReadOnlyList<Driver> drivers, DateOnly today, DateTime now,
        Func<ExpenseClaim, ExpenseClaim> scope)
    {
        if (await context.ExpenseClaims.IgnoreQueryFilters().AnyAsync(c => c.CompanyId == companyId)) return;

        var driver = drivers.FirstOrDefault();

        var advance = CashAdvance.Create(
            $"AVN-{today.Year}-0001", driver?.Name ?? "Ahmet Yılmaz", 5_000_00,
            today.AddDays(-7), driver?.Id, notes: "Ankara–Adana seferi yol avansı");
        advance.CompanyId = companyId;

        context.CashAdvances.Add(advance);
        await context.SaveChangesAsync();

        var claims = new List<(ExpenseClaim Claim, ExpenseClaimLine[] Lines, bool Submit)>();

        var office = scope(ExpenseClaim.Create(
            $"MSR-{today.Year}-0001", "Ofis giderleri", today.AddDays(-3),
            ExpensePaymentMethod.CompanyBank));

        claims.Add((office, [
            ExpenseClaimLine.Create(office.Id, ExpenseCategory.Office, "Ofis kirası", today.AddDays(-3),
                18_000_00, 0.20m, ExpenseDocumentKind.Invoice, "FTR-KIRA-0512", "Yıldız Gayrimenkul"),
            ExpenseClaimLine.Create(office.Id, ExpenseCategory.Communication, "İnternet ve telefon",
                today.AddDays(-3), 2_400_00, 0.20m, ExpenseDocumentKind.Invoice, "TT-8842"),
        ], true));

        var personal = scope(ExpenseClaim.Create(
            $"MSR-{today.Year}-0002", "Kırtasiye ve ikram", today.AddDays(-2)));

        claims.Add((personal, [
            // Fişle alınan kalem: KDV indirilemez, gidere eklenir.
            ExpenseClaimLine.Create(personal.Id, ExpenseCategory.Supplies, "Kırtasiye alışverişi",
                today.AddDays(-2), 640_00, 0.20m, ExpenseDocumentKind.Receipt, "0004512"),
            ExpenseClaimLine.Create(personal.Id, ExpenseCategory.Personnel, "Toplantı ikramı",
                today.AddDays(-2), 380_00, 0.10m, ExpenseDocumentKind.Receipt, "0004518"),
        ], true));

        var travel = scope(ExpenseClaim.Create(
            $"MSR-{today.Year}-0003", "Adana seferi yol masrafı", today.AddDays(-1),
            ExpensePaymentMethod.FromAdvance, driverId: driver?.Id, cashAdvanceId: advance.Id));

        claims.Add((travel, [
            ExpenseClaimLine.Create(travel.Id, ExpenseCategory.Travel, "Konaklama", today.AddDays(-1),
                1_200_00, 0.10m, ExpenseDocumentKind.Invoice, "OTL-2291", "Seyhan Otel"),
            ExpenseClaimLine.Create(travel.Id, ExpenseCategory.VehicleMaintenance, "Lastik tamiri",
                today.AddDays(-1), 850_00, 0.20m, ExpenseDocumentKind.Receipt),
        ], false));

        foreach (var (claim, lines, submit) in claims)
        {
            foreach (var line in lines) line.CompanyId = companyId;

            claim.Recalculate(lines);
            if (submit) claim.Submit(now);

            context.ExpenseClaims.Add(claim);
            context.ExpenseClaimLines.AddRange(lines);
        }

        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Sabit kıymet defteri. Filo araçları en büyük varlıktır; kıymet olmadan amortisman
    /// ekranı boş açılır. Tohumda amortisman tahakkuku yazılmaz — deftere giriş servisin
    /// işidir, kıymetler birikmiş amortismanı sıfır olarak başlar.
    /// </summary>
    private async Task SeedFixedAssetsAsync(
        Guid companyId, DateOnly today, Func<FixedAsset, FixedAsset> scope)
    {
        if (await context.FixedAssets.IgnoreQueryFilters().AnyAsync(a => a.CompanyId == companyId)) return;

        var vehicles = await context.Vehicles.IgnoreQueryFilters()
            .Where(v => v.CompanyId == companyId).OrderBy(v => v.Created).Take(2).ToListAsync();

        var assets = new List<FixedAsset>();
        var sequence = 1;

        FixedAsset Add(
            string name, AssetClass assetClass, int monthsAgo, long cost, int life,
            DepreciationMethod method = DepreciationMethod.StraightLine, Guid? vehicleId = null)
        {
            var asset = scope(FixedAsset.Create(
                $"SK-{today.Year}-{sequence++:D4}", name, assetClass,
                today.AddMonths(-monthsAgo), cost, life, method, vehicleId: vehicleId));

            assets.Add(asset);
            return asset;
        }

        // Çekici: azalan bakiyeler, ilk yıl tam amortisman (kıst yalnızca binek otoda).
        Add(vehicles.ElementAtOrDefault(0)?.Name ?? "Çekici", AssetClass.Vehicle, 14,
            2_850_000_00, 5, DepreciationMethod.DecliningBalance, vehicles.ElementAtOrDefault(0)?.Id);

        Add(vehicles.ElementAtOrDefault(1)?.Name ?? "Kamyon", AssetClass.Vehicle, 8,
            1_450_000_00, 5, vehicleId: vehicles.ElementAtOrDefault(1)?.Id);

        // Binek oto: kıst kuralının tabloda görünmesi için yıl ortasında alınmış.
        Add("Müdür aracı", AssetClass.PassengerCar, 4, 1_250_000_00, 5);

        Add("Forklift 2.5 ton", AssetClass.Machinery, 20, 480_000_00, 10);
        Add("Ofis mobilya ve bilgisayar", AssetClass.Fixture, 26, 165_000_00, 5);
        Add("Filo takip yazılımı lisansı", AssetClass.Rights, 10, 90_000_00, 3);

        context.FixedAssets.AddRange(assets);
        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Cari vergi numaraları. Ba/Bs bildirimi cari bazında VKN ile verilir; numarası
    /// olmayan cari bildirime giremez ve ekran boş görünür. Numaralar algoritmik olarak
    /// geçerli ama gerçek bir mükellefe ait değildir.
    /// </summary>
    private async Task SeedTaxNumbersAsync(Guid companyId)
    {
        var contacts = await context.Contacts.IgnoreQueryFilters()
            .Where(c => c.CompanyId == companyId && c.TaxNumber == null)
            .OrderBy(c => c.Created)
            .ToListAsync();

        var vendors = await context.Vendors.IgnoreQueryFilters()
            .Where(v => v.CompanyId == companyId && v.TaxNumber == null)
            .OrderBy(v => v.Created)
            .ToListAsync();

        if (contacts.Count == 0 && vendors.Count == 0) return;

        var offices = new[] { "Kadıköy", "Beşiktaş", "Ostim", "Konak", "Seyhan" };
        var seed = 1_000_000_00L;

        foreach (var contact in contacts)
            contact.SetTaxIdentity($"{seed++:D10}", offices[contacts.IndexOf(contact) % offices.Length]);

        foreach (var vendor in vendors)
            vendor.SetTaxIdentity($"{seed++:D10}", offices[vendors.IndexOf(vendor) % offices.Length]);

        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Araç ve sürücü belgeleri. Filo uygunluk panosunun anlamlı olması için üç durum
    /// birden tohumlanır: geçerli, süresi yaklaşan ve dolmuş. Son durum bir aracı
    /// bilerek "yola çıkamaz" hâline getirir — kontrolün çalıştığı ekranda görülsün.
    /// </summary>
    private async Task SeedComplianceDocumentsAsync(
        Guid companyId, IReadOnlyList<Driver> drivers, DateOnly today,
        Func<ComplianceDocument, ComplianceDocument> scope)
    {
        if (await context.ComplianceDocuments.IgnoreQueryFilters()
                .AnyAsync(d => d.CompanyId == companyId)) return;

        var vehicles = await context.Vehicles.IgnoreQueryFilters()
            .Where(v => v.CompanyId == companyId).OrderBy(v => v.Created).ToListAsync();

        if (vehicles.Count == 0 && drivers.Count == 0) return;

        var documents = new List<ComplianceDocument>();

        void Add(DocumentHolderType holderType, Guid holderId, ComplianceDocumentType type,
            int expiresInDays, string prefix, int index)
        {
            var months = ComplianceDocument.DefaultValidityMonths(type);
            var expires = months is null ? (DateOnly?)null : today.AddDays(expiresInDays);
            var issued = expires?.AddMonths(-(months ?? 12)) ?? today.AddYears(-3);

            documents.Add(scope(ComplianceDocument.Create(
                holderType, holderId, type, issued, expires,
                $"{prefix}-{index:D5}", "TÜVTÜRK")));
        }

        var vehicleTypes = ComplianceDocument.TypesFor(DocumentHolderType.Vehicle)
            .Where(ComplianceDocument.IsBlocking).ToList();

        for (var i = 0; i < vehicles.Count; i++)
        {
            foreach (var type in vehicleTypes)
            {
                // İlk aracın muayenesi bilerek dolmuş, ikincisinin sigortası yaklaşıyor.
                var days = (i, type) switch
                {
                    (0, ComplianceDocumentType.Inspection) => -12,
                    (1, ComplianceDocumentType.TrafficInsurance) => 18,
                    _ => 200 + i * 30,
                };

                Add(DocumentHolderType.Vehicle, vehicles[i].Id, type, days, "ARC", i * 10 + (int)type);
            }
        }

        var driverTypes = ComplianceDocument.TypesFor(DocumentHolderType.Driver)
            .Where(ComplianceDocument.IsBlocking).ToList();

        for (var i = 0; i < drivers.Count; i++)
        {
            foreach (var type in driverTypes)
            {
                // İkinci sürücünün psikoteknik belgesi 9 gün sonra doluyor.
                var days = (i, type) switch
                {
                    (1, ComplianceDocumentType.Psychotechnical) => 9,
                    _ => 400 + i * 40,
                };

                Add(DocumentHolderType.Driver, drivers[i].Id, type, days, "SRC", i * 10 + (int)type);
            }
        }

        context.ComplianceDocuments.AddRange(documents);
        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Sürücü çalışma kayıtları. Ekranın anlamlı olması için üç profil: kuralına uyan,
    /// mola sınırına dayanmış ve kesintisiz sürüşü aşmış sürücü.
    /// </summary>
    private async Task SeedDutyRecordsAsync(
        Guid companyId, IReadOnlyList<Driver> drivers, DateTime now,
        Func<DutyRecord, DutyRecord> scope)
    {
        if (drivers.Count == 0) return;
        if (await context.DutyRecords.IgnoreQueryFilters().AnyAsync(r => r.CompanyId == companyId)) return;

        var records = new List<DutyRecord>();

        void Add(Guid driverId, DutyActivity activity, int startsMinutesAgo, int endsMinutesAgo)
        {
            records.Add(scope(DutyRecord.Create(
                driverId, activity, now.AddMinutes(-startsMinutesAgo),
                endsMinutesAgo == 0 ? null : now.AddMinutes(-endsMinutesAgo),
                DutySource.Tachograph)));
        }

        // Birinci sürücü: dün dinlenmiş, bugün kurala uygun sürüyor.
        var first = drivers[0].Id;
        Add(first, DutyActivity.Rest, 1_500, 900);
        Add(first, DutyActivity.Driving, 900, 630);
        Add(first, DutyActivity.Rest, 630, 585);
        Add(first, DutyActivity.Driving, 585, 480);

        if (drivers.Count > 1)
        {
            // İkinci sürücü: kesintisiz sürüş sınırına dayanmış, molası yaklaşıyor.
            var second = drivers[1].Id;
            Add(second, DutyActivity.Rest, 1_400, 800);
            Add(second, DutyActivity.Driving, 260, 0);
        }

        if (drivers.Count > 2)
        {
            // Üçüncü sürücü: kesintisiz 5 saat — ihlal ekranda görünsün.
            var third = drivers[2].Id;
            Add(third, DutyActivity.Rest, 1_600, 1_000);
            Add(third, DutyActivity.Driving, 300, 0);
        }

        context.DutyRecords.AddRange(records);
        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Müşteri ve taşıyıcı sözleşmeleri. Biri bilerek fesih bildirim tarihi geçmiş
    /// durumda tohumlanır — uzamayı engelleme fırsatının kaçtığı ekranda görülsün.
    /// </summary>
    private async Task SeedContractsAsync(
        Guid companyId, IReadOnlyList<Contact> contacts, Vendor? vendor, DateOnly today,
        DateTime now, Func<Contract, Contract> scope)
    {
        if (await context.Contracts.IgnoreQueryFilters().AnyAsync(c => c.CompanyId == companyId)) return;

        var customers = contacts.Where(c => c.IsCustomer).Take(2).ToList();
        if (customers.Count == 0) return;

        var tariff = await context.FreightTariffs.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.CompanyId == companyId);

        var contracts = new List<Contract>();
        var terms = new List<ContractTerm>();
        var sequence = 1;

        Contract Add(
            string title, ContractKind kind, Guid partyId, string partyName,
            int startsMonthsAgo, int endsInDays, bool autoRenews, Guid? tariffId,
            params (ContractTermType Type, long Value)[] values)
        {
            var contract = scope(Contract.Create(
                $"SZL-{today.Year}-{sequence++:D4}", title, kind, partyId, partyName,
                today.AddMonths(-startsMonthsAgo), today.AddDays(endsInDays), autoRenews,
                freightTariffId: tariffId));

            contract.Activate(now);
            contracts.Add(contract);

            foreach (var (type, value) in values)
            {
                var term = ContractTerm.Create(contract.Id, type, value);
                term.CompanyId = companyId;
                terms.Add(term);
            }

            return contract;
        }

        // Bildirim süresi 30 gün ama bitişe 22 gün kaldı: tarih geçmiş, sözleşme uzayacak.
        Add("Yıllık taşıma sözleşmesi", ContractKind.Customer, customers[0].Id, customers[0].Name,
            11, 22, autoRenews: true, tariff?.Id,
            (ContractTermType.PaymentTermDays, 45),
            (ContractTermType.FreeWaitingMinutes, 120),
            (ContractTermType.DemurrageHourlyRate, 350_00),
            (ContractTermType.NoticePeriodDays, 30));

        if (customers.Count > 1)
            Add("Parsiyel taşıma protokolü", ContractKind.Customer, customers[1].Id, customers[1].Name,
                4, 240, autoRenews: false, tariff?.Id,
                (ContractTermType.PaymentTermDays, 30),
                (ContractTermType.MinimumMonthlyLoads, 20),
                (ContractTermType.LiabilityCap, 250_000_00));

        if (vendor is not null)
            Add("Taşeron nakliye sözleşmesi", ContractKind.Carrier, vendor.Id, vendor.Name,
                8, 120, autoRenews: true, null,
                (ContractTermType.PaymentTermDays, 60),
                (ContractTermType.LatePenaltyPerTrip, 1_500_00),
                (ContractTermType.NoticePeriodDays, 60));

        context.Contracts.AddRange(contracts);
        context.ContractTerms.AddRange(terms);
        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Personel kartları ve izin talepleri. Kıdemler bilerek farklı dilimlerden seçildi:
    /// izin hakkının kıdemle değiştiği ekranda görülsün.
    /// </summary>
    private async Task SeedEmployeesAsync(
        Guid companyId, IReadOnlyList<Driver> drivers, DateOnly today, DateTime now,
        Func<Employee, Employee> scope)
    {
        if (await context.Employees.IgnoreQueryFilters().AnyAsync(e => e.CompanyId == companyId)) return;

        var employees = new List<Employee>();
        var sequence = 1;

        Employee Add(
            string name, int serviceYears, long salary, Department department, string position,
            Guid? driverId = null)
        {
            var employee = scope(Employee.Create(
                $"PRS-{sequence++:D4}", name, today.AddYears(-serviceYears).AddDays(-20), salary,
                department, position, driverId: driverId));

            employees.Add(employee);
            return employee;
        }

        // Sürücüler kıdem dilimlerini kapsayacak biçimde: 2, 7 ve 16 yıl.
        var spans = new[] { 2, 7, 16 };

        for (var i = 0; i < drivers.Count && i < spans.Length; i++)
            Add(drivers[i].Name, spans[i], 62_000_00 + i * 4_000_00, Department.Fleet,
                "Uzun yol şoförü", drivers[i].Id);

        var planner = Add("Elif Korkmaz", 4, 78_000_00, Department.Operations, "Operasyon uzmanı");
        Add("Serkan Aksoy", 9, 95_000_00, Department.Finance, "Muhasebe müdürü");
        Add("Deniz Arslan", 1, 55_000_00, Department.Warehouse, "Depo görevlisi");

        context.Employees.AddRange(employees);
        await context.SaveChangesAsync();

        // Bir onaylı, bir bekleyen izin: onay kuyruğu boş görünmesin.
        var requests = new List<LeaveRequest>
        {
            LeaveRequest.Create(planner.Id, LeaveType.Annual,
                today.AddDays(-20), today.AddDays(-16), 5, "Yıllık izin"),
            LeaveRequest.Create(employees[0].Id, LeaveType.Annual,
                today.AddDays(14), today.AddDays(18), 5, "Aile ziyareti"),
        };

        requests[0].Approve(Guid.Empty, now.AddDays(-25));

        foreach (var request in requests) request.CompanyId = companyId;

        context.LeaveRequests.AddRange(requests);
        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Depo ve stok. Bir kalem bilerek kritik seviyenin altında bırakılır; ortalama
    /// maliyetin farklı fiyatlı girişlerle nasıl kaydığı da görünsün diye bir kaleme iki
    /// giriş yapılır.
    /// </summary>
    private async Task SeedInventoryAsync(
        Guid companyId, Vendor? vendor, DateOnly today, Func<StockItem, StockItem> scope)
    {
        if (await context.StockItems.IgnoreQueryFilters().AnyAsync(i => i.CompanyId == companyId)) return;

        var main = Warehouse.Create("MRK", "Merkez depo");
        var branch = Warehouse.Create("ANK", "Ankara şube deposu");
        main.CompanyId = branch.CompanyId = companyId;

        context.Warehouses.AddRange(main, branch);
        await context.SaveChangesAsync();

        var definitions = new (string Code, string Name, StockCategory Category, string Unit,
            decimal Reorder, decimal Quantity, long UnitCost)[]
        {
            ("FLT-001", "Yağ filtresi", StockCategory.SparePart, "adet", 10, 24, 480_00),
            ("LST-315", "315/80 R22.5 lastik", StockCategory.Tyre, "adet", 8, 6, 12_500_00),
            ("YAG-15W40", "15W40 motor yağı", StockCategory.Fuel, "lt", 100, 340, 195_00),
            ("PLT-EUR", "Euro palet", StockCategory.Packaging, "adet", 50, 180, 320_00),
        };

        var items = new List<StockItem>();
        var balances = new List<StockBalance>();
        var movements = new List<StockMovement>();

        foreach (var definition in definitions)
        {
            var item = scope(StockItem.Create(
                definition.Code, definition.Name, definition.Category, definition.Unit,
                StockValuation.ToScale(definition.Reorder), vendor?.Id));

            var quantity = StockValuation.ToScale(definition.Quantity);
            var effect = StockValuation.Receive(StockPosition.Empty, quantity, definition.UnitCost);

            item.Apply(effect);
            items.Add(item);

            var balance = StockBalance.Create(item.Id, main.Id, quantity);
            balance.CompanyId = companyId;
            balances.Add(balance);

            var movement = StockMovement.Create(
                item.Id, main.Id, StockMovementType.Opening, effect, definition.UnitCost,
                today.AddDays(-45), reference: "Açılış sayımı");

            movement.CompanyId = companyId;
            movements.Add(movement);
        }

        // Filtreye ikinci ve pahalı bir giriş: ortalama maliyet 480'den yukarı kayar.
        var filter = items[0];
        var extra = StockValuation.Receive(filter.Position, StockValuation.ToScale(6), 560_00);
        filter.Apply(extra);
        balances[0].Adjust(StockValuation.ToScale(6));

        var extraMovement = StockMovement.Create(
            filter.Id, main.Id, StockMovementType.Purchase, extra, 560_00,
            today.AddDays(-12), reference: "SAS-2026-0114");

        extraMovement.CompanyId = companyId;
        movements.Add(extraMovement);

        context.StockItems.AddRange(items);
        context.StockBalances.AddRange(balances);
        context.StockMovements.AddRange(movements);

        await context.SaveChangesAsync();
    }


    /// <summary>
    /// Satın alma siparişleri. Biri onaylı ve mal bekliyor, biri kısmen teslim alınmış —
    /// üçlü eşleştirmenin neden teslim alınan miktara baktığı ekranda görülsün.
    /// </summary>
    private async Task SeedPurchaseOrdersAsync(
        Guid companyId, Vendor? vendor, DateOnly today, Func<PurchaseOrder, PurchaseOrder> scope)
    {
        if (vendor is null) return;
        if (await context.PurchaseOrders.IgnoreQueryFilters().AnyAsync(o => o.CompanyId == companyId)) return;

        var warehouse = await context.Warehouses.IgnoreQueryFilters()
            .FirstOrDefaultAsync(w => w.CompanyId == companyId && w.Code == "MRK");

        var items = await context.StockItems.IgnoreQueryFilters()
            .Where(i => i.CompanyId == companyId).OrderBy(i => i.Code).ToListAsync();

        if (warehouse is null || items.Count < 2) return;

        var orders = new List<PurchaseOrder>();
        var lines = new List<PurchaseOrderLine>();
        var sequence = 1;

        PurchaseOrder Add(
            int orderedDaysAgo, PurchaseOrderStatus target,
            params (StockItem Item, decimal Quantity, long UnitPrice, decimal Received)[] rows)
        {
            var order = scope(PurchaseOrder.Create(
                $"SAS-{today.Year}-{sequence++:D4}", vendor.Id, vendor.Name, warehouse.Id,
                today.AddDays(-orderedDaysAgo), today.AddDays(7)));

            var orderLines = rows.Select((row, index) =>
            {
                var line = PurchaseOrderLine.Create(
                    order.Id, row.Item.Id, row.Item.Name,
                    StockValuation.ToScale(row.Quantity), row.UnitPrice, sequence: index);

                line.CompanyId = companyId;
                if (row.Received > 0) line.Receive(StockValuation.ToScale(row.Received));

                return line;
            }).ToList();

            order.Recalculate(orderLines);
            order.Submit();

            if (target != PurchaseOrderStatus.Submitted)
            {
                order.Approve();

                if (target is PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received)
                    order.UpdateReceiptStatus(orderLines.All(l => l.IsFullyReceived));
            }

            orders.Add(order);
            lines.AddRange(orderLines);
            return order;
        }

        // Onaylı, mal bekliyor.
        Add(6, PurchaseOrderStatus.Approved, (items[1], 12, 12_400_00, 0));

        // Kısmen teslim: 20 sipariş, 8 geldi. Fatura eşleştirmesi 8 üzerinden yapılmalı.
        Add(14, PurchaseOrderStatus.PartiallyReceived, (items[0], 20, 470_00, 8));

        context.PurchaseOrders.AddRange(orders);
        context.PurchaseOrderLines.AddRange(lines);

        await context.SaveChangesAsync();
    }

    /// <summary>Navlun tarifesi — TR şehirlerarası nakliye fiyatı böyle yazılır.</summary>
    private async Task SeedFreightMatrixAsync(Guid companyId, Func<FreightTariff, FreightTariff> scope)
    {
        if (await context.FreightTariffs.IgnoreQueryFilters().AnyAsync(t => t.CompanyId == companyId)) return;

        var tariff = scope(FreightTariff.Create("2026 Yurt İçi Liste", "TRY"));

        var lanes = new[]
        {
            FreightLane.Create(tariff.Id, "İstanbul", "Ankara", FreightBasis.Ton, TransportMode.Full),
            FreightLane.Create(tariff.Id, "İstanbul", "İzmir", FreightBasis.ChargeableKg,
                TransportMode.Partial, minimumCharge: 2_500_00, transitDays: 2),
            FreightLane.Create(tariff.Id, "Ankara", "Adana", FreightBasis.Ton, TransportMode.Full),
            // Joker satır: listede olmayan varış illeri için taban fiyat.
            FreightLane.Create(tariff.Id, "İstanbul", FreightLane.AnyCity, FreightBasis.Ton, TransportMode.Full),
        };
        foreach (var lane in lanes) lane.CompanyId = companyId;

        var brackets = new[]
        {
            // Komple işte tonaj aralığına götürü fiyat yazılır, miktarla çarpılmaz.
            FreightBracket.Create(lanes[0].Id, 0, 10, 0, flatPrice: 14_000_00),
            FreightBracket.Create(lanes[0].Id, 10, 15, 0, flatPrice: 18_000_00),
            FreightBracket.Create(lanes[0].Id, 15, null, 0, flatPrice: 22_000_00),

            // Parsiyelde ücrete esas kilogram üzerinden, kademe indirimli.
            FreightBracket.Create(lanes[1].Id, 0, 500, unitPrice: 7_00),
            FreightBracket.Create(lanes[1].Id, 500, 3_000, unitPrice: 5_50),
            FreightBracket.Create(lanes[1].Id, 3_000, null, unitPrice: 4_25),

            FreightBracket.Create(lanes[2].Id, 0, 15, 0, flatPrice: 16_500_00),
            FreightBracket.Create(lanes[2].Id, 15, null, 0, flatPrice: 20_000_00),

            FreightBracket.Create(lanes[3].Id, 0, null, 0, flatPrice: 26_000_00),
        };
        foreach (var bracket in brackets) bracket.CompanyId = companyId;

        context.FreightTariffs.Add(tariff);
        context.FreightLanes.AddRange(lanes);
        context.FreightBrackets.AddRange(brackets);
        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Cari risk: limit, vade ve gerçek bir açık bakiye. Vadesi geçmiş fatura olmadan
    /// risk ekranı sıfırlarla açılır ve kuralın çalıştığı görülmez.
    /// </summary>
    private async Task SeedCreditRiskAsync(
        Guid companyId, IReadOnlyList<Contact> contacts, DateOnly today, DateTime now,
        Func<LedgerInvoice, LedgerInvoice> scope)
    {
        var customers = contacts.Where(c => c.IsCustomer).Take(3).ToList();
        if (customers.Count == 0) return;
        if (customers.Any(c => c.CreditLimit is not null)) return;

        // Üç farklı risk profili: temiz, izlemede, bloke.
        customers[0].SetCreditTerms(100_000_00, 30, BillingStatus.Current, null, now);

        if (customers.Count > 1)
            customers[1].SetCreditTerms(50_000_00, 45, BillingStatus.Watch, null, now);

        if (customers.Count > 2)
            customers[2].SetCreditTerms(25_000_00, 30, BillingStatus.OnHold,
                "İki fatura 40 gündür ödenmedi.", now);

        var invoices = new List<LedgerInvoice>();

        // Vadesi geçmiş fatura ilk müşteriye: limiti dolu değil ama gecikmesi var.
        var overdue = scope(LedgerInvoice.Create(
            "FTR-2026-0041", today.AddDays(-55), customers[0].Id, "contact",
            dueDate: today.AddDays(-25)));
        overdue.Recalculate([LedgerInvoiceItem.Create(overdue.Id, "Nakliye hizmeti", 18_000_00, taxRate: 0)]);
        overdue.MarkSent(now.AddDays(-54));
        invoices.Add(overdue);

        var open = scope(LedgerInvoice.Create(
            "FTR-2026-0052", today.AddDays(-10), customers[0].Id, "contact",
            dueDate: today.AddDays(20)));
        open.Recalculate([LedgerInvoiceItem.Create(open.Id, "Nakliye hizmeti", 32_000_00, taxRate: 0)]);
        open.MarkSent(now.AddDays(-9));
        invoices.Add(open);

        context.LedgerInvoices.AddRange(invoices);
        await context.SaveChangesAsync();
    }

    /// <summary>Sevkiyat istisnası: açık, incelemede ve kapanmış birer örnek.</summary>
    private async Task SeedShipmentExceptionsAsync(
        Guid companyId, IReadOnlyList<Order> orders, DateTime now,
        Func<ShipmentException, ShipmentException> scope)
    {
        if (orders.Count == 0) return;
        if (await context.ShipmentExceptions.IgnoreQueryFilters().AnyAsync(e => e.CompanyId == companyId)) return;

        var damaged = scope(ShipmentException.Create(
            orders[0].Id, ShipmentExceptionType.Damaged,
            "3 koli ezilmiş hâlde teslim edildi, alıcı tutanak tuttu.",
            now.AddDays(-3), affectedQuantity: 3, claimAmount: 12_000_00));

        var refused = scope(ShipmentException.Create(
            orders[Math.Min(1, orders.Count - 1)].Id, ShipmentExceptionType.Refused,
            "Alıcı ürünü sipariş etmediğini söyleyerek teslim almadı.",
            now.AddDays(-2)));
        refused.AssignFault(DelayFaultParty.Consignee);

        var shortage = scope(ShipmentException.Create(
            orders[Math.Min(2, orders.Count - 1)].Id, ShipmentExceptionType.Shortage,
            "İrsaliyede 12 koli yazıyor, 11 koli çıktı.",
            now.AddDays(-9), affectedQuantity: 1, claimAmount: 2_400_00));
        shortage.AssignFault(DelayFaultParty.Carrier);
        shortage.Resolve(now.AddDays(-1), 2_400_00, "Taşıyıcı hakedişinden mahsup edildi.");

        context.ShipmentExceptions.AddRange([damaged, refused, shortage]);
        await context.SaveChangesAsync();
    }

    /// <summary>Kupon: üç tip birden, biri kullanılmış olarak.</summary>
    private async Task SeedDiscountsAsync(
        Guid companyId, DateTime now, Func<Discount, Discount> scope)
    {
        if (await context.Discounts.IgnoreQueryFilters().AnyAsync(d => d.CompanyId == companyId)) return;

        var percent = scope(Discount.Create(
            "YAZ25", "Yaz kampanyası", DiscountType.Percent, 20,
            minimumSubtotal: 150_00, maxDiscountAmount: 100_00,
            startsAt: now.AddDays(-15), endsAt: now.AddDays(45), usageLimit: 200,
            perCustomerLimit: 1, description: "%20 indirim, en çok 100 TL"));

        var amount = scope(Discount.Create(
            "HOSGELDIN50", "Hoş geldin indirimi", DiscountType.Amount, 50_00,
            minimumSubtotal: 200_00, perCustomerLimit: 1));

        var freeDelivery = scope(Discount.Create(
            "KARGOBEDAVA", "Teslimat bedava", DiscountType.FreeDelivery, 0,
            minimumSubtotal: 300_00));

        percent.RecordUse();
        percent.RecordUse();

        var redemptions = new[]
        {
            DiscountRedemption.Create(percent.Id, 100_00, 620_00, now.AddDays(-6)),
            DiscountRedemption.Create(percent.Id, 64_00, 320_00, now.AddDays(-2)),
        };
        foreach (var redemption in redemptions) redemption.CompanyId = companyId;

        context.Discounts.AddRange([percent, amount, freeDelivery]);
        context.DiscountRedemptions.AddRange(redemptions);
        await context.SaveChangesAsync();
    }

    /// <summary>Sürücü sohbeti: cevap bekleyen bir konuşma.</summary>
    private async Task SeedDriverChatAsync(
        Guid companyId, IReadOnlyList<Driver> drivers, IReadOnlyList<Order> orders,
        DateTime now, Func<Conversation, Conversation> scope)
    {
        if (drivers.Count == 0) return;
        if (await context.Conversations.IgnoreQueryFilters().AnyAsync(c => c.CompanyId == companyId)) return;

        var orderId = orders.Count > 0 ? orders[0].Id : (Guid?)null;
        var conversation = scope(Conversation.Create(drivers[0].Id, orderId, "Kadıköy teslimatı"));

        var script = new (ChatAuthor Author, string Body, int MinutesAgo)[]
        {
            (ChatAuthor.System, "Sipariş size atandı.", 180),
            (ChatAuthor.Operations, "Kadıköy'deki teslimat için rampa 14:00'te açılıyor.", 175),
            (ChatAuthor.Driver, "Anlaşıldı, köprüde yoğunluk var, 20 dk gecikebilirim.", 150),
            (ChatAuthor.Operations, "Tamam, alıcıyı bilgilendirdik.", 148),
            (ChatAuthor.Driver, "Teslimat tamam, imza alındı. Bir koli ezik çıktı, fotoğrafı gönderiyorum.", 30),
        };

        var messages = new List<ConversationMessage>();
        foreach (var (author, body, minutesAgo) in script)
        {
            var at = now.AddMinutes(-minutesAgo);
            var message = ConversationMessage.Create(
                conversation.Id, author, body, at, orderId: orderId,
                latitude: author == ChatAuthor.Driver ? 40.9900 : null,
                longitude: author == ChatAuthor.Driver ? 29.0245 : null);

            message.CompanyId = companyId;
            messages.Add(message);
            conversation.RegisterMessage(author, body, at);
        }

        // Operasyon son sürücü mesajını henüz okumadı: liste rozetle açılsın.
        conversation.MarkReadBy(ChatAuthor.Driver);

        context.Conversations.Add(conversation);
        context.ConversationMessages.AddRange(messages);
        await context.SaveChangesAsync();
    }

    /// <summary>Uyarı kuralları — motor bunları bulunca olayları kendisi üretir.</summary>
    private async Task SeedAlertRulesAsync(Guid companyId, Func<AlertRule, AlertRule> scope)
    {
        if (await context.AlertRules.IgnoreQueryFilters().AnyAsync(r => r.CompanyId == companyId)) return;

        var rules = Enum.GetValues<AlertType>()
            .Select(type =>
            {
                var (threshold, severity, cooldown) = AlertRule.Defaults(type);
                return scope(AlertRule.Create(
                    type, AlertRule.DefaultName(type), threshold, severity, cooldown,
                    // Vitrin verisinde bildirim ve webhook kapalı: seed müşteriye SMS
                    // attırmamalı, deneme adresine istek göndermemeli.
                    notifyEnabled: false, webhookEnabled: false));
            })
            .ToList();

        context.AlertRules.AddRange(rules);
        await context.SaveChangesAsync();
    }

    /// <summary>Bildirim merkezi: şablon, tercih ve gönderim geçmişi.</summary>
    private async Task SeedNotificationsAsync(
        Guid companyId, IReadOnlyList<Contact> contacts, IReadOnlyList<Order> orders,
        DateTime now, Func<NotificationTemplate, NotificationTemplate> scope)
    {
        if (await context.Notifications.IgnoreQueryFilters().AnyAsync(n => n.CompanyId == companyId)) return;

        var templates = new[]
        {
            scope(NotificationTemplate.Create(
                NotificationEvent.OrderDispatched, NotificationChannel.Sms,
                "Sayın {ad}, {takip} numaralı siparişiniz yola çıktı.")),
            scope(NotificationTemplate.Create(
                NotificationEvent.OrderCompleted, NotificationChannel.Sms,
                "Siparişiniz teslim edildi. Bizi tercih ettiğiniz için teşekkürler.")),
        };

        var preferences = new[]
        {
            NotificationPreference.Create(NotificationEvent.OrderDispatched, true, true, true, true),
            NotificationPreference.Create(NotificationEvent.OrderCompleted, true, true, false, true),
            NotificationPreference.Create(NotificationEvent.InvoiceOverdue, true, false, false, true),
        };
        foreach (var preference in preferences) preference.CompanyId = companyId;

        var customer = contacts.FirstOrDefault(c => c.IsCustomer);
        var orderId = orders.Count > 0 ? orders[^1].Id : (Guid?)null;

        var notifications = new List<Notification>();

        var sent = Notification.Create(
            NotificationEvent.OrderDispatched, NotificationChannel.Sms, "5321234567",
            "Sayın Ayşe Yılmaz, RT-2026 numaralı siparişiniz yola çıktı.",
            "Yola çıktı", contactId: customer?.Id, sourceId: orderId, sourceType: "order");
        sent.MarkSent(now.AddHours(-4), "netgsm-demo-1");
        notifications.Add(sent);

        var email = Notification.Create(
            NotificationEvent.OrderCompleted, NotificationChannel.Email, "musteri@ornek.com",
            "Siparişiniz teslim edildi. Bizi tercih ettiğiniz için teşekkürler.",
            "Teslim edildi", contactId: customer?.Id, sourceId: orderId, sourceType: "order");
        email.MarkSent(now.AddHours(-2));
        notifications.Add(email);

        // Sağlayıcı kapalıyken atlanan gönderim de listede görünmeli: ekran bu durumu
        // hatadan ayırt edebilmeli.
        var skipped = Notification.Create(
            NotificationEvent.DelayNotice, NotificationChannel.Sms, "5329876543",
            "Teslimatınızda gecikme oluştu.", "Gecikme", contactId: customer?.Id);
        skipped.MarkSkipped("SMS sağlayıcısı yapılandırılmamış.");
        notifications.Add(skipped);

        var inApp = Notification.Create(
            NotificationEvent.InvoiceOverdue, NotificationChannel.InApp,
            customer?.Id.ToString() ?? Guid.Empty.ToString(),
            "FTR-2026-0041 numaralı faturanın vadesi geçti.", "Fatura vadesi",
            contactId: customer?.Id);
        inApp.MarkSent(now.AddHours(-1));
        notifications.Add(inApp);

        foreach (var notification in notifications) notification.CompanyId = companyId;

        context.NotificationTemplates.AddRange(templates);
        context.NotificationPreferences.AddRange(preferences);
        context.Notifications.AddRange(notifications);
        await context.SaveChangesAsync();
    }

    /// <summary>Webhook ucu ve gönderim geçmişi — uç kapalı, deneme isteği gitmesin.</summary>
    private async Task SeedWebhooksAsync(
        Guid companyId, DateTime now, Func<WebhookEndpoint, WebhookEndpoint> scope)
    {
        if (await context.WebhookEndpoints.IgnoreQueryFilters().AnyAsync(e => e.CompanyId == companyId)) return;

        var endpoint = scope(WebhookEndpoint.Create(
            "https://ornek-musteri.com/rota/webhook", "order.*,shipment.exception",
            "Örnek müşteri entegrasyonu"));

        // Vitrin ucu kapalı başlar: canlıda var olmayan bir adrese istek gitmemeli.
        endpoint.Disable("Vitrin verisi — açmadan önce adresi kendinizinkiyle değiştirin.", now);

        var payload = """{"id":"evt_demo","event":"order.completed","data":{"order":"order_demo"}}""";

        var delivered = WebhookDelivery.Create(endpoint.Id, WebhookEvents.OrderCompleted, payload, now.AddHours(-5));
        delivered.MarkDelivered(200, 143, now.AddHours(-5));

        var failed = WebhookDelivery.Create(endpoint.Id, WebhookEvents.OrderDispatched, payload, now.AddHours(-3));
        failed.MarkFailed("HTTP 500", now.AddHours(-3), 500, "Internal Server Error");

        var deliveries = new[] { delivered, failed };
        foreach (var delivery in deliveries) delivery.CompanyId = companyId;

        context.WebhookEndpoints.Add(endpoint);
        context.WebhookDeliveries.AddRange(deliveries);
        await context.SaveChangesAsync();
    }

    /// <summary>Harici referanslar — "numaradan bul" kutusu boş dönmesin.</summary>
    private async Task SeedOrderReferencesAsync(
        Guid companyId, IReadOnlyList<Order> orders, Func<OrderReference, OrderReference> scope)
    {
        if (orders.Count == 0) return;
        if (await context.OrderReferences.IgnoreQueryFilters().AnyAsync(r => r.CompanyId == companyId)) return;

        var references = new List<OrderReference>
        {
            scope(OrderReference.Create(orders[0].Id, OrderReferenceType.CustomerOrder, "SIP-12345", "Migros EDI")),
            scope(OrderReference.Create(orders[0].Id, OrderReferenceType.PurchaseOrder, "PO-9988")),
        };

        if (orders.Count > 1)
            references.Add(scope(OrderReference.Create(
                orders[1].Id, OrderReferenceType.CustomerOrder, "SIP-12346", "Migros EDI")));

        if (orders.Count > 2)
            references.Add(scope(OrderReference.Create(
                orders[2].Id, OrderReferenceType.Container, "MSKU 123456-7")));

        context.OrderReferences.AddRange(references);
        await context.SaveChangesAsync();
    }

    /// <summary>Koli okutmaları: başarılı, mükerrer ve tanınmayan barkod.</summary>
    private async Task SeedParcelScansAsync(
        Guid companyId, IReadOnlyList<Order> orders, DateTime now,
        Func<ParcelScan, ParcelScan> scope)
    {
        if (orders.Count == 0) return;
        if (await context.ParcelScans.IgnoreQueryFilters().AnyAsync(s => s.CompanyId == companyId)) return;

        var order = orders[^1];
        var parcel = await context.Parcels.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.PayloadId == order.PayloadId);

        var barcode = parcel?.Barcode ?? "TR-DEMO-1001";

        var scans = new[]
        {
            scope(ParcelScan.Create(order.Id, barcode, ParcelScanType.Load,
                parcel is null ? ParcelScanResult.UnknownBarcode : ParcelScanResult.Matched,
                now.AddHours(-6), parcel?.Id)),

            scope(ParcelScan.Create(order.Id, "XX-9999", ParcelScanType.Load,
                ParcelScanResult.UnknownBarcode, now.AddHours(-6).AddMinutes(2))),

            scope(ParcelScan.Create(order.Id, barcode, ParcelScanType.Delivery,
                parcel is null ? ParcelScanResult.UnknownBarcode : ParcelScanResult.Matched,
                now.AddHours(-1), parcel?.Id)),
        };

        context.ParcelScans.AddRange(scans);
        await context.SaveChangesAsync();
    }

    /// <summary>Randevu gecikmeleri — kusur ataması bekleyen iki kayıt.</summary>
    private async Task SeedDelaysAsync(
        Guid companyId, IReadOnlyList<Order> orders, DateTime now,
        Func<WaypointDelay, WaypointDelay> scope)
    {
        if (orders.Count == 0) return;
        if (await context.WaypointDelays.IgnoreQueryFilters().AnyAsync(d => d.CompanyId == companyId)) return;

        var delays = new List<WaypointDelay>();

        foreach (var (order, index) in orders.Take(2).Select((o, i) => (o, i)))
        {
            var waypoint = await context.Waypoints.IgnoreQueryFilters()
                .Where(w => w.PayloadId == order.PayloadId && w.Type == "dropoff")
                .FirstOrDefaultAsync();

            if (waypoint is null) continue;

            var minutesLate = index == 0 ? 95 : 40;
            var delay = scope(WaypointDelay.Create(
                waypoint.Id, now.AddHours(-5), now.AddHours(-5).AddMinutes(minutesLate),
                minutesLate, now.AddHours(-4), order.Id,
                index == 0 ? DelayReason.Traffic : DelayReason.UnloadingDelay,
                index == 0 ? "Köprü çıkışında yoğunluk." : "Rampa boşalmadı."));

            delays.Add(delay);
        }

        if (delays.Count == 0) return;

        context.WaypointDelays.AddRange(delays);
        await context.SaveChangesAsync();
    }

    /// <summary>Taşıyıcı hakedişi — onay bekleyen bir taslak.</summary>
    private async Task SeedSettlementAsync(
        Guid companyId, Vendor? vendor, DateOnly today, DateTime now,
        Func<CarrierSettlement, CarrierSettlement> scope)
    {
        if (vendor is null) return;
        if (await context.CarrierSettlements.IgnoreQueryFilters().AnyAsync(s => s.CompanyId == companyId)) return;

        var settlement = scope(CarrierSettlement.Create(
            "HKD-2026-001", vendor.Id, today.AddDays(-30), today.AddDays(-1),
            today, today.AddDays(15), notes: "Ekim dönemi taşıma hakedişi."));

        var lines = new[]
        {
            CarrierSettlementLine.Create(settlement.Id, 1, SettlementLineType.Linehaul,
                "12 sefer taşıma bedeli", 96_000_00, quantity: 12, unitPrice: 8_000_00),
            CarrierSettlementLine.Create(settlement.Id, 2, SettlementLineType.Accessorial,
                "Bekleme ücreti (4 saat)", 6_000_00),
            CarrierSettlementLine.Create(settlement.Id, 3, SettlementLineType.Deduction,
                "Eksik teslim mahsubu", 2_400_00),
        };
        foreach (var line in lines) line.CompanyId = companyId;

        // Kesinti kalemi brüt tutardan düşer.
        settlement.Recalculate(102_000_00, 2_400_00);

        context.CarrierSettlements.Add(settlement);
        context.CarrierSettlementLines.AddRange(lines);
        await context.SaveChangesAsync();
    }
}
