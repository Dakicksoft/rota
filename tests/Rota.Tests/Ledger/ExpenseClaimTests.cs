using Rota.Domain.Entities;

namespace Rota.Tests.Ledger;

/// <summary>
/// Masraf fişinin kuralları: KDV indirilebilirliği, toplamlar ve durum geçişleri.
/// </summary>
[TestFixture]
public sealed class ExpenseClaimTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private static ExpenseClaim Claim(
        ExpensePaymentMethod method = ExpensePaymentMethod.Reimbursable, Guid? advanceId = null) =>
        ExpenseClaim.Create("MSR-2026-0001", "Mayıs masrafları", Today, method,
            cashAdvanceId: advanceId);

    private static ExpenseClaimLine Line(
        long net, decimal vatRate = 0.20m,
        ExpenseDocumentKind kind = ExpenseDocumentKind.Invoice,
        ExpenseCategory category = ExpenseCategory.Office, bool? deductible = null) =>
        ExpenseClaimLine.Create(Guid.NewGuid(), category, "Kalem", Today, net, vatRate, kind,
            vatDeductible: deductible);

    // ── KDV ─────────────────────────────────────────────────────────────────────

    [Test]
    public void Faturadaki_kdv_indirilebilir()
    {
        Assert.That(Line(100_00, kind: ExpenseDocumentKind.Invoice).IsVatDeductible, Is.True);
    }

    [Test]
    public void Fisteki_kdv_varsayilan_olarak_indirilemez()
    {
        // Perakende satış fişinde indirim kuralı dardır; varsayılan güvenli tarafta durur.
        Assert.That(Line(100_00, kind: ExpenseDocumentKind.Receipt).IsVatDeductible, Is.False);
    }

    [Test]
    public void Serbest_meslek_makbuzunda_kdv_indirilebilir()
    {
        Assert.That(
            Line(100_00, kind: ExpenseDocumentKind.SelfEmployedVoucher).IsVatDeductible, Is.True);
    }

    [Test]
    public void Belgesiz_harcamada_kdv_indirilemez()
    {
        Assert.That(Line(100_00, kind: ExpenseDocumentKind.None).IsVatDeductible, Is.False);
    }

    [Test]
    public void Varsayilan_elle_degistirilebilir()
    {
        // Mali müşavir aksini söylerse satır bazında açılabilmeli.
        var line = Line(100_00, kind: ExpenseDocumentKind.Receipt, deductible: true);

        Assert.That(line.IsVatDeductible, Is.True);
    }

    [Test]
    public void Kdv_kalem_bazinda_hesaplanir()
    {
        var line = Line(1_000_00, 0.10m);

        Assert.Multiple(() =>
        {
            Assert.That(line.VatAmount, Is.EqualTo(100_00));
            Assert.That(line.GrossAmount, Is.EqualTo(1_100_00));
        });
    }

    [Test]
    public void Indirilebilir_ve_indirilemeyen_kdv_ayri_toplanir()
    {
        // Ayrım şart: indirilebilen KDV varlıktır (191), indirilemeyen gidere eklenir.
        var claim = Claim();

        claim.Recalculate([
            Line(1_000_00, 0.20m, ExpenseDocumentKind.Invoice),
            Line(500_00, 0.20m, ExpenseDocumentKind.Receipt),
        ]);

        Assert.Multiple(() =>
        {
            Assert.That(claim.Subtotal, Is.EqualTo(1_500_00));
            Assert.That(claim.DeductibleVat, Is.EqualTo(200_00));
            Assert.That(claim.NonDeductibleVat, Is.EqualTo(100_00));
            Assert.That(claim.Total, Is.EqualTo(1_800_00));
        });
    }

    // ── Hesap eşlemesi ──────────────────────────────────────────────────────────

    [Test]
    public void Arac_ve_yakit_gideri_hizmet_maliyetine_yazilir()
    {
        // Taşımanın doğrudan maliyeti genel yönetim gideri değildir; kârlılık bozulur.
        Assert.Multiple(() =>
        {
            Assert.That(Line(100_00, category: ExpenseCategory.Fuel).LedgerAccountCode,
                Is.EqualTo(ChartOfAccounts.ServiceCost));
            Assert.That(Line(100_00, category: ExpenseCategory.VehicleMaintenance).LedgerAccountCode,
                Is.EqualTo(ChartOfAccounts.ServiceCost));
        });
    }

    [Test]
    public void Ofis_gideri_genel_yonetime_reklam_pazarlamaya_yazilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Line(100_00, category: ExpenseCategory.Office).LedgerAccountCode,
                Is.EqualTo(ChartOfAccounts.AdminExpenses));
            Assert.That(Line(100_00, category: ExpenseCategory.Marketing).LedgerAccountCode,
                Is.EqualTo(ChartOfAccounts.MarketingExpenses));
            Assert.That(Line(100_00, category: ExpenseCategory.Financial).LedgerAccountCode,
                Is.EqualTo(ChartOfAccounts.FinancingExpenses));
        });
    }

    [Test]
    public void Karsi_hesap_odemeyi_kimin_yaptigina_gore_degisir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Claim(ExpensePaymentMethod.Reimbursable).CounterAccount,
                Is.EqualTo(ChartOfAccounts.EmployeePayables));
            Assert.That(Claim(ExpensePaymentMethod.CompanyCash).CounterAccount,
                Is.EqualTo(ChartOfAccounts.Cash));
            Assert.That(Claim(ExpensePaymentMethod.OnAccount).CounterAccount,
                Is.EqualTo(ChartOfAccounts.AccountsPayable));
            Assert.That(Claim(ExpensePaymentMethod.FromAdvance, Guid.NewGuid()).CounterAccount,
                Is.EqualTo(ChartOfAccounts.EmployeeAdvances));
        });
    }

    [Test]
    public void Avanstan_mahsup_avans_kaydi_ister()
    {
        Assert.Throws<ArgumentException>(() =>
            ExpenseClaim.Create("MSR-1", "Yol", Today, ExpensePaymentMethod.FromAdvance));
    }

    // ── Durum geçişleri ─────────────────────────────────────────────────────────

    [Test]
    public void Tutarsiz_fis_onaya_gonderilemez()
    {
        Assert.That(Claim().Submit(Now), Is.False);
    }

    [Test]
    public void Onaya_giden_fis_degistirilemez()
    {
        var claim = Claim();
        claim.Recalculate([Line(100_00)]);
        claim.Submit(Now);

        Assert.That(claim.CanEdit, Is.False);
    }

    [Test]
    public void Reddedilen_fis_duzeltilip_yeniden_gonderilebilir()
    {
        var claim = Claim();
        claim.Recalculate([Line(100_00)]);
        claim.Submit(Now);
        claim.Reject("Fiş görseli okunmuyor", Now);

        Assert.Multiple(() =>
        {
            Assert.That(claim.Status, Is.EqualTo(ExpenseClaimStatus.Rejected));
            Assert.That(claim.RejectionReason, Does.Contain("okunmuyor"));
            Assert.That(claim.CanEdit, Is.False, "düzeltme taslağa dönmeden yapılmaz");
        });

        Assert.That(claim.Submit(Now), Is.True, "yeniden gönderilebilmeli");
        Assert.That(claim.RejectionReason, Is.Null, "eski gerekçe temizlenmeli");
    }

    [Test]
    public void Onaylanmamis_fis_odenemez()
    {
        var claim = Claim();
        claim.Recalculate([Line(100_00)]);
        claim.Submit(Now);

        Assert.That(claim.Settle(Now), Is.False);
    }

    [Test]
    public void Taslak_fis_onaylanamaz()
    {
        Assert.That(Claim().Approve(Guid.NewGuid(), Now), Is.False);
    }

    [Test]
    public void Sirket_odediyse_geri_odeme_adimi_yoktur()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Claim(ExpensePaymentMethod.Reimbursable).RequiresPayout, Is.True);
            Assert.That(Claim(ExpensePaymentMethod.CompanyBank).RequiresPayout, Is.False);
            Assert.That(Claim(ExpensePaymentMethod.FromAdvance, Guid.NewGuid()).RequiresPayout, Is.False);
        });
    }
}

/// <summary>
/// Avansın bakiyesi ve mahsup kuralları. Avans gider değildir: personelden alacaktır ve
/// kalanından fazlası düşülemez.
/// </summary>
[TestFixture]
public sealed class CashAdvanceTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private static CashAdvance Advance(long amount = 5_000_00) =>
        CashAdvance.Create("AVN-2026-0001", "Ahmet Yılmaz", amount, Today);

    [Test]
    public void Yeni_avansin_tamami_aciktir()
    {
        var advance = Advance();

        Assert.Multiple(() =>
        {
            Assert.That(advance.Outstanding, Is.EqualTo(5_000_00));
            Assert.That(advance.Status, Is.EqualTo(CashAdvanceStatus.Open));
        });
    }

    [Test]
    public void Kismi_mahsup_durumu_ilerletir()
    {
        var advance = Advance();
        advance.Settle(2_000_00, Now);

        Assert.Multiple(() =>
        {
            Assert.That(advance.Outstanding, Is.EqualTo(3_000_00));
            Assert.That(advance.Status, Is.EqualTo(CashAdvanceStatus.PartiallySettled));
        });
    }

    [Test]
    public void Kalandan_fazlasi_mahsup_edilemez()
    {
        // Aksi hâlde personelden alacak negatife düşer ve 196 anlamsızlaşır.
        var advance = Advance();

        Assert.That(advance.Settle(6_000_00, Now), Is.False);
        Assert.That(advance.SettledAmount, Is.Zero);
    }

    [Test]
    public void Tamami_mahsup_edilince_kapanir()
    {
        var advance = Advance();
        advance.Settle(5_000_00, Now);

        Assert.Multiple(() =>
        {
            Assert.That(advance.Status, Is.EqualTo(CashAdvanceStatus.Closed));
            Assert.That(advance.ClosedAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public void Mahsup_ve_iade_birlikte_kapatir()
    {
        var advance = Advance();
        advance.Settle(3_500_00, Now);
        advance.Refund(1_500_00, Now);

        Assert.Multiple(() =>
        {
            Assert.That(advance.Outstanding, Is.Zero);
            Assert.That(advance.Status, Is.EqualTo(CashAdvanceStatus.Closed));
        });
    }

    [Test]
    public void Mahsup_geri_alininca_avans_yeniden_acilir()
    {
        var advance = Advance();
        advance.Settle(5_000_00, Now);
        advance.ReverseSettlement(5_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(advance.Status, Is.EqualTo(CashAdvanceStatus.Open));
            Assert.That(advance.Outstanding, Is.EqualTo(5_000_00));
            Assert.That(advance.ClosedAt, Is.Null);
        });
    }

    [Test]
    public void Sifir_tutarli_avans_verilemez()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CashAdvance.Create("AVN-1", "Ahmet", 0, Today));
    }
}
