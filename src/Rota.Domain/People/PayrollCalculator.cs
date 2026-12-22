namespace Rota.Domain.People;

/// <summary>Gelir vergisi dilimi.</summary>
/// <param name="UpperLimit">Dilimin üst sınırı (kuruş); son dilimde null.</param>
/// <param name="Rate">Oran (0.15 = %15).</param>
public sealed record TaxBracket(long? UpperLimit, decimal Rate);

/// <summary>
/// Bir yılın bordro parametreleri.
///
/// <para><b>Neden dışarıdan veriliyor:</b> SGK oranları, vergi dilimleri ve asgari ücret
/// her yıl değişir; hatta yıl içinde de değişebilir. Kodda sabitlenirlerse bordro
/// sessizce yanlış hesaplar ve hata ancak SGK bildiriminde ortaya çıkar. Tüm değerler
/// kullanıcıdan gelir, motorun içinde hiçbir yıla ait sayı yoktur.</para>
/// </summary>
/// <param name="MinimumWageGross">Aylık brüt asgari ücret (kuruş).</param>
/// <param name="SgkCeilingMultiplier">SGK matrah tavanı — asgari ücretin katı.</param>
/// <param name="ApplyMinimumWageExemption">
/// Asgari ücret tutarındaki kazancın gelir ve damga vergisinden istisna tutulup
/// tutulmayacağı.
/// </param>
public sealed record PayrollParameters(
    int Year,
    long MinimumWageGross,
    decimal SgkEmployeeRate,
    decimal UnemploymentEmployeeRate,
    decimal SgkEmployerRate,
    decimal UnemploymentEmployerRate,
    decimal StampDutyRate,
    decimal SgkCeilingMultiplier,
    bool ApplyMinimumWageExemption,
    IReadOnlyList<TaxBracket> TaxBrackets)
{
    /// <summary>SGK primine esas kazancın tavanı (kuruş).</summary>
    public long SgkCeiling =>
        (long)Math.Round(MinimumWageGross * SgkCeilingMultiplier, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Bir dönemin bordro sonucu. Tüm tutarlar kuruş.
/// </summary>
/// <param name="TaxBaseBefore">Dönem başındaki kümülatif gelir vergisi matrahı.</param>
/// <param name="TaxBaseAfter">Dönem sonundaki kümülatif matrah — sonraki ay buradan devam eder.</param>
public sealed record PayrollResult(
    long Gross,
    long SgkEmployee,
    long UnemploymentEmployee,
    long IncomeTaxBase,
    long IncomeTax,
    long StampDuty,
    long IncomeTaxExemption,
    long StampDutyExemption,
    long NetPay,
    long SgkEmployer,
    long UnemploymentEmployer,
    long TaxBaseBefore,
    long TaxBaseAfter)
{
    /// <summary>Çalışandan yapılan toplam kesinti.</summary>
    public long TotalDeductions => SgkEmployee + UnemploymentEmployee + IncomeTax + StampDuty;

    /// <summary>İşverene toplam maliyet: brüt + işveren payları.</summary>
    public long EmployerCost => Gross + SgkEmployer + UnemploymentEmployer;

    /// <summary>Devlete ödenecek toplam (vergi + tüm SGK payları).</summary>
    public long PublicLiabilities =>
        IncomeTax + StampDuty + SgkEmployee + UnemploymentEmployee + SgkEmployer + UnemploymentEmployer;
}

/// <summary>
/// Bordro hesabı — saf, yan-etkisiz ve parametrik.
///
/// <para><b>Hesabın can alıcı noktası kümülatif matrah:</b> gelir vergisi aylık kazanca
/// değil, yıl başından beri biriken matraha uygulanır. Aynı maaş ocak ayında %15, kasımda
/// %27 vergilenebilir çünkü çalışan bir üst dilime geçmiştir. Ayı tek başına hesaplamak
/// yılın ikinci yarısında net ücreti olduğundan yüksek gösterir.</para>
///
/// <para>Bu sınıfta hiçbir yıla ait oran ya da tutar yoktur; hepsi
/// <see cref="PayrollParameters"/> ile gelir.</para>
/// </summary>
public static class PayrollCalculator
{
    /// <summary>
    /// Bir dönemin bordrosunu hesaplar.
    /// </summary>
    /// <param name="gross">Dönem brüt kazancı (kuruş).</param>
    /// <param name="cumulativeTaxBase">Yıl başından bu döneme kadar biriken matrah (kuruş).</param>
    /// <param name="parameters">Yılın parametreleri.</param>
    public static PayrollResult Calculate(
        long gross, long cumulativeTaxBase, PayrollParameters parameters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(gross);
        ArgumentOutOfRangeException.ThrowIfNegative(cumulativeTaxBase);

        // SGK primi tavanla sınırlıdır; tavanı aşan kazançtan prim kesilmez.
        var sgkBase = Math.Min(gross, parameters.SgkCeiling);

        var sgkEmployee = Round(sgkBase * parameters.SgkEmployeeRate);
        var unemploymentEmployee = Round(sgkBase * parameters.UnemploymentEmployeeRate);
        var sgkEmployer = Round(sgkBase * parameters.SgkEmployerRate);
        var unemploymentEmployer = Round(sgkBase * parameters.UnemploymentEmployerRate);

        var taxBase = gross - sgkEmployee - unemploymentEmployee;

        // Dilimli vergi kümülatif matraha uygulanır: bu ayın vergisi, yeni toplamın
        // vergisinden eski toplamın vergisi çıkarılarak bulunur.
        var taxBefore = TaxOn(cumulativeTaxBase, parameters.TaxBrackets);
        var taxAfter = TaxOn(cumulativeTaxBase + taxBase, parameters.TaxBrackets);
        var incomeTax = Math.Max(0, taxAfter - taxBefore);

        var stampDuty = Round(gross * parameters.StampDutyRate);

        var (incomeTaxExemption, stampDutyExemption) = parameters.ApplyMinimumWageExemption
            ? Exemptions(gross, cumulativeTaxBase, incomeTax, stampDuty, parameters)
            : (0L, 0L);

        var netPay = gross - sgkEmployee - unemploymentEmployee
                     - (incomeTax - incomeTaxExemption) - (stampDuty - stampDutyExemption);

        return new PayrollResult(
            gross, sgkEmployee, unemploymentEmployee, taxBase,
            incomeTax - incomeTaxExemption, stampDuty - stampDutyExemption,
            incomeTaxExemption, stampDutyExemption, netPay,
            sgkEmployer, unemploymentEmployer,
            cumulativeTaxBase, cumulativeTaxBase + taxBase);
    }

    /// <summary>
    /// Bir yılın tamamını sırayla hesaplar; kümülatif matrah aylar arasında taşınır.
    /// Aylık kazanç aynı olsa bile net ücret yıl içinde düşer — dilim atlandığı için.
    /// </summary>
    public static IReadOnlyList<PayrollResult> CalculateYear(
        IReadOnlyList<long> monthlyGross, PayrollParameters parameters)
    {
        var results = new List<PayrollResult>();
        var cumulative = 0L;

        foreach (var gross in monthlyGross)
        {
            var result = Calculate(gross, cumulative, parameters);
            results.Add(result);
            cumulative = result.TaxBaseAfter;
        }

        return results;
    }

    /// <summary>
    /// Verilen matrahın toplam vergisi — dilimler sırayla uygulanır.
    /// </summary>
    public static long TaxOn(long taxBase, IReadOnlyList<TaxBracket> brackets)
    {
        if (taxBase <= 0 || brackets.Count == 0) return 0;

        var tax = 0m;
        var previousLimit = 0L;

        foreach (var bracket in brackets)
        {
            var upper = bracket.UpperLimit ?? long.MaxValue;
            if (taxBase <= previousLimit) break;

            var slice = Math.Min(taxBase, upper) - previousLimit;
            tax += slice * bracket.Rate;

            previousLimit = upper;
        }

        return (long)Math.Round(tax, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Asgari ücret istisnası: asgari ücret tutarındaki kazanca isabet eden gelir ve damga
    /// vergisi alınmaz. İstisna, çalışanın kendi vergisinden fazla olamaz — brüt asgari
    /// ücretin altındaki kazançta istisna da orantılı olarak küçülür.
    /// </summary>
    private static (long IncomeTax, long StampDuty) Exemptions(
        long gross, long cumulativeTaxBase, long incomeTax, long stampDuty,
        PayrollParameters parameters)
    {
        var exemptGross = Math.Min(gross, parameters.MinimumWageGross);
        if (exemptGross <= 0) return (0, 0);

        var sgkBase = Math.Min(exemptGross, parameters.SgkCeiling);

        var exemptTaxBase = exemptGross
                            - Round(sgkBase * parameters.SgkEmployeeRate)
                            - Round(sgkBase * parameters.UnemploymentEmployeeRate);

        // İstisna da kümülatif hesaplanır: asgari ücretli de yıl içinde dilim atlar.
        var before = TaxOn(cumulativeTaxBase, parameters.TaxBrackets);
        var after = TaxOn(cumulativeTaxBase + exemptTaxBase, parameters.TaxBrackets);

        return (
            Math.Min(incomeTax, Math.Max(0, after - before)),
            Math.Min(stampDuty, Round(exemptGross * parameters.StampDutyRate)));
    }

    private static long Round(decimal value) =>
        (long)Math.Round(value, MidpointRounding.AwayFromZero);
}
