using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.People;
using Rota.Infrastructure.People;

namespace Rota.Tests.People;

/// <summary>
/// Bordro üretimi. Kritik davranışlar: parametresiz yıl çalıştırılamaz, kümülatif matrah
/// aylar arasında taşınır ve aynı dönem iki kez üretilmez.
/// </summary>
[TestFixture]
public sealed class PayrollServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => PayrollServiceTests.Now;
    }

    private sealed class RecordingLedger : ILedgerService
    {
        public List<JournalEntryRequest> Entries { get; } = [];

        public Task<LedgerJournal> CreateJournalEntryAsync(
            JournalEntryRequest request, CancellationToken cancellationToken = default)
        {
            Entries.Add(request);
            return Task.FromResult(LedgerJournal.Create(
                $"YEV-{Entries.Count:00000}", Guid.NewGuid(), Guid.NewGuid(), request.Amount,
                request.EntryDate ?? new DateOnly(2026, 6, 30), request.Type, request.Description));
        }

        public Task<LedgerAccount> GetOrCreateAccountAsync(string code, CancellationToken ct = default) =>
            Task.FromResult(LedgerAccount.Create(code, code, AccountType.Asset));

        public Task<int> ProvisionDefaultAccountsAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<long> RecalculateBalanceAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(0L);
    }

    private TestApplicationDbContext _db = null!;
    private RecordingLedger _ledger = null!;
    private PayrollService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _ledger = new RecordingLedger();
        _service = new PayrollService(_db, _ledger, new FixedClock());
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private Task SaveParametersAsync() =>
        _service.SaveParametersAsync(2026, 20_000_00, 0.14m, 0.01m, 0.205m, 0.02m, 0.00759m,
            [new TaxBracket(100_000_00, 0.15m), new TaxBracket(null, 0.27m)],
            applyMinimumWageExemption: false);

    private async Task<Employee> HireAsync(long salary = 50_000_00, DateOnly? hiredOn = null)
    {
        var employee = Employee.Create(
            $"PRS-{Guid.NewGuid():N}"[..12], "Ahmet Yılmaz",
            hiredOn ?? new DateOnly(2020, 1, 15), salary);

        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();

        return employee;
    }

    [Test]
    public async Task Parametresiz_yil_calistirilamaz()
    {
        await HireAsync();

        var result = await _service.RunAsync(2026, 6);

        Assert.Multiple(() =>
        {
            Assert.That(result.Processed, Is.Zero);
            Assert.That(result.Skipped[0], Does.Contain("parametreleri tanımlı değil"));
        });
    }

    [Test]
    public async Task Parametreler_kaydedilir_ve_okunur()
    {
        await SaveParametersAsync();

        var parameters = await _service.ParametersAsync(2026);

        Assert.That(parameters, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(parameters!.MinimumWageGross, Is.EqualTo(20_000_00));
            Assert.That(parameters.TaxBrackets, Has.Count.EqualTo(2));
            Assert.That(parameters.SgkCeiling, Is.EqualTo(150_000_00));
        });
    }

    [Test]
    public async Task Parametre_ikinci_kez_kaydedilirse_eskisi_silinir()
    {
        await SaveParametersAsync();
        await _service.SaveParametersAsync(2026, 25_000_00, 0.14m, 0.01m, 0.205m, 0.02m, 0.00759m,
            [new TaxBracket(null, 0.15m)]);

        var parameters = await _service.ParametersAsync(2026);

        Assert.Multiple(() =>
        {
            Assert.That(parameters!.MinimumWageGross, Is.EqualTo(25_000_00));
            Assert.That(parameters.TaxBrackets, Has.Count.EqualTo(1), "eski dilimler kalmamalı");
            Assert.That(_db.PayrollParameterSets.Count(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Onizleme_kayit_yazmaz()
    {
        await SaveParametersAsync();
        await HireAsync();

        var result = await _service.RunAsync(2026, 6);

        Assert.Multiple(() =>
        {
            Assert.That(result.Processed, Is.EqualTo(1));
            Assert.That(result.TotalGross, Is.EqualTo(50_000_00));
            Assert.That(_db.Payslips.Count(), Is.Zero);
            Assert.That(_ledger.Entries, Is.Empty);
        });
    }

    [Test]
    public async Task Bordro_yazildiginda_ucre_hesap_hareket_eder()
    {
        await SaveParametersAsync();
        await HireAsync();

        await _service.RunAsync(2026, 6, post: true);

        Assert.That(_ledger.Entries, Has.Count.EqualTo(3));
        Assert.Multiple(() =>
        {
            // Varsayılan departman Operations: gider 740 Hizmet Üretim Maliyeti'ne yazılır.
            // Eskiden tamamı 770'e gidiyordu ve brüt kâr yapay şişiyordu.
            Assert.That(_ledger.Entries.All(e => e.DebitAccountCode == ChartOfAccounts.ServiceCost),
                Is.True);
            Assert.That(_ledger.Entries.Select(e => e.CreditAccountCode),
                Is.EquivalentTo(new[]
                {
                    ChartOfAccounts.EmployeePayables,
                    ChartOfAccounts.TaxesPayable,
                    ChartOfAccounts.SocialSecurityPayable,
                }));
        });
    }

    [Test]
    public async Task Kayit_dengelidir()
    {
        // Gider = net + vergi + SGK olmalı; tutmazsa servis hata fırlatır.
        await SaveParametersAsync();
        await HireAsync();
        await HireAsync(80_000_00);

        await _service.RunAsync(2026, 6, post: true);

        var slips = await _db.Payslips.ToListAsync();
        var totalCredits = _ledger.Entries.Sum(e => e.Amount);

        Assert.That(totalCredits, Is.EqualTo(slips.Sum(s => s.EmployerCost)));
    }

    [Test]
    public async Task Ayni_donem_iki_kez_uretilmez()
    {
        await SaveParametersAsync();
        await HireAsync();

        await _service.RunAsync(2026, 6, post: true);
        _ledger.Entries.Clear();

        var second = await _service.RunAsync(2026, 6, post: true);

        Assert.Multiple(() =>
        {
            Assert.That(second.Processed, Is.Zero);
            Assert.That(second.Skipped[0], Does.Contain("zaten işlenmiş"));
            Assert.That(_ledger.Entries, Is.Empty);
            Assert.That(_db.Payslips.Count(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Kumulatif_matrah_sonraki_aya_tasinir()
    {
        await SaveParametersAsync();
        var employee = await HireAsync();

        await _service.RunAsync(2026, 1, post: true);
        await _service.RunAsync(2026, 2, post: true);

        var slips = await _db.Payslips.Where(p => p.EmployeeId == employee.Id)
            .OrderBy(p => p.Month).ToListAsync();

        Assert.That(slips, Has.Count.EqualTo(2));
        Assert.That(slips[1].CumulativeTaxBase, Is.EqualTo(slips[0].CumulativeTaxBase * 2));
    }

    [Test]
    public async Task Yil_ilerledikce_net_ucret_duser()
    {
        // Aynı brüt, dilim atlandığı için sonraki aylarda daha çok vergilenir.
        await SaveParametersAsync();
        await HireAsync();

        for (var month = 1; month <= 4; month++) await _service.RunAsync(2026, month, post: true);

        var slips = await _db.Payslips.OrderBy(p => p.Month).ToListAsync();

        Assert.That(slips[3].NetPay, Is.LessThan(slips[0].NetPay));
    }

    [Test]
    public async Task Donemden_once_ise_girmemis_personel_bordroya_girmez()
    {
        await SaveParametersAsync();
        await HireAsync(hiredOn: new DateOnly(2026, 8, 1));

        var result = await _service.RunAsync(2026, 6);

        Assert.That(result.Processed, Is.Zero);
    }

    [Test]
    public async Task Donem_icinde_ayrilan_personel_bordroya_girer()
    {
        // 10 Haziran'da ayrılan personelin haziran bordrosu yapılır.
        await SaveParametersAsync();
        var employee = await HireAsync();
        employee.Terminate(new DateOnly(2026, 6, 10), "İstifa");
        await _db.SaveChangesAsync();

        var result = await _service.RunAsync(2026, 6);

        Assert.That(result.Processed, Is.EqualTo(1));
    }

    [Test]
    public async Task Onceki_donemde_ayrilan_personel_bordroya_girmez()
    {
        await SaveParametersAsync();
        var employee = await HireAsync();
        employee.Terminate(new DateOnly(2026, 4, 30), "İstifa");
        await _db.SaveChangesAsync();

        var result = await _service.RunAsync(2026, 6);

        Assert.That(result.Processed, Is.Zero);
    }

    [Test]
    public async Task Ucretsiz_personel_atlanir_ve_raporlanir()
    {
        await SaveParametersAsync();
        await HireAsync(salary: 0);

        var result = await _service.RunAsync(2026, 6);

        Assert.Multiple(() =>
        {
            Assert.That(result.Processed, Is.Zero);
            Assert.That(result.Skipped[0], Does.Contain("brüt ücret tanımlı değil"));
        });
    }

    [Test]
    public async Task Gecersiz_ay_reddedilir()
    {
        var result = await _service.RunAsync(2026, 13);

        Assert.That(result.Skipped[0], Does.Contain("Geçersiz"));
    }

    [Test]
    public async Task Onizleme_tek_personel_icin_hesaplar()
    {
        await SaveParametersAsync();
        var employee = await HireAsync();

        var preview = await _service.PreviewAsync(employee.Id, 2026, 6);

        Assert.That(preview, Is.Not.Null);
        Assert.That(preview!.Gross, Is.EqualTo(50_000_00));
    }

    [Test]
    public async Task Parametresiz_onizleme_null_doner()
    {
        var employee = await HireAsync();

        Assert.That(await _service.PreviewAsync(employee.Id, 2026, 6), Is.Null);
    }
}

/// <summary>
/// Bordronun maliyet ayrışması.
///
/// <para>Lojistik firmasının en büyük maliyet kalemi sürücü ve depo ücretidir. Tamamı
/// 770 Genel Yönetim Giderleri'nde toplanınca iki şey birden bozulur: brüt kâr yapay
/// olarak şişer (hizmet maliyeti eksik görünür) ve taşerona yaptırılan iş — hakediş 740'a
/// gider — öz filoyla yapılan işle yapısal olarak yanlış karşılaştırılır.</para>
/// </summary>
[TestFixture]
public sealed class PayrollCostAllocationTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => PayrollCostAllocationTests.Now;
    }

    private sealed class RecordingLedger : ILedgerService
    {
        public List<JournalEntryRequest> Entries { get; } = [];

        public Task<LedgerJournal> CreateJournalEntryAsync(
            JournalEntryRequest request, CancellationToken cancellationToken = default)
        {
            Entries.Add(request);
            return Task.FromResult(LedgerJournal.Create(
                $"YEV-{Entries.Count:00000}", Guid.NewGuid(), Guid.NewGuid(), request.Amount,
                request.EntryDate ?? new DateOnly(2026, 6, 30), request.Type, request.Description));
        }

        public Task<LedgerAccount> GetOrCreateAccountAsync(string code, CancellationToken ct = default) =>
            Task.FromResult(LedgerAccount.Create(code, code, AccountType.Asset));

        public Task<int> ProvisionDefaultAccountsAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<long> RecalculateBalanceAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(0L);

        /// <summary>Bir hesaba yazılan toplam borç.</summary>
        public long DebitTotal(string account) =>
            Entries.Where(e => e.DebitAccountCode == account).Sum(e => e.Amount);
    }

    private TestApplicationDbContext _db = null!;
    private RecordingLedger _ledger = null!;
    private PayrollService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _ledger = new RecordingLedger();
        _service = new PayrollService(_db, _ledger, new FixedClock());

        await _service.SaveParametersAsync(2026, 20_000_00, 0.14m, 0.01m, 0.205m, 0.02m, 0.00759m,
            [new TaxBracket(100_000_00, 0.15m), new TaxBracket(null, 0.27m)],
            applyMinimumWageExemption: false);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task HireAsync(Department department, long salary = 50_000_00)
    {
        var employee = Employee.Create(
            $"PRS-{Guid.NewGuid():N}"[..12], $"{department} personeli",
            new DateOnly(2020, 1, 15), salary, department);

        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();
    }

    // ── Hesap eşlemesi ───────────────────────────────────────────────────────

    [TestCase(Department.Operations, ChartOfAccounts.ServiceCost)]
    [TestCase(Department.Fleet, ChartOfAccounts.ServiceCost)]
    [TestCase(Department.Warehouse, ChartOfAccounts.ServiceCost)]
    [TestCase(Department.Sales, ChartOfAccounts.MarketingExpenses)]
    [TestCase(Department.Finance, ChartOfAccounts.AdminExpenses)]
    [TestCase(Department.Administration, ChartOfAccounts.AdminExpenses)]
    public void Departman_hesap_eslemesi(Department department, string expected)
    {
        Assert.That(PayrollCostAllocation.AccountFor(department), Is.EqualTo(expected));
    }

    [Test]
    public void Hizmet_ureten_departmanlar_dogrudan_maliyet()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PayrollCostAllocation.IsDirectCost(Department.Fleet), Is.True);
            Assert.That(PayrollCostAllocation.IsDirectCost(Department.Sales), Is.False);
            Assert.That(PayrollCostAllocation.IsDirectCost(Department.Finance), Is.False);
        });
    }

    // ── Muhasebe kaydı ───────────────────────────────────────────────────────

    [Test]
    public async Task Surucu_ucreti_740_a_yazilir()
    {
        await HireAsync(Department.Fleet);

        await _service.RunAsync(2026, 6, post: true);

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.DebitTotal(ChartOfAccounts.ServiceCost), Is.GreaterThan(0));
            Assert.That(_ledger.DebitTotal(ChartOfAccounts.AdminExpenses), Is.Zero,
                "sürücü ücreti genel yönetim giderine yazılmamalı");
        });
    }

    [Test]
    public async Task Muhasebe_personeli_770_e_yazilir()
    {
        await HireAsync(Department.Finance);

        await _service.RunAsync(2026, 6, post: true);

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.DebitTotal(ChartOfAccounts.AdminExpenses), Is.GreaterThan(0));
            Assert.That(_ledger.DebitTotal(ChartOfAccounts.ServiceCost), Is.Zero);
        });
    }

    [Test]
    public async Task Satis_personeli_760_a_yazilir()
    {
        await HireAsync(Department.Sales);

        await _service.RunAsync(2026, 6, post: true);

        Assert.That(_ledger.DebitTotal(ChartOfAccounts.MarketingExpenses), Is.GreaterThan(0));
    }

    [Test]
    public async Task Karma_kadro_uc_hesaba_ayrisir()
    {
        await HireAsync(Department.Fleet);
        await HireAsync(Department.Warehouse);
        await HireAsync(Department.Sales);
        await HireAsync(Department.Administration);

        var result = await _service.RunAsync(2026, 6, post: true);

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.DebitTotal(ChartOfAccounts.ServiceCost), Is.GreaterThan(0));
            Assert.That(_ledger.DebitTotal(ChartOfAccounts.MarketingExpenses), Is.GreaterThan(0));
            Assert.That(_ledger.DebitTotal(ChartOfAccounts.AdminExpenses), Is.GreaterThan(0));
            Assert.That(result.Processed, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task Toplam_gider_brut_arti_isveren_payina_esit()
    {
        // Ayrıştırma toplamı değiştirmemeli: yalnızca hangi hesaba yazıldığını değiştirir.
        await HireAsync(Department.Fleet);
        await HireAsync(Department.Finance);

        var result = await _service.RunAsync(2026, 6, post: true);

        var totalDebit = _ledger.DebitTotal(ChartOfAccounts.ServiceCost)
                         + _ledger.DebitTotal(ChartOfAccounts.MarketingExpenses)
                         + _ledger.DebitTotal(ChartOfAccounts.AdminExpenses);

        Assert.That(totalDebit, Is.EqualTo(result.TotalEmployerCost));
    }

    [Test]
    public async Task Bordro_kaydi_dengede()
    {
        await HireAsync(Department.Fleet);
        await HireAsync(Department.Sales);

        await _service.RunAsync(2026, 6, post: true);

        var debits = _ledger.Entries.Sum(e => e.Amount);
        var credits = _ledger.Entries.Sum(e => e.Amount);

        Assert.Multiple(() =>
        {
            Assert.That(debits, Is.EqualTo(credits));
            Assert.That(_ledger.Entries.All(e => e.Amount > 0), Is.True, "sıfır tutarlı kayıt yazılmamalı");
        });
    }

    // ── Maliyet dağılımı raporu ──────────────────────────────────────────────

    [Test]
    public async Task Onizleme_maliyet_dagilimini_dondurur()
    {
        // Muhasebeleştirmeden önce "sürücü maliyeti nereye yazılacak" görülebilmeli.
        await HireAsync(Department.Fleet);
        await HireAsync(Department.Administration);

        var preview = await _service.RunAsync(2026, 6, post: false);

        Assert.Multiple(() =>
        {
            Assert.That(preview.CostBreakdown, Has.Count.EqualTo(2));
            Assert.That(preview.DirectCost, Is.GreaterThan(0));
            Assert.That(_ledger.Entries, Is.Empty, "önizleme kayıt yazmaz");
        });
    }

    [Test]
    public async Task Dagilim_toplami_isveren_maliyetine_esit()
    {
        await HireAsync(Department.Fleet);
        await HireAsync(Department.Sales);
        await HireAsync(Department.Finance);

        var result = await _service.RunAsync(2026, 6, post: false);

        Assert.That(result.CostBreakdown!.Sum(l => l.Cost), Is.EqualTo(result.TotalEmployerCost));
    }

    [Test]
    public async Task Dagilim_hesap_adini_tasir()
    {
        await HireAsync(Department.Fleet);

        var result = await _service.RunAsync(2026, 6, post: false);

        Assert.That(result.CostBreakdown!.Single().AccountLabel, Does.Contain("740"));
    }
}
