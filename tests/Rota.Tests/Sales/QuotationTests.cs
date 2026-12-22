using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Infrastructure.Sales;

namespace Rota.Tests.Sales;

/// <summary>
/// Kurumsal fiyat teklifi.
///
/// <para>Kurumsal satışın zinciri talep → teklif → pazarlık → kabul → sipariş; ortası
/// sistem dışındaydı, teklif Excel'de yaşıyordu. Ölçülemeyen iki soru vardı: kazanma
/// oranı ve kayıp nedeni.</para>
/// </summary>
[TestFixture]
public sealed class QuotationTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private sealed class FixedClock(DateTime? at = null) : IDateTime
    {
        public DateTime Now { get; } = at ?? QuotationTests.Now;
    }

    private sealed class StubUser : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");
        public Guid? CompanyId { get; } = Guid.Parse("22222222-2222-2222-2222-222222222222");
    }

    private TestApplicationDbContext _db = null!;
    private QuotationService _service = null!;
    private Contact _customer = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _service = new QuotationService(
            _db, new TestNumberSequences(_db), new StubUser(), new FixedClock());

        _customer = Contact.Create("Anadolu Gıda A.Ş.", "customer");
        _db.Contacts.Add(_customer);
        await _db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    /// <summary>
    /// Saati ileri almış ikinci bir servis. Süresi dolmuş teklif <b>yaratılamaz</b> —
    /// domain buna izin vermiyor — dolayısıyla süre dolumu ancak zaman ilerletilerek
    /// test edilebilir.
    /// </summary>
    private QuotationService ServiceAt(int daysLater) =>
        new(_db, new TestNumberSequences(_db), new StubUser(),
            new FixedClock(Now.AddDays(daysLater)));

    private static QuotationLineInput Line(long unitPrice = 25_000_00, long quantity = 1_000) =>
        // Oran yüzde — defterle aynı birim. Kesir (0,20) verilseydi KDV yüz kat
        // küçük çıkardı; teklif ile fatura arasındaki fark ancak müşteri sorunca
        // görülürdü.
        new("İstanbul–Ankara FTL", quantity, unitPrice, VatRates.Standard, "İstanbul", "Ankara", "sefer");

    private Task<Quotation> DraftAsync(long unitPrice = 25_000_00, DateOnly? validUntil = null) =>
        _service.CreateAsync(_customer.Id, "2026 yıllık taşıma", [Line(unitPrice)], validUntil);

    private async Task<Quotation> SentAsync(long unitPrice = 25_000_00, DateOnly? validUntil = null)
    {
        var quotation = await DraftAsync(unitPrice, validUntil);
        await _service.SendAsync(quotation.Id);
        return quotation;
    }

    // ── Oluşturma ────────────────────────────────────────────────────────────

    [Test]
    public async Task Teklif_taslak_olarak_dogar_ve_toplamlar_hesaplanir()
    {
        var quotation = await DraftAsync();

        Assert.Multiple(() =>
        {
            Assert.That(quotation.Status, Is.EqualTo(QuotationStatus.Draft));
            Assert.That(quotation.Number, Is.EqualTo("TKF-2026-0001"));
            Assert.That(quotation.Revision, Is.EqualTo(1));
            Assert.That(quotation.Subtotal, Is.EqualTo(25_000_00));
            Assert.That(quotation.TaxTotal, Is.EqualTo(5_000_00));
            Assert.That(quotation.Total, Is.EqualTo(30_000_00));
        });
    }

    [Test]
    public async Task Gecerlilik_suresi_verilmezse_varsayilan_atanir()
    {
        // Süresiz teklif, aylar sonra bugünkü maliyetle bağlanmak demektir.
        var quotation = await DraftAsync();

        Assert.That(quotation.ValidUntil, Is.EqualTo(Today.AddDays(30)));
    }

    [Test]
    public void Gecerlilik_bitisi_gecmise_alinamaz()
    {
        Assert.Throws<ArgumentException>(() => Quotation.Create(
            "TKF-2026-0001", Guid.CreateVersion7(), "Müşteri", "Başlık",
            Today, Today.AddDays(-1)));
    }

    // ── Durum makinesi ───────────────────────────────────────────────────────

    [Test]
    public async Task Tutarsiz_teklif_gonderilemez()
    {
        var quotation = await _service.CreateAsync(
            _customer.Id, "Boş teklif", [new QuotationLineInput("Bedelsiz", 1_000, 0)]);

        var result = await _service.SendAsync(quotation.Id);

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public async Task Gonderilen_teklif_kabul_edilebilir()
    {
        var quotation = await SentAsync();

        var result = await _service.AcceptAsync(quotation.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(quotation.Status, Is.EqualTo(QuotationStatus.Accepted));
            Assert.That(quotation.RespondedAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task Taslak_teklif_kabul_edilemez()
    {
        // Müşteri görmediği bir teklifi kabul edemez.
        var quotation = await DraftAsync();

        Assert.That((await _service.AcceptAsync(quotation.Id)).Success, Is.False);
    }

    [Test]
    public async Task Suresi_dolmus_teklif_kabul_edilemez()
    {
        // Fiyat artık geçerli değil; kabul edilirse eski fiyata bağlanılır.
        var quotation = await SentAsync(validUntil: Today.AddDays(5));

        var result = await ServiceAt(10).AcceptAsync(quotation.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("geçerliliği"));
        });
    }

    [Test]
    public async Task Kabul_edilen_teklif_ikinci_kez_kabul_edilemez()
    {
        var quotation = await SentAsync();
        await _service.AcceptAsync(quotation.Id);

        Assert.That((await _service.AcceptAsync(quotation.Id)).Success, Is.False);
    }

    // ── Kayıp nedeni ─────────────────────────────────────────────────────────

    [Test]
    public async Task Ret_kayip_nedeni_ister()
    {
        // Nedensiz ret, kazanma oranı analizini anlamsız kılar.
        var quotation = await SentAsync();

        var result = await _service.RejectAsync(quotation.Id, QuotationLossReason.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Kayıp nedeni"));
        });
    }

    [Test]
    public async Task Ret_nedeniyle_birlikte_kaydedilir()
    {
        var quotation = await SentAsync();

        await _service.RejectAsync(quotation.Id, QuotationLossReason.Price, "Rakip %8 altında.");

        Assert.Multiple(() =>
        {
            Assert.That(quotation.Status, Is.EqualTo(QuotationStatus.Rejected));
            Assert.That(quotation.LossReason, Is.EqualTo(QuotationLossReason.Price));
            Assert.That(quotation.LossNote, Is.EqualTo("Rakip %8 altında."));
        });
    }

    // ── Revizyon zinciri ─────────────────────────────────────────────────────

    [Test]
    public async Task Revizyon_numarayi_korur_sirayi_artirir()
    {
        var first = await SentAsync(25_000_00);

        var result = await _service.ReviseAsync(first.Id, [Line(22_000_00)]);
        var revision = await _db.Quotations.SingleAsync(q => q.Id == result.QuotationId);

        Assert.Multiple(() =>
        {
            Assert.That(revision.Number, Is.EqualTo(first.Number));
            Assert.That(revision.Revision, Is.EqualTo(2));
            Assert.That(revision.SupersedesId, Is.EqualTo(first.Id));
            Assert.That(revision.Status, Is.EqualTo(QuotationStatus.Draft));
        });
    }

    [Test]
    public async Task Revizyon_eski_surumu_silmez()
    {
        // Hangi fiyattan başlanıp nereye inildiği iskonto disiplininin tek kaydı.
        var first = await SentAsync(25_000_00);
        await _service.ReviseAsync(first.Id, [Line(22_000_00)]);

        var all = await _db.Quotations.OrderBy(q => q.Revision).ToListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(all, Has.Count.EqualTo(2));
            Assert.That(all[0].Status, Is.EqualTo(QuotationStatus.Superseded));
            Assert.That(all[0].Total, Is.EqualTo(30_000_00), "eski fiyat korunmalı");
            Assert.That(all[1].Total, Is.EqualTo(26_400_00));
        });
    }

    [Test]
    public async Task Kabul_edilen_teklif_revize_edilemez()
    {
        var quotation = await SentAsync();
        await _service.AcceptAsync(quotation.Id);

        Assert.That((await _service.ReviseAsync(quotation.Id, [Line(20_000_00)])).Success, Is.False);
    }

    // ── Süre dolumu ──────────────────────────────────────────────────────────

    [Test]
    public async Task Suresi_dolan_teklif_isaretlenir()
    {
        var quotation = await SentAsync(validUntil: Today.AddDays(5));

        var expired = await ServiceAt(10).ExpireOverdueAsync();

        Assert.Multiple(() =>
        {
            Assert.That(expired, Is.EqualTo(1));
            Assert.That(quotation.Status, Is.EqualTo(QuotationStatus.Expired));
            Assert.That(quotation.LossReason, Is.EqualTo(QuotationLossReason.NoResponse));
        });
    }

    [Test]
    public async Task Suresi_dolmamis_teklif_isaretlenmez()
    {
        await SentAsync(validUntil: Today.AddDays(10));

        Assert.That(await _service.ExpireOverdueAsync(), Is.Zero);
    }

    [Test]
    public async Task Taslak_teklif_suresi_dolsa_da_isaretlenmez()
    {
        // Gönderilmemiş teklif için "cevapsız kaldı" demek anlamsız.
        await DraftAsync(validUntil: Today.AddDays(5));

        Assert.That(await ServiceAt(10).ExpireOverdueAsync(), Is.Zero);
    }

    // ── Kazanma oranı ────────────────────────────────────────────────────────

    [Test]
    public async Task Kazanma_orani_cevaplananlar_uzerinden()
    {
        // Taslak ve revize edilenler paydada yer alsaydı oran hep düşük çıkar ve satış
        // performansı yanlış okunurdu.
        var won = await SentAsync();
        await _service.AcceptAsync(won.Id);

        var lost = await SentAsync();
        await _service.RejectAsync(lost.Id, QuotationLossReason.Price);

        await SentAsync();          // hâlâ açık
        await DraftAsync();         // taslak

        var stats = await _service.StatsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(stats.Total, Is.EqualTo(4));
            Assert.That(stats.Accepted, Is.EqualTo(1));
            Assert.That(stats.Rejected, Is.EqualTo(1));
            Assert.That(stats.Open, Is.EqualTo(1));
            Assert.That(stats.WinRate, Is.EqualTo(0.5m));
        });
    }

    [Test]
    public async Task Kayip_nedenleri_gruplanir()
    {
        foreach (var reason in new[]
                 {
                     QuotationLossReason.Price, QuotationLossReason.Price,
                     QuotationLossReason.Competitor,
                 })
        {
            var quotation = await SentAsync();
            await _service.RejectAsync(quotation.Id, reason);
        }

        var stats = await _service.StatsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(stats.LossReasons[0].Reason, Is.EqualTo("Fiyat"));
            Assert.That(stats.LossReasons[0].Count, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Cevaplanmamis_teklif_orani_bozmaz()
    {
        await SentAsync();

        Assert.That((await _service.StatsAsync()).WinRate, Is.Zero,
            "hiç cevap yoksa oran sıfır; bölme hatası olmamalı");
    }

    [Test]
    public async Task Kabul_edilen_tutar_toplanir()
    {
        var first = await SentAsync(25_000_00);
        await _service.AcceptAsync(first.Id);

        var second = await SentAsync(10_000_00);
        await _service.AcceptAsync(second.Id);

        Assert.That((await _service.StatsAsync()).AcceptedValue, Is.EqualTo(42_000_00));
    }

    // ── Geri çekme ───────────────────────────────────────────────────────────

    [Test]
    public async Task Teklif_geri_cekilebilir()
    {
        var quotation = await SentAsync();

        var result = await _service.WithdrawAsync(quotation.Id, "Kapasite kalmadı.");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(quotation.Status, Is.EqualTo(QuotationStatus.Withdrawn));
        });
    }

    [Test]
    public async Task Kabul_edilen_teklif_geri_cekilemez()
    {
        var quotation = await SentAsync();
        await _service.AcceptAsync(quotation.Id);

        Assert.That((await _service.WithdrawAsync(quotation.Id)).Success, Is.False);
    }

    // ── Satırlar ─────────────────────────────────────────────────────────────

    [Test]
    public async Task Satirlar_guzergah_bilgisini_tasir()
    {
        var quotation = await DraftAsync();

        var (_, lines) = await _service.GetAsync(quotation.Id);

        Assert.Multiple(() =>
        {
            Assert.That(lines, Has.Count.EqualTo(1));
            Assert.That(lines[0].OriginCity, Is.EqualTo("İstanbul"));
            Assert.That(lines[0].DestinationCity, Is.EqualTo("Ankara"));
        });
    }

    [Test]
    public async Task Gonderilen_teklifin_toplami_degistirilemez()
    {
        var quotation = await SentAsync();

        Assert.That(quotation.Recalculate([]), Is.False, "gönderilmiş teklif yeniden hesaplanmaz");
        Assert.That(quotation.Total, Is.EqualTo(30_000_00));
    }
}
