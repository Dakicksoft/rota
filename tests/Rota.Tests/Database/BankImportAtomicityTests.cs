using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;
using Rota.Infrastructure.Ledger;
using Rota.Infrastructure.Persistence;

namespace Rota.Tests.Database;

/// <summary>
/// Ekstre içe aktarımının bütünlüğü.
///
/// <para><b>Bulunan sorun:</b> hareketler ve bakiye bir commit'te, otomatik eşleştirme
/// ayrı bir commit'te yazılıyordu. İkincisi düşerse (dövizli hareketin kuru yoksa, dönem
/// kapalıysa) hareketler kalıcı, eşleşmeler kayıp oluyordu. Kullanıcı ekstreyi yeniden
/// yüklediğinde parmak izi koruması tüm satırları mükerrer sayıp hiçbirini geri
/// getirmiyor; elde tek tek eşleme kalıyordu.</para>
///
/// <para><b>Neden gerçek veritabanı:</b> bellek içi sağlayıcıda işlem sınırı yok sayılıyor;
/// "tek transaction" iddiası orada sınanamaz.</para>
/// </summary>
[TestFixture]
public sealed class BankImportAtomicityTests : DatabaseTestBase
{
    private const string Csv =
        """
        tarih;açıklama;tutar;referans;bakiye
        14.03.2026;EFT Yıldız Lojistik FT-2026-0001;125000;FT-2026-0001;125000
        15.03.2026;Havale Demir Nakliyat;40000;;165000
        """;

    [Test]
    public async Task Ekstre_ve_eslestirme_tek_islemde_yazilir()
    {
        var account = await SeedAccountAsync();
        await SeedOpenInvoiceAsync("FT-2026-0001", 12_500_000);

        var result = await ServiceFor(rateAvailable: true)
            .ImportCsvAsync(account.Id, Csv);

        await using var db = NewContext();

        var rows = await db.BankTransactions.CountAsync(t => t.BankAccountId == account.Id);
        var matched = await db.BankTransactions
            .CountAsync(t => t.BankAccountId == account.Id && t.MatchStatus == BankMatchStatus.Matched);

        Assert.Multiple(() =>
        {
            Assert.That(result.Imported, Is.EqualTo(2));
            Assert.That(rows, Is.EqualTo(2));
            Assert.That(matched, Is.EqualTo(1), "Fatura numarası birebir tutan satır eşleşmeliydi.");
        });
    }

    [Test]
    public async Task Muhasebelestirme_duserse_satir_oneriye_iner_ekstre_kalir()
    {
        var account = await SeedAccountAsync(currency: "EUR");
        await SeedOpenInvoiceAsync("FT-2026-0001", 12_500_000);

        // Kur yok: dövizli hareket muhasebeleşemez. Eskiden bu, tüm eşleştirme
        // commit'ini düşürüyordu.
        var result = await ServiceFor(rateAvailable: false).ImportCsvAsync(account.Id, Csv);

        await using var db = NewContext();

        var rows = await db.BankTransactions.CountAsync(t => t.BankAccountId == account.Id);
        var matched = await db.BankTransactions
            .CountAsync(t => t.BankAccountId == account.Id && t.MatchStatus == BankMatchStatus.Matched);
        var suggested = await db.BankTransactions
            .CountAsync(t => t.BankAccountId == account.Id && t.MatchStatus == BankMatchStatus.Suggested);

        Assert.Multiple(() =>
        {
            Assert.That(rows, Is.EqualTo(2), "Ekstre satırları içeri girmeliydi.");
            Assert.That(result.Imported, Is.EqualTo(2));
            Assert.That(matched, Is.Zero, "Yevmiyesi olmayan hareket eşleşmiş sayılmamalı.");
            Assert.That(suggested, Is.EqualTo(1), "Aday korunmalı ki kullanıcı tek tıkla onaylasın.");
            Assert.That(result.Errors, Has.Some.Contains("kuru bulunamadı"),
                "Sessizce geçilirse banka bakiyesi defterle sessizce ayrışır.");
        });
    }

    [Test]
    public async Task Eslesemeyen_satir_yeniden_yuklemede_mukerrer_sayilir()
    {
        var account = await SeedAccountAsync();
        await SeedOpenInvoiceAsync("FT-2026-0001", 12_500_000);

        await ServiceFor(rateAvailable: true).ImportCsvAsync(account.Id, Csv);
        var second = await ServiceFor(rateAvailable: true).ImportCsvAsync(account.Id, Csv);

        // Parmak izi koruması kasıtlı: aynı ekstre iki kez yüklenirse bakiye iki katına
        // çıkardı. Bu davranışın kendisi doğru — sorun, ilk yüklemenin yarım kalmasıydı.
        Assert.Multiple(() =>
        {
            Assert.That(second.Imported, Is.Zero);
            Assert.That(second.Duplicates, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Eslestirilen_harekete_yevmiye_yazilir()
    {
        var account = await SeedAccountAsync();
        await SeedOpenInvoiceAsync("FT-2026-0001", 12_500_000);

        await ServiceFor(rateAvailable: true).ImportCsvAsync(account.Id, Csv);

        await using var db = NewContext();

        var journals = await db.LedgerJournals
            .CountAsync(j => j.SourceType == "bank-transaction");

        Assert.That(journals, Is.EqualTo(1),
            "Eşleşen hareketin karşılığı defterde olmalı; yoksa banka bakiyesi defterle tutmaz.");
    }

    [Test]
    public async Task Beklenmedik_hatada_ekstrenin_tamami_geri_alinir()
    {
        var account = await SeedAccountAsync();
        await SeedOpenInvoiceAsync("FT-2026-0001", 12_500_000);

        var db = NewContext();
        var service = new BankStatementService(db, new ExplodingLedger(), new FixedClock());
        await Assert.ThrowsAsync<TimeoutException>(() => service.ImportCsvAsync(account.Id, Csv));

        await using var verify = NewContext();

        var rows = await verify.BankTransactions.CountAsync(t => t.BankAccountId == account.Id);
        var balance = await verify.BankAccounts
            .Where(a => a.Id == account.Id).Select(a => a.Balance).FirstAsync();

        // Asıl kazanç bu: yarım kalan içe aktarım diye bir şey yok. Eskiden hareketler
        // ve bakiye kalıcı olur, ekstre yeniden yüklenemez hâle gelirdi.
        Assert.Multiple(() =>
        {
            Assert.That(rows, Is.Zero, "Hareketler geri alınmalıydı.");
            Assert.That(balance, Is.Zero, "Bakiye güncellemesi de geri alınmalıydı.");
        });
    }

    // ── Kurulum ─────────────────────────────────────────────────────────────

    private async Task<BankAccount> SeedAccountAsync(string currency = "TRY")
    {
        await using var db = NewContext();

        var account = BankAccount.Create(
            "Ana hesap", "Ziraat", currency: currency, ledgerAccountCode: ChartOfAccounts.Bank);

        account.CompanyId = CompanyId;
        db.BankAccounts.Add(account);

        await db.SaveChangesAsync();
        return account;
    }

    private async Task SeedOpenInvoiceAsync(string number, long amount)
    {
        await using var db = NewContext();

        var invoice = LedgerInvoice.Create(number, new DateOnly(2026, 3, 1), Guid.NewGuid(), "contact");
        invoice.CompanyId = CompanyId;
        db.LedgerInvoices.Add(invoice);

        var item = LedgerInvoiceItem.Create(invoice.Id, "Nakliye", amount, taxRate: 0m);
        item.CompanyId = CompanyId;
        db.LedgerInvoiceItems.Add(item);

        invoice.Recalculate([item]);
        invoice.MarkSent(new DateTime(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc));

        await db.SaveChangesAsync();
    }

    private BankStatementService ServiceFor(bool rateAvailable)
    {
        var db = NewContext();
        var clock = new FixedClock();

        var ledger = new LedgerService(
            db, clock, new StubExchangeRates(rateAvailable),
            new NumberSequenceService(new TenantContextFactory(CompanyId), new FixedUser(CompanyId)));

        return new BankStatementService(db, ledger, clock);
    }

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => new(2026, 3, 20, 10, 0, 0, DateTimeKind.Utc);
    }

    /// <summary>
    /// Öngörülmeyen bir arıza — ağ kopması, zaman aşımı. <c>InvalidOperationException</c>
    /// değil: o, satır düzeyinde ele alınan beklenen bir durum. Buradaki soru işlem
    /// sınırının gerçekten geri alıp almadığı.
    /// </summary>
    private sealed class ExplodingLedger : ILedgerService
    {
        public Task<LedgerJournal> CreateJournalEntryAsync(
            JournalEntryRequest request, CancellationToken cancellationToken = default) =>
            throw new TimeoutException("Defter yanıt vermedi.");

        public Task<LedgerAccount> GetOrCreateAccountAsync(
            string code, CancellationToken cancellationToken = default) =>
            throw new TimeoutException("Defter yanıt vermedi.");

        public Task<int> ProvisionDefaultAccountsAsync(CancellationToken cancellationToken = default) =>
            throw new TimeoutException("Defter yanıt vermedi.");

        public Task<long> RecalculateBalanceAsync(
            Guid accountId, CancellationToken cancellationToken = default) =>
            throw new TimeoutException("Defter yanıt vermedi.");
    }

    /// <summary>Kur ya var ya yok; testin ilgilendiği tek ayrım bu.</summary>
    private sealed class StubExchangeRates(bool available) : IExchangeRateService
    {
        public Task<ExchangeRate?> GetAsync(
            string currency, DateOnly date, int lookbackDays = 10, CancellationToken ct = default) =>
            Task.FromResult<ExchangeRate?>(null);

        public Task<decimal?> GetRateAsync(
            string? currency, DateOnly date, RateKind kind = RateKind.ForexBuying,
            CancellationToken ct = default) =>
            Task.FromResult(available ? 1m : (decimal?)null);

        public Task<IReadOnlyList<ExchangeRate>> ListAsync(
            DateOnly from, DateOnly to, string? currency = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ExchangeRate>>([]);

        public Task<RateSyncResult> SyncFromTcmbAsync(
            DateOnly? date = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ExchangeRate> UpsertAsync(
            string currency, DateOnly date, decimal forexBuying, decimal? forexSelling = null,
            decimal? banknoteBuying = null, decimal? banknoteSelling = null,
            int unit = 1, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class TenantContextFactory(Guid companyId) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => PostgresFixture.CreateContext(companyId);
    }

    private sealed class FixedUser(Guid companyId) : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId => Guid.Empty;
        public Guid? CompanyId { get; } = companyId;
    }
}
