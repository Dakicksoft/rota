using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Amortisman koşusunun ve elden çıkarmanın muhasebeleşmesi. Buradaki risk aynı ayın
/// iki kez işlenmesi ve kıymet çıkışında bilançoda artık kalması.
/// </summary>
[TestFixture]
public sealed class FixedAssetServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Acquired = new(2026, 1, 10);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => FixedAssetServiceTests.Now;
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
                request.EntryDate ?? DateOnly.FromDateTime(Now), request.Type, request.Description));
        }

        public Task<LedgerAccount> GetOrCreateAccountAsync(string code, CancellationToken ct = default) =>
            Task.FromResult(LedgerAccount.Create(code, code, AccountType.Asset));

        public Task<int> ProvisionDefaultAccountsAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<long> RecalculateBalanceAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(0L);

        public JournalEntryRequest? For(string debit, string credit) =>
            Entries.FirstOrDefault(e => e.DebitAccountCode == debit && e.CreditAccountCode == credit);
    }

    private TestApplicationDbContext _db = null!;
    private RecordingLedger _ledger = null!;
    private FixedAssetService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _ledger = new RecordingLedger();
        _service = new FixedAssetService(_db, _ledger, new TestNumberSequences(_db), new FixedClock());
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private Task<FixedAsset> TruckAsync(long cost = 1_200_000_00) =>
        _service.CreateAsync("Çekici 34 ABC 123", AssetClass.Vehicle, Acquired, cost, 5);

    // ── Aktifleştirme ───────────────────────────────────────────────────────────

    [Test]
    public async Task Kiymet_aktiflestirilir_gidere_yazilmaz()
    {
        // Araç alımı gidere yazılırsa o yılın kârı gerçekdışı düşük çıkar.
        await TruckAsync();
        var entry = _ledger.Entries.Single();

        Assert.Multiple(() =>
        {
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.Vehicles));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.AccountsPayable));
            Assert.That(entry.Amount, Is.EqualTo(1_200_000_00));
        });
    }

    [Test]
    public async Task Fatura_uzerinden_girmis_kiymet_iki_kez_yazilmaz()
    {
        await _service.CreateAsync("Forklift", AssetClass.Machinery, Acquired, 500_000_00, 10,
            postAcquisition: false);

        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Demirbas_numarasi_yil_bazli_uretilir()
    {
        var first = await TruckAsync();
        var second = await TruckAsync();

        Assert.Multiple(() =>
        {
            Assert.That(first.Number, Is.EqualTo("SK-2026-0001"));
            Assert.That(second.Number, Is.EqualTo("SK-2026-0002"));
        });
    }

    // ── Amortisman koşusu ───────────────────────────────────────────────────────

    [Test]
    public async Task Aylik_amortisman_gideri_ve_birikmisi_hareket_ettirir()
    {
        await TruckAsync(1_200_000_00);
        _ledger.Entries.Clear();

        var result = await _service.RunDepreciationAsync(2026, 3);
        var entry = _ledger.Entries.Single();

        Assert.Multiple(() =>
        {
            Assert.That(result.Processed, Is.EqualTo(1));
            // 1.200.000 / 5 = 240.000 yıllık, 20.000 aylık.
            Assert.That(entry.Amount, Is.EqualTo(20_000_00));
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.ServiceCost));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.AccumulatedDepreciation));
        });
    }

    [Test]
    public async Task Ayni_donem_iki_kez_calistirilirsa_ikinci_kez_yazmaz()
    {
        await TruckAsync();
        await _service.RunDepreciationAsync(2026, 3);
        _ledger.Entries.Clear();

        var second = await _service.RunDepreciationAsync(2026, 3);

        Assert.Multiple(() =>
        {
            Assert.That(second.Processed, Is.Zero);
            Assert.That(second.Skipped, Has.Count.EqualTo(1));
            Assert.That(_ledger.Entries, Is.Empty);
        });
    }

    [Test]
    public async Task Onizleme_kayit_yazmaz()
    {
        await TruckAsync();
        _ledger.Entries.Clear();

        var result = await _service.RunDepreciationAsync(2026, 3, post: false);

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalAmount, Is.EqualTo(20_000_00));
            Assert.That(_ledger.Entries, Is.Empty);
            Assert.That(_db.DepreciationEntries.Count(), Is.Zero);
        });
    }

    [Test]
    public async Task Tahakkuk_kaydi_defter_degerini_saklar()
    {
        var asset = await TruckAsync(1_200_000_00);
        await _service.RunDepreciationAsync(2026, 3);

        var entry = await _db.DepreciationEntries.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(entry.AssetId, Is.EqualTo(asset.Id));
            Assert.That(entry.AccumulatedAfter, Is.EqualTo(20_000_00));
            Assert.That(entry.BookValueAfter, Is.EqualTo(1_180_000_00));
        });
    }

    [Test]
    public async Task Iktisaptan_onceki_ay_atlanir()
    {
        await _service.CreateAsync("Kamyon", AssetClass.Vehicle, new DateOnly(2026, 6, 1),
            600_000_00, 5);
        _ledger.Entries.Clear();

        var result = await _service.RunDepreciationAsync(2026, 3);

        Assert.That(result.Processed, Is.Zero);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Binek_otoda_kist_ayi_gelmeden_amortisman_dogmaz()
    {
        // Ekimde alınan binek oto ekimden önce amortisman ayırmaz.
        await _service.CreateAsync("Binek oto", AssetClass.PassengerCar,
            new DateOnly(2026, 10, 5), 120_000_00, 5);
        _ledger.Entries.Clear();

        var before = await _service.RunDepreciationAsync(2026, 9, post: false);
        var after = await _service.RunDepreciationAsync(2026, 10, post: false);

        Assert.Multiple(() =>
        {
            Assert.That(before.TotalAmount, Is.Zero);
            Assert.That(after.TotalAmount, Is.EqualTo(2_000_00), "6.000 kıst / 3 ay");
        });
    }

    [Test]
    public async Task Amortismani_biten_kiymet_kosuya_girmez()
    {
        var asset = await _service.CreateAsync("Telsiz", AssetClass.Fixture, Acquired, 1_200_00, 1);
        _ledger.Entries.Clear();

        for (var month = 1; month <= 12; month++)
            await _service.RunDepreciationAsync(2026, month);

        var reloaded = await _db.FixedAssets.SingleAsync(a => a.Id == asset.Id);
        var thirteenth = await _service.RunDepreciationAsync(2027, 1);

        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Status, Is.EqualTo(FixedAssetStatus.FullyDepreciated));
            Assert.That(reloaded.AccumulatedDepreciation, Is.EqualTo(1_200_00));
            Assert.That(thirteenth.Processed, Is.Zero);
        });
    }

    [Test]
    public async Task Gecersiz_ay_reddedilir()
    {
        var result = await _service.RunDepreciationAsync(2026, 13);

        Assert.That(result.Processed, Is.Zero);
        Assert.That(result.Skipped[0], Does.Contain("Geçersiz"));
    }

    // ── Elden çıkarma ───────────────────────────────────────────────────────────

    [Test]
    public async Task Kar_ile_satista_679_alacaklanir()
    {
        var asset = await TruckAsync(100_000_00);
        await _service.RunDepreciationAsync(2026, 1);
        _ledger.Entries.Clear();

        // Defter değeri 100.000 − 1.666,67 ≈ 98.333,33; 120.000'e satılırsa kâr doğar.
        var result = await _service.DisposeAsync(asset.Id, new DateOnly(2026, 2, 1), 120_000_00);

        Assert.That(result.Success, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_ledger.For(ChartOfAccounts.AccumulatedDepreciation, ChartOfAccounts.Vehicles),
                Is.Not.Null, "birikmiş amortisman kapanmalı");
            Assert.That(_ledger.For(ChartOfAccounts.Bank, ChartOfAccounts.ExtraordinaryIncome),
                Is.Not.Null, "kâr 679'a yazılmalı");
        });
    }

    [Test]
    public async Task Zarar_ile_satista_689_borclanir()
    {
        var asset = await TruckAsync(100_000_00);
        _ledger.Entries.Clear();

        var result = await _service.DisposeAsync(asset.Id, new DateOnly(2026, 2, 1), 60_000_00);

        Assert.That(result.Success, Is.True);
        Assert.That(_ledger.For(ChartOfAccounts.ExtraordinaryExpense, ChartOfAccounts.Vehicles),
            Is.Not.Null);
    }

    [Test]
    public async Task Kiymet_cikisinda_maliyet_tamamen_kapanir()
    {
        // Borç ve alacak toplamları 254 hesabında eşitlenmeli; artık kalırsa bilanço şişer.
        var asset = await TruckAsync(100_000_00);
        await _service.RunDepreciationAsync(2026, 1);
        _ledger.Entries.Clear();

        await _service.DisposeAsync(asset.Id, new DateOnly(2026, 2, 1), 60_000_00);

        var credits = _ledger.Entries
            .Where(e => e.CreditAccountCode == ChartOfAccounts.Vehicles).Sum(e => e.Amount);

        Assert.That(credits, Is.EqualTo(100_000_00));
    }

    [Test]
    public async Task Hurdaya_ayrilan_kiymette_bedel_kaydi_dogmaz()
    {
        var asset = await TruckAsync(100_000_00);
        _ledger.Entries.Clear();

        await _service.DisposeAsync(asset.Id, new DateOnly(2026, 2, 1), 0);

        Assert.That(_ledger.Entries.Any(e => e.DebitAccountCode == ChartOfAccounts.Bank), Is.False);
        Assert.That(_ledger.For(ChartOfAccounts.ExtraordinaryExpense, ChartOfAccounts.Vehicles)!.Amount,
            Is.EqualTo(100_000_00));
    }

    [Test]
    public async Task Elden_cikarilan_kiymet_amortisman_almaz()
    {
        var asset = await TruckAsync();
        await _service.DisposeAsync(asset.Id, new DateOnly(2026, 2, 1), 0);
        _ledger.Entries.Clear();

        var result = await _service.RunDepreciationAsync(2026, 3);

        Assert.That(result.Processed, Is.Zero);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Amortisman_tablosu_okunabilir()
    {
        var asset = await TruckAsync(100_000_00);

        var schedule = await _service.ScheduleAsync(asset.Id);

        Assert.That(schedule, Has.Count.EqualTo(5));
        Assert.That(schedule.Sum(r => r.Amount), Is.EqualTo(100_000_00));
    }
}
