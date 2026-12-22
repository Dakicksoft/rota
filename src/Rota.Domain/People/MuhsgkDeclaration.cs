using System.Globalization;
using System.Text;

namespace Rota.Domain.People;

/// <summary>
/// MUHSGK'da bir çalışanın satırı.
/// </summary>
/// <param name="NationalId">TC kimlik numarası — bildirimin anahtarı.</param>
/// <param name="FullName">Ad soyad.</param>
/// <param name="Days">Prim ödeme gün sayısı.</param>
/// <param name="EarningsBase">Prime esas kazanç (kuruş).</param>
/// <param name="IncomeTaxBase">Gelir vergisi matrahı (kuruş).</param>
/// <param name="IncomeTax">Kesilen gelir vergisi (kuruş).</param>
/// <param name="StampDuty">Damga vergisi (kuruş).</param>
/// <param name="EmployeeContribution">Sigortalı payı (SGK + işsizlik).</param>
/// <param name="EmployerContribution">İşveren payı (SGK + işsizlik).</param>
public sealed record MuhsgkLine(
    string NationalId, string FullName, int Days,
    long EarningsBase, long IncomeTaxBase, long IncomeTax, long StampDuty,
    long EmployeeContribution, long EmployerContribution)
{
    /// <summary>Satırın eksikleri — bildirim reddedilmeden önce yakalanmalı.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (!Common.TurkishIdentifiers.IsValidTckn(NationalId))
            errors.Add($"{FullName}: TC kimlik numarası eksik ya da geçersiz.");

        if (Days is < 0 or > 31)
            errors.Add($"{FullName}: prim gün sayısı 0–31 aralığında olmalı.");

        if (EarningsBase < 0) errors.Add($"{FullName}: prime esas kazanç negatif olamaz.");

        return errors;
    }
}

/// <summary>
/// Muhtasar ve Prim Hizmet Beyannamesi (MUHSGK) veri seti.
///
/// <para><b>Neden gerekli:</b> bordro üretiliyordu ama beyanname için gereken veri hiçbir
/// yerde toplanmıyordu; muhasebeci her ay çalışan listesini elle çıkarıp gün sayısı ve
/// matrahları tek tek yazıyordu. Veri bordroda zaten var — eksik olan yalnızca doğru
/// biçimde bir araya getirilmesi.</para>
///
/// <para><b>Kapsam sınırı — dikkat:</b> burada üretilen, beyannamenin <b>veri setidir</b>
/// ve CSV olarak dışa aktarılır. GİB'in e-beyanname paket biçimi (XML şeması ve paketleme
/// kuralları) resmî pakete göre doğrulanmadı; canlı gönderim, e-beyanname yazılımına ya da
/// mali müşavire aktarım üzerinden yapılmalıdır. Doğrulanmamış bir paket biçimi üretmek,
/// tamamlanmış görünüp beyanname döneminde reddedilen bir çıktı demek olurdu.</para>
/// </summary>
public sealed record MuhsgkDeclaration(
    int Year, int Month, string EmployerTaxNumber, string EmployerTitle,
    IReadOnlyList<MuhsgkLine> Lines)
{
    public int Headcount => Lines.Count;

    public int TotalDays => Lines.Sum(l => l.Days);

    public long TotalEarningsBase => Lines.Sum(l => l.EarningsBase);

    public long TotalIncomeTax => Lines.Sum(l => l.IncomeTax);

    public long TotalStampDuty => Lines.Sum(l => l.StampDuty);

    public long TotalEmployeeContribution => Lines.Sum(l => l.EmployeeContribution);

    public long TotalEmployerContribution => Lines.Sum(l => l.EmployerContribution);

    /// <summary>Muhtasar tarafında ödenecek toplam: gelir + damga vergisi.</summary>
    public long TotalWithholdingTax => TotalIncomeTax + TotalStampDuty;

    /// <summary>SGK tarafında ödenecek toplam prim.</summary>
    public long TotalPremium => TotalEmployeeContribution + TotalEmployerContribution;

    /// <summary>Bildirimi reddettirecek eksikler; boşsa veri seti tamdır.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (!Common.TurkishIdentifiers.IsValidVkn(EmployerTaxNumber))
            errors.Add("İşveren vergi kimlik numarası eksik ya da geçersiz.");

        if (Lines.Count == 0) errors.Add("Bildirilecek çalışan yok.");

        errors.AddRange(Lines.SelectMany(l => l.Validate()));

        // Aynı kişi iki kez bildirilirse SGK tarafında mükerrer hizmet kaydı doğar.
        var duplicates = Lines
            .GroupBy(l => l.NationalId)
            .Where(g => g.Count() > 1)
            .Select(g => g.First().FullName);

        errors.AddRange(duplicates.Select(name => $"{name}: aynı kişi birden fazla kez bildirilmiş."));

        return errors;
    }

    /// <summary>
    /// Veri setinin CSV çıktısı. Ayraç noktalı virgül: Türkçe Excel varsayılanı virgülü
    /// ondalık ayracı sayar ve virgüllü CSV tek sütuna yapışır.
    /// </summary>
    public string ToCsv()
    {
        var builder = new StringBuilder();

        builder.AppendLine(
            "TCKimlikNo;AdSoyad;PrimGunSayisi;PrimeEsasKazanc;GelirVergisiMatrahi;"
            + "GelirVergisi;DamgaVergisi;SigortaliPayi;IsverenPayi");

        foreach (var line in Lines.OrderBy(l => l.FullName, StringComparer.CurrentCulture))
        {
            builder.Append(line.NationalId).Append(';')
                .Append(line.FullName).Append(';')
                .Append(line.Days.ToString(CultureInfo.InvariantCulture)).Append(';')
                .Append(Money(line.EarningsBase)).Append(';')
                .Append(Money(line.IncomeTaxBase)).Append(';')
                .Append(Money(line.IncomeTax)).Append(';')
                .Append(Money(line.StampDuty)).Append(';')
                .Append(Money(line.EmployeeContribution)).Append(';')
                .AppendLine(Money(line.EmployerContribution));
        }

        return builder.ToString();
    }

    /// <summary>Kuruşu iki ondalıklı liraya çevirir; ondalık ayracı virgül (TR).</summary>
    private static string Money(long kurus) =>
        (kurus / 100m).ToString("0.00", CultureInfo.GetCultureInfo("tr-TR"));
}
