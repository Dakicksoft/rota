using Rota.Domain.Common;
using Rota.Domain.People;

namespace Rota.Domain.Entities;

/// <summary>
/// Bir yılın bordro parametreleri — kalıcı hâli.
///
/// <para>Değerler kullanıcıdan gelir; motorun içinde hiçbir yıla ait oran yoktur.
/// Geçmiş yılların parametreleri saklanır, böylece eski bordro yeniden hesaplandığında
/// o günün oranlarıyla aynı sonucu verir.</para>
/// </summary>
public sealed class PayrollParameterSet : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public int Year { get; private set; }

    /// <summary>Aylık brüt asgari ücret (kuruş).</summary>
    public long MinimumWageGross { get; private set; }

    public decimal SgkEmployeeRate { get; private set; }
    public decimal UnemploymentEmployeeRate { get; private set; }
    public decimal SgkEmployerRate { get; private set; }
    public decimal UnemploymentEmployerRate { get; private set; }
    public decimal StampDutyRate { get; private set; }

    /// <summary>SGK matrah tavanı — asgari ücretin katı.</summary>
    public decimal SgkCeilingMultiplier { get; private set; } = 7.5m;

    public bool ApplyMinimumWageExemption { get; private set; } = true;

    /// <summary>
    /// Yıllık kıdem tazminatı tavanı (kuruş) — 30 günlük tutarın üst sınırı. Her yıl
    /// değişir; sıfır bırakılırsa tavan uygulanmaz. Koda gömülmez: tavan değiştiği anda
    /// tüm hesaplar sessizce yanlışa dönerdi.
    /// </summary>
    public long SeveranceCeiling { get; private set; }

    /// <summary>Kullanıcının doğruladığını işaretlemesi — doğrulanmamış set uyarı verir.</summary>
    public bool IsVerified { get; private set; }

    public string? Notes { get; private set; }

    private PayrollParameterSet() { }

    public static PayrollParameterSet Create(
        int year, long minimumWageGross, decimal sgkEmployeeRate,
        decimal unemploymentEmployeeRate, decimal sgkEmployerRate,
        decimal unemploymentEmployerRate, decimal stampDutyRate,
        decimal sgkCeilingMultiplier = 7.5m, bool applyMinimumWageExemption = true,
        long severanceCeiling = 0, string? notes = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minimumWageGross);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sgkCeilingMultiplier);

        foreach (var rate in new[]
                 {
                     sgkEmployeeRate, unemploymentEmployeeRate, sgkEmployerRate,
                     unemploymentEmployerRate, stampDutyRate,
                 })
        {
            if (rate is < 0 or > 1)
                throw new ArgumentOutOfRangeException(nameof(rate), "Oran 0 ile 1 arasında olmalı.");
        }

        return new PayrollParameterSet
        {
            Year = year,
            MinimumWageGross = minimumWageGross,
            SgkEmployeeRate = sgkEmployeeRate,
            UnemploymentEmployeeRate = unemploymentEmployeeRate,
            SgkEmployerRate = sgkEmployerRate,
            UnemploymentEmployerRate = unemploymentEmployerRate,
            StampDutyRate = stampDutyRate,
            SgkCeilingMultiplier = sgkCeilingMultiplier,
            ApplyMinimumWageExemption = applyMinimumWageExemption,
            SeveranceCeiling = severanceCeiling,
            Notes = notes?.Trim(),
        };
    }

    public void MarkVerified() => IsVerified = true;

    /// <summary>Motorun beklediği biçime çevirir.</summary>
    public PayrollParameters ToParameters(IReadOnlyList<TaxBracket> brackets) =>
        new(Year, MinimumWageGross, SgkEmployeeRate, UnemploymentEmployeeRate,
            SgkEmployerRate, UnemploymentEmployerRate, StampDutyRate,
            SgkCeilingMultiplier, ApplyMinimumWageExemption, brackets);
}

/// <summary>Bir yılın gelir vergisi dilimi.</summary>
public sealed class PayrollTaxBracket : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public int Year { get; private set; }
    public int Sequence { get; private set; }

    /// <summary>Dilimin üst sınırı (kuruş); son dilimde null.</summary>
    public long? UpperLimit { get; private set; }

    public decimal Rate { get; private set; }

    private PayrollTaxBracket() { }

    public static PayrollTaxBracket Create(int year, int sequence, long? upperLimit, decimal rate)
    {
        if (rate is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(rate), "Oran 0 ile 1 arasında olmalı.");

        if (upperLimit is { } limit) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        return new PayrollTaxBracket
        {
            Year = year,
            Sequence = sequence,
            UpperLimit = upperLimit,
            Rate = rate,
        };
    }

    public TaxBracket ToBracket() => new(UpperLimit, Rate);
}

/// <summary>
/// Bir personelin bir dönemlik bordrosu.
///
/// <para>Hesaplanan tutarlar saklanır çünkü parametreler sonradan düzeltilse bile
/// ödenmiş bordro değişmemeli; kümülatif matrah da bir sonraki ayın girdisidir.</para>
/// </summary>
public sealed class Payslip : BaseAuditableEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; private set; }

    public int Year { get; private set; }
    public int Month { get; private set; }

    public long Gross { get; private set; }
    public long SgkEmployee { get; private set; }
    public long UnemploymentEmployee { get; private set; }
    public long IncomeTax { get; private set; }
    public long StampDuty { get; private set; }
    public long IncomeTaxExemption { get; private set; }
    public long StampDutyExemption { get; private set; }
    public long NetPay { get; private set; }
    public long SgkEmployer { get; private set; }
    public long UnemploymentEmployer { get; private set; }

    /// <summary>Dönem sonundaki kümülatif matrah — sonraki ay buradan devam eder.</summary>
    public long CumulativeTaxBase { get; private set; }

    /// <summary>Muhasebe kaydı yazıldı mı — mükerrer kayıt engeli.</summary>
    public bool Posted { get; private set; }

    public DateTime? PaidAt { get; private set; }

    private Payslip() { }

    public static Payslip Create(Guid employeeId, int year, int month, PayrollResult result)
    {
        if (month is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(month), "Ay 1–12 aralığında olmalı.");

        return new Payslip
        {
            EmployeeId = employeeId,
            Year = year,
            Month = month,
            Gross = result.Gross,
            SgkEmployee = result.SgkEmployee,
            UnemploymentEmployee = result.UnemploymentEmployee,
            IncomeTax = result.IncomeTax,
            StampDuty = result.StampDuty,
            IncomeTaxExemption = result.IncomeTaxExemption,
            StampDutyExemption = result.StampDutyExemption,
            NetPay = result.NetPay,
            SgkEmployer = result.SgkEmployer,
            UnemploymentEmployer = result.UnemploymentEmployer,
            CumulativeTaxBase = result.TaxBaseAfter,
        };
    }

    public void MarkPosted() => Posted = true;
    public void MarkPaid(DateTime at) => PaidAt = at;

    /// <summary>İşverene toplam maliyet.</summary>
    public long EmployerCost => Gross + SgkEmployer + UnemploymentEmployer;

    /// <summary>Ödenecek vergi toplamı (360).</summary>
    public long TaxesPayable => IncomeTax + StampDuty;

    /// <summary>Ödenecek SGK toplamı (361) — işçi ve işveren payları birlikte.</summary>
    public long SocialSecurityPayable =>
        SgkEmployee + UnemploymentEmployee + SgkEmployer + UnemploymentEmployer;

    public DateOnly PeriodEnd => new(Year, Month, DateTime.DaysInMonth(Year, Month));
}
