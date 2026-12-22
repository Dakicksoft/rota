namespace Rota.Domain.Common;

/// <summary>
/// Enum olmayan, gevşek metin sözlüklerinin Türkçe karşılıkları.
///
/// <para><b>Neden var:</b> araç, sürücü, arıza ve yakıt kaydı gibi varlıklarda durum
/// bir enum değil düz metin (<c>available</c>, <c>pending</c>, <c>resolved</c>). Enum
/// olanlarda karşılık <c>Label()</c> metotlarında duruyor; bunlarda hiçbir yerde
/// durmuyordu ve ekrana ham kod basılıyordu.</para>
///
/// <para><b>Neden domainde:</b> sözlüğü tanımlayan yer domain. Karşılığı arayüze
/// koymak, aynı metnin iki yerde yaşamasına ve zamanla ayrışmasına yol açardı.</para>
///
/// <para>Tanınmayan değer olduğu gibi döner: uydurma bir çeviri, yanlış bir çeviridir.</para>
/// </summary>
public static class StatusLabels
{
    /// <summary>Araç durumu.</summary>
    /// <summary>
    /// Araç durumu. Anahtarlar <see cref="Rota.Domain.Enums.VehicleStatus"/> adlarının küçük
    /// harflisi: DTO durumu <c>Status.ToString()</c> ile taşıyor. Eskiden sözlükte
    /// <c>in-transit</c> ve <c>out-of-service</c> yazıyordu — enum hiç o dizeleri üretmediği
    /// için <c>EnRoute</c> ve <c>OffDuty</c> ekranda ham İngilizce adıyla görünüyordu.
    /// </summary>
    public static string Vehicle(string? status) => Map(status, new()
    {
        ["available"] = "Müsait",
        ["enroute"] = "Yolda",
        ["offduty"] = "Görev dışı",
        ["maintenance"] = "Bakımda",
        ["retired"] = "Kullanımdan kalktı",
    });

    /// <summary>Sürücü durumu.</summary>
    public static string Driver(string? status) => Map(status, new()
    {
        ["available"] = "Müsait",
        ["assigned"] = "Görevde",
        ["driving"] = "Direksiyonda",
        ["resting"] = "Molada",
        ["off-duty"] = "Görev dışı",
        ["inactive"] = "Pasif",
    });

    /// <summary>Arıza bildirimi durumu.</summary>
    public static string Issue(string? status) => Map(status, new()
    {
        ["pending"] = "Bekliyor",
        ["in-progress"] = "İşlemde",
        ["resolved"] = "Çözüldü",
        ["reopened"] = "Yeniden açıldı",
    });

    /// <summary>Yakıt kaydı durumu.</summary>
    public static string FuelReport(string? status) => Map(status, new()
    {
        ["pending"] = "Onay bekliyor",
        ["approved"] = "Onaylandı",
        ["rejected"] = "Reddedildi",
    });

    /// <summary>Filo durumu.</summary>
    public static string Fleet(string? status) => Map(status, new()
    {
        ["active"] = "Etkin",
        ["inactive"] = "Pasif",
    });

    /// <summary>Kişi/cari tipi.</summary>
    public static string ContactType(string? type) => Map(type, new()
    {
        ["customer"] = "Müşteri",
        ["contact"] = "İlgili kişi",
        ["vendor"] = "Tedarikçi",
        ["facilitator"] = "Aracı",
    });

    private static string Map(string? value, Dictionary<string, string> sozluk)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";

        return sozluk.GetValueOrDefault(value.Trim().ToLowerInvariant(), value);
    }
}
