using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Ekstre içe aktarma: biçim ayrıştırma, mükerrer koruması ve eşleşmenin muhasebeye
/// yansıması. Bu üçünden biri bozulursa banka bakiyesi defterle tutmaz.
/// </summary>
[TestFixture]
public sealed class BankStatementServiceTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 9, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => BankStatementServiceTests.Now;
    }

    /// <summary>Yevmiye kaydını yazmak yerine biriktirir — hangi hesapların hareket
    /// gördüğü testte doğrudan okunabilsin.</summary>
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
    }

    private TestApplicationDbContext _db = null!;
    private RecordingLedger _ledger = null!;
    private BankStatementService _service = null!;
    private BankAccount _account = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _ledger = new RecordingLedger();
        _service = new BankStatementService(_db, _ledger, new FixedClock());

        _account = BankAccount.Create("Ana hesap", "Ziraat", "Kadıköy", "TR33 0006 1005 1978 6457 8413 26");
        _db.BankAccounts.Add(_account);
        await _db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    // ── CSV ayrıştırma ──────────────────────────────────────────────────────────

    [Test]
    public async Task Baslik_satiri_atlanir_ve_turkce_tutar_kurusa_cevrilir()
    {
        const string csv = """
            tarih;açıklama;tutar;referans;bakiye
            20.05.2026;GELEN HAVALE ANADOLU;1.234,56;DEK-1;5.000,00
            """;

        var result = await _service.ImportCsvAsync(_account.Id, csv, autoMatch: false);
        var transaction = await _db.BankTransactions.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.Imported, Is.EqualTo(1));
            Assert.That(result.Errors, Is.Empty, "başlık satırı hata sayılmamalı");
            Assert.That(transaction.Amount, Is.EqualTo(123_456));
            Assert.That(transaction.BalanceAfter, Is.EqualTo(500_000));
            Assert.That(transaction.TransactionDate, Is.EqualTo(new DateOnly(2026, 5, 20)));
            Assert.That(transaction.Reference, Is.EqualTo("DEK-1"));
        });
    }

    [Test]
    public async Task Ingilizce_biçimli_tutar_da_okunur()
    {
        // Kimi banka dışa aktarımı "1,234.56" verir; ondalık ayracı en sondaki işarettir.
        const string csv = "20.05.2026;GELEN HAVALE;1,234.56;;";

        await _service.ImportCsvAsync(_account.Id, csv, autoMatch: false);

        Assert.That((await _db.BankTransactions.SingleAsync()).Amount, Is.EqualTo(123_456));
    }

    [Test]
    public async Task Eksi_tutar_giden_odeme_sayilir()
    {
        await _service.ImportCsvAsync(_account.Id, "20.05.2026;HAKEDIS ODEMESI;-850,00;;", autoMatch: false);

        var transaction = await _db.BankTransactions.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(transaction.Amount, Is.EqualTo(-85_000));
            Assert.That(transaction.IsIncoming, Is.False);
        });
    }

    [Test]
    public async Task Bozuk_satir_dosyayi_dusurmez_raporlanir()
    {
        const string csv = """
            20.05.2026;ILK HAREKET;100,00;;
            bozuk satır
            21.05.2026;IKINCI HAREKET;200,00;;
            """;

        var result = await _service.ImportCsvAsync(_account.Id, csv, autoMatch: false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Imported, Is.EqualTo(2));
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.Contain("2. satır"));
        });
    }

    [Test]
    public async Task Bos_dosya_hata_dondurur()
    {
        var result = await _service.ImportCsvAsync(_account.Id, "   ", autoMatch: false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Imported, Is.Zero);
            Assert.That(result.Errors, Is.Not.Empty);
        });
    }

    [Test]
    public async Task Tanimsiz_hesap_ice_aktarmayi_reddeder()
    {
        var result = await _service.ImportCsvAsync(
            Guid.NewGuid(), "20.05.2026;HAVALE;100,00;;", autoMatch: false);

        Assert.That(result.Imported, Is.Zero);
        Assert.That(result.Errors, Is.Not.Empty);
    }

    // ── Mükerrer koruması ───────────────────────────────────────────────────────

    [Test]
    public async Task Ayni_ekstre_iki_kez_yuklenirse_satirlar_cogalmaz()
    {
        const string csv = "20.05.2026;GELEN HAVALE;1.000,00;DEK-1;";

        await _service.ImportCsvAsync(_account.Id, csv, autoMatch: false);
        var second = await _service.ImportCsvAsync(_account.Id, csv, autoMatch: false);

        var account = await _db.BankAccounts.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(second.Imported, Is.Zero);
            Assert.That(second.Duplicates, Is.EqualTo(1));
            Assert.That(_db.BankTransactions.Count(), Is.EqualTo(1));
            Assert.That(account.Balance, Is.EqualTo(100_000), "bakiye iki katına çıkmamalı");
        });
    }

    [Test]
    public async Task Dosya_icindeki_tekrar_da_atlanir()
    {
        const string csv = """
            20.05.2026;GELEN HAVALE;1.000,00;;
            20.05.2026;GELEN HAVALE;1.000,00;;
            """;

        var result = await _service.ImportCsvAsync(_account.Id, csv, autoMatch: false);

        Assert.That(result.Imported, Is.EqualTo(1));
        Assert.That(result.Duplicates, Is.EqualTo(1));
    }

    [Test]
    public void Ayni_gun_ayni_tutar_farkli_aciklama_farkli_parmak_izidir()
    {
        var accountId = Guid.NewGuid();
        var date = new DateOnly(2026, 5, 20);

        var first = BankTransaction.BuildFingerprint(accountId, date, 100_000, "ANADOLU HAVALE");
        var second = BankTransaction.BuildFingerprint(accountId, date, 100_000, "BETA HAVALE");

        Assert.That(first, Is.Not.EqualTo(second));
    }

    [Test]
    public void Parmak_izi_noktalama_ve_kucuk_harf_farkini_yok_sayar()
    {
        var accountId = Guid.NewGuid();
        var date = new DateOnly(2026, 5, 20);

        Assert.That(
            BankTransaction.BuildFingerprint(accountId, date, 100_000, "gelen havale, dek-1"),
            Is.EqualTo(BankTransaction.BuildFingerprint(accountId, date, 100_000, "GELEN HAVALE DEK1")));
    }

    [Test]
    public async Task Ekstre_bakiyeyi_ve_son_tarihi_ilerletir()
    {
        await _service.ImportCsvAsync(_account.Id, """
            20.05.2026;GELEN HAVALE;1.000,00;;
            22.05.2026;MASRAF;-50,00;;
            """, autoMatch: false);

        var account = await _db.BankAccounts.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(account.Balance, Is.EqualTo(95_000));
            Assert.That(account.LastStatementDate, Is.EqualTo(new DateOnly(2026, 5, 22)));
        });
    }

    // ── Eşleştirme ve muhasebe ──────────────────────────────────────────────────

    [Test]
    public async Task Belge_numarali_havale_otomatik_eslesir_ve_muhasebelesir()
    {
        await SeedInvoiceAsync("FTR-2026-0042", "Anadolu Nakliyat", 100_000);

        var result = await _service.ImportCsvAsync(
            _account.Id, "20.05.2026;HAVALE FTR-2026-0042;1.000,00;;", autoMatch: true);

        var transaction = await _db.BankTransactions.SingleAsync();
        var entry = _ledger.Entries.Single();

        Assert.Multiple(() =>
        {
            Assert.That(result.AutoMatched, Is.EqualTo(1));
            Assert.That(transaction.MatchStatus, Is.EqualTo(BankMatchStatus.Matched));
            Assert.That(transaction.MatchedType, Is.EqualTo("invoice"));
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.Bank));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.AccountsReceivable));
            Assert.That(entry.Amount, Is.EqualTo(100_000));
        });
    }

    [Test]
    public async Task Emin_olunmayan_oneri_muhasebelesmez()
    {
        await SeedInvoiceAsync("FTR-2026-0042", "Anadolu Nakliyat", 100_000);

        // Yalnızca tutar tutuyor: eşiğin altında kalır, kullanıcı onaylamalı.
        var result = await _service.ImportCsvAsync(
            _account.Id, "20.05.2026;GELEN HAVALE;1.000,00;;", autoMatch: true);

        var transaction = await _db.BankTransactions.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.AutoMatched, Is.Zero);
            Assert.That(transaction.MatchStatus, Is.EqualTo(BankMatchStatus.Suggested));
            Assert.That(transaction.MatchedId, Is.Not.Null, "aday kullanıcıya gösterilmeli");
            Assert.That(_ledger.Entries, Is.Empty, "onaysız kayıt deftere yazılmamalı");
        });
    }

    [Test]
    public async Task Oneri_listesi_puana_gore_siralanir()
    {
        await SeedInvoiceAsync("FTR-2026-0042", "Anadolu Nakliyat", 100_000);
        await SeedInvoiceAsync("FTR-2026-0099", "Beta Taşımacılık", 100_000);

        await _service.ImportCsvAsync(
            _account.Id, "20.05.2026;GELEN HAVALE ANADOLU;1.000,00;;", autoMatch: false);

        var transaction = await _db.BankTransactions.SingleAsync();
        var suggestions = await _service.SuggestAsync(transaction.Id);

        Assert.That(suggestions, Has.Count.EqualTo(2));
        Assert.That(suggestions[0].Candidate.DocumentNo, Is.EqualTo("FTR-2026-0042"));
    }

    [Test]
    public async Task Elle_eslestirme_tahsilat_kaydi_yazar()
    {
        var invoiceId = await SeedInvoiceAsync("FTR-1", "Anadolu", 100_000);
        var transaction = await ImportSingleAsync("20.05.2026;GELEN HAVALE;1.000,00;;");

        var result = await _service.MatchAsync(transaction.Id, invoiceId, "invoice");

        Assert.That(result.Success, Is.True);
        Assert.That(_ledger.Entries, Has.Count.EqualTo(1));
        Assert.That(_ledger.Entries[0].Type, Is.EqualTo(JournalEntryType.InvoicePayment));
    }

    [Test]
    public async Task Ayni_hareket_iki_kez_eslestirilemez()
    {
        var invoiceId = await SeedInvoiceAsync("FTR-1", "Anadolu", 100_000);
        var transaction = await ImportSingleAsync("20.05.2026;GELEN HAVALE;1.000,00;;");

        await _service.MatchAsync(transaction.Id, invoiceId, "invoice");
        var second = await _service.MatchAsync(transaction.Id, invoiceId, "invoice");

        Assert.That(second.Success, Is.False);
        Assert.That(_ledger.Entries, Has.Count.EqualTo(1), "kayıt iki kez yazılmamalı");
    }

    [Test]
    public async Task Eslesmeyi_geri_almak_kaydi_silmez_ters_kayit_atar()
    {
        var invoiceId = await SeedInvoiceAsync("FTR-1", "Anadolu", 100_000);
        var transaction = await ImportSingleAsync("20.05.2026;GELEN HAVALE;1.000,00;;");

        await _service.MatchAsync(transaction.Id, invoiceId, "invoice");
        await _service.UnmatchAsync(transaction.Id);

        var reloaded = await _db.BankTransactions.SingleAsync();

        Assert.That(_ledger.Entries, Has.Count.EqualTo(2), "denetim izi için ters kayıt");
        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries[1].DebitAccountCode, Is.EqualTo(_ledger.Entries[0].CreditAccountCode));
            Assert.That(_ledger.Entries[1].CreditAccountCode, Is.EqualTo(_ledger.Entries[0].DebitAccountCode));
            Assert.That(reloaded.MatchStatus, Is.EqualTo(BankMatchStatus.Unmatched));
            Assert.That(reloaded.MatchedId, Is.Null);
        });
    }

    [Test]
    public async Task Eslesmemis_hareketi_geri_almak_kayit_uretmez()
    {
        var transaction = await ImportSingleAsync("20.05.2026;GELEN HAVALE;1.000,00;;");

        var result = await _service.UnmatchAsync(transaction.Id);

        Assert.That(result.Success, Is.True);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Banka_masrafi_yok_sayilinca_giderlesir()
    {
        var transaction = await ImportSingleAsync("20.05.2026;EFT MASRAFI;-12,50;;");

        var result = await _service.IgnoreAsync(transaction.Id, "EFT masrafı");
        var reloaded = await _db.BankTransactions.SingleAsync();
        var entry = _ledger.Entries.Single();

        Assert.That(result.Success, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.MatchStatus, Is.EqualTo(BankMatchStatus.Ignored));
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.AdminExpenses));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.Bank));
            Assert.That(entry.Amount, Is.EqualTo(1_250), "tutar mutlak değerle yazılır");
        });
    }

    [Test]
    public async Task Eslesmis_hareket_yok_sayilamaz()
    {
        var invoiceId = await SeedInvoiceAsync("FTR-1", "Anadolu", 100_000);
        var transaction = await ImportSingleAsync("20.05.2026;GELEN HAVALE;1.000,00;;");
        await _service.MatchAsync(transaction.Id, invoiceId, "invoice");

        var result = await _service.IgnoreAsync(transaction.Id, "yanlış işlem");

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Does.Contain("geri alın"));
    }

    [Test]
    public async Task Kapali_fatura_aday_olmaz()
    {
        // Bakiyesi sıfırlanan fatura listede kalırsa kullanıcı aynı tahsilatı iki kez işler.
        await SeedInvoiceAsync("FTR-1", "Anadolu", 100_000, paid: true);
        var transaction = await ImportSingleAsync("20.05.2026;HAVALE FTR-1;1.000,00;;");

        Assert.That(await _service.SuggestAsync(transaction.Id), Is.Empty);
    }

    [Test]
    public async Task Taslak_fatura_aday_olmaz()
    {
        await SeedInvoiceAsync("FTR-1", "Anadolu", 100_000, send: false);
        var transaction = await ImportSingleAsync("20.05.2026;HAVALE FTR-1;1.000,00;;");

        Assert.That(await _service.SuggestAsync(transaction.Id), Is.Empty);
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    private async Task<Guid> SeedInvoiceAsync(
        string number, string customerName, long amount, bool paid = false, bool send = true)
    {
        var customer = Contact.Create(customerName, "customer");
        _db.Contacts.Add(customer);

        var invoice = LedgerInvoice.Create(number, new DateOnly(2026, 5, 1), customer.Id,
            dueDate: new DateOnly(2026, 5, 31));

        if (send) invoice.MarkSent(Now);

        var item = LedgerInvoiceItem.Create(invoice.Id, "Taşıma bedeli", amount, taxRate: 0);
        invoice.Recalculate([item]);
        if (paid) invoice.RecordPayment(invoice.Total, Now);

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();

        return invoice.Id;
    }

    private async Task<BankTransaction> ImportSingleAsync(string csvLine)
    {
        await _service.ImportCsvAsync(_account.Id, csvLine, autoMatch: false);
        _ledger.Entries.Clear();
        return await _db.BankTransactions.SingleAsync();
    }
}
