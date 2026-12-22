using NetTopologySuite.Geometries;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Sürücü (Fleetbase <c>Driver</c>) — spatial konum, durum/çevrimiçi, atanmış araç/vendor ve
/// güncel iş (sipariş) referansı. Opsiyonel portal kullanıcı bağı. Şirkete bağlıdır.
/// Orchestrator alanları (skills/max_travel_time…) Faz 2g'ye ertelendi.
/// </summary>
public sealed class Driver : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public Guid? UserId { get; private set; }
    public Guid? VehicleId { get; private set; }
    public Guid? VendorId { get; private set; }
    public Guid? CurrentJobId { get; private set; }   // güncel sipariş (gevşek referans, Faz 2c)

    public string? DriversLicenseNumber { get; private set; }

    /// <summary>
    /// T.C. kimlik numarası. e-İrsaliye'de şoför kimliği GİB tarafından zorunlu tutulur
    /// (<c>DriverPerson/NationalityID schemeID="TCKN"</c>) — bu alan boşsa sevkiyat için
    /// elektronik irsaliye düzenlenemez.
    /// </summary>
    public string? NationalId { get; private set; }

    public string? Phone { get; private set; }
    public string? Email { get; private set; }

    public Point? Location { get; private set; }
    public double? Heading { get; private set; }
    public double? Speed { get; private set; }
    public double? Altitude { get; private set; }
    public DateTime? LocationUpdatedAt { get; private set; }

    public string Status { get; private set; } = "available";

    /// <summary>
    /// Sürücü uygulamasından gelen son isteğin zamanı — çevrimiçilik buradan türetiliyor.
    ///
    /// <para><b>Neden saklanan bir bayrak değil:</b> <see cref="Online"/> yıllarca yalnızca
    /// seed tarafından yazıldı; hiçbir mobil uç ona dokunmuyordu. Sonuç, gerçek sürücülerin
    /// kalıcı "çevrimdışı", demo kayıtlarının kalıcı "çevrimiçi" görünmesiydi. Saklanan bir
    /// bayrağın ikinci sorunu daha temel: uygulama çökünce ya da telefonun pili bitince onu
    /// <c>false</c>'a çekecek kimse yok, yani sonsuza kadar "çevrimiçi" kalırdı.</para>
    ///
    /// <para>Zaman damgası bu iki sorunu da çözüyor: yazması tek satır, bayatlaması imkânsız.</para>
    /// </summary>
    public DateTime? LastSeenAt { get; private set; }

    /// <summary>
    /// Çevrimiçi sayılma penceresi. Mobil uygulama 30 saniyede bir konum bildiriyor; iki
    /// dakika, dört kaçırılmış tur demek — şebeke dalgalanmasını çevrimdışı saymayacak kadar
    /// geniş, kapanmış bir uygulamayı çevrimiçi göstermeyecek kadar dar.
    /// </summary>
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Saklanan çevrimiçilik bayrağı.
    ///
    /// <para><b>Artık okunmuyor.</b> Sorgular <see cref="LastSeenAt"/> üzerinden karar veriyor.
    /// Sütun, eski kayıtları bozmamak için duruyor ve <see cref="Touch"/> onu güncel tutuyor;
    /// yeni kod bu alana bakmamalı.</para>
    /// </summary>
    public bool Online { get; private set; }
    public string? Country { get; private set; }
    public string? City { get; private set; }

    // ── Orkestrasyon (Faz 2g) — rota optimizasyonu girdileri ──────────────────
    public string? Skills { get; private set; }   // JSON dizi: ["cold-chain","fragile"]
    public int? MaxTasks { get; private set; }

    private Driver() { }

    public static Driver Create(
        string name, string? phone = null, string? email = null, string? driversLicenseNumber = null,
        Guid? vehicleId = null, Guid? vendorId = null, Guid? userId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new Driver
        {
            PublicId = PublicIdGenerator.New("driver"),
            Name = name.Trim(),
            Phone = phone?.Trim(),
            Email = email?.Trim(),
            DriversLicenseNumber = driversLicenseNumber?.Trim(),
            VehicleId = vehicleId,
            VendorId = vendorId,
            UserId = userId,
            Status = "available",
        };
    }

    public void Update(string name, string? phone, string? email, string? driversLicenseNumber, Guid? vehicleId, Guid? vendorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Phone = phone?.Trim();
        Email = email?.Trim();
        DriversLicenseNumber = driversLicenseNumber?.Trim();
        VehicleId = vehicleId;
        VendorId = vendorId;
    }

    /// <summary>
    /// Sürücüyü bir giriş hesabına bağlar. Mobil uygulamanın tüm yetkilendirmesi bu bağa
    /// dayanıyor: <c>/driver/v1</c> uçları oturumdaki kullanıcıdan sürücüyü buradan buluyor.
    /// </summary>
    public void LinkUser(Guid userId)
    {
        if (userId == Guid.Empty) throw new ArgumentException("Kullanıcı kimliği boş olamaz.", nameof(userId));
        UserId = userId;
    }

    /// <summary>Giriş hesabı bağını koparır — sürücü mobil uygulamaya artık giremez.</summary>
    public void UnlinkUser() => UserId = null;

    /// <summary>Şoförün TCKN'sini belirler (e-İrsaliye için gerekli). Boş değer alanı temizler.</summary>
    public void SetNationalId(string? nationalId) =>
        NationalId = string.IsNullOrWhiteSpace(nationalId) ? null : nationalId.Trim();

    /// <summary>Konum ve hareket verisini günceller (GPS güncellemesi).</summary>
    public void UpdateLocation(double longitude, double latitude, DateTime at, double? heading = null, double? speed = null, double? altitude = null)
    {
        Location = GeoFactory.Point(longitude, latitude);
        LocationUpdatedAt = at;
        Heading = heading;
        Speed = speed;
        Altitude = altitude;
    }

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Sürücüden bir istek geldi — çevrimiçilik saati ileri alınıyor.
    ///
    /// <para>Mobil uygulamanın <c>/driver/v1</c> uçlarının tamamı bunu çağırıyor: hangi ucun
    /// çağrıldığı önemli değil, önemli olan uygulamanın çalışıyor olması. Yalnızca konum
    /// bildirimine bağlansaydı, konum iznini reddetmiş bir sürücü hiç çevrimiçi görünmezdi.</para>
    /// </summary>
    public void Touch(DateTime at)
    {
        LastSeenAt = at;
        Online = true;
    }

    /// <summary>Çevrimiçilik penceresi içinde mi. Sorgularda bu ifade elle yazılıyor (EF çeviremez).</summary>
    public bool IsOnlineAt(DateTime now) => LastSeenAt is { } seen && now - seen <= OnlineWindow;

    public void SetOnline(bool online) => Online = online;

    public void AssignToJob(Guid? orderId) => CurrentJobId = orderId;

    public void SetOrchestration(string? skills, int? maxTasks)
    {
        Skills = skills;
        MaxTasks = maxTasks;
    }
}
