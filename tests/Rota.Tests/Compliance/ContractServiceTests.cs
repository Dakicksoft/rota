using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Infrastructure.Compliance;

namespace Rota.Tests.Compliance;

/// <summary>
/// Sözleşme servisinin yürürlük seçimi, şart yönetimi ve süre işleme davranışı.
/// </summary>
[TestFixture]
public sealed class ContractServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => ContractServiceTests.Now;
    }

    private TestApplicationDbContext _db = null!;
    private ContractService _service = null!;
    private Contact _customer = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _service = new ContractService(_db, new TestNumberSequences(_db), new FixedClock());

        _customer = Contact.Create("Anadolu Nakliyat", "customer");
        _db.Contacts.Add(_customer);
        await _db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private Task<Contract> CreateAsync(
        DateOnly? startsOn = null, DateOnly? endsOn = null, bool autoRenews = false,
        IReadOnlyDictionary<ContractTermType, long>? terms = null) =>
        _service.CreateAsync("Yıllık taşıma", ContractKind.Customer, _customer.Id,
            startsOn ?? Today.AddMonths(-6), endsOn ?? Today.AddMonths(6), autoRenews,
            terms: terms);

    [Test]
    public async Task Numara_yil_bazli_uretilir_ve_cari_adi_cozulur()
    {
        var contract = await CreateAsync();

        Assert.Multiple(() =>
        {
            Assert.That(contract.Number, Is.EqualTo("SZL-2026-0001"));
            Assert.That(contract.PartyName, Is.EqualTo("Anadolu Nakliyat"));
        });
    }

    [Test]
    public async Task Olmayan_cariyle_sozlesme_kurulamaz()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.CreateAsync("Hatalı", ContractKind.Customer, Guid.NewGuid(), Today));
    }

    [Test]
    public async Task Sartlar_kurulusta_yazilir()
    {
        var contract = await CreateAsync(terms: new Dictionary<ContractTermType, long>
        {
            [ContractTermType.FreeWaitingMinutes] = 120,
            [ContractTermType.DemurrageHourlyRate] = 350_00,
        });

        Assert.Multiple(async () =>
        {
            Assert.That(await _service.TermValueAsync(contract.Id, ContractTermType.FreeWaitingMinutes),
                Is.EqualTo(120));
            Assert.That(await _service.TermValueAsync(contract.Id, ContractTermType.DemurrageHourlyRate),
                Is.EqualTo(350_00));
        });
    }

    [Test]
    public async Task Tanimsiz_sart_null_doner()
    {
        var contract = await CreateAsync();

        Assert.That(await _service.TermValueAsync(contract.Id, ContractTermType.LiabilityCap), Is.Null);
    }

    [Test]
    public async Task Sart_ikinci_kez_yazilirsa_guncellenir()
    {
        var contract = await CreateAsync();

        await _service.SetTermAsync(contract.Id, ContractTermType.PaymentTermDays, 30);
        await _service.SetTermAsync(contract.Id, ContractTermType.PaymentTermDays, 45);

        var terms = await _db.ContractTerms
            .Where(t => t.ContractId == contract.Id && t.Type == ContractTermType.PaymentTermDays)
            .ToListAsync();

        Assert.That(terms, Has.Count.EqualTo(1), "aynı şart iki satır açmamalı");
        Assert.That(terms[0].Value, Is.EqualTo(45));
    }

    [Test]
    public async Task Imzalanmamis_sozlesme_yururlukte_sayilmaz()
    {
        await CreateAsync();

        Assert.That(await _service.EffectiveForAsync(_customer.Id, ContractKind.Customer), Is.Null);
    }

    [Test]
    public async Task Yururlukteki_sozlesme_bulunur()
    {
        var contract = await CreateAsync();
        await _service.ActivateAsync(contract.Id);

        var effective = await _service.EffectiveForAsync(_customer.Id, ContractKind.Customer);

        Assert.That(effective?.Id, Is.EqualTo(contract.Id));
    }

    [Test]
    public async Task Ust_uste_binen_sozlesmede_en_gec_baslayan_gecerlidir()
    {
        var old = await CreateAsync(Today.AddMonths(-12), Today.AddMonths(6));
        await _service.ActivateAsync(old.Id);

        var fresh = await CreateAsync(Today.AddMonths(-1), Today.AddMonths(11));
        await _service.ActivateAsync(fresh.Id);

        var effective = await _service.EffectiveForAsync(_customer.Id, ContractKind.Customer);

        Assert.That(effective?.Id, Is.EqualTo(fresh.Id));
    }

    [Test]
    public async Task Gecmis_tarihli_sorgu_o_gunun_sozlesmesini_verir()
    {
        var contract = await CreateAsync(Today.AddMonths(-2), Today.AddMonths(2));
        await _service.ActivateAsync(contract.Id);

        Assert.Multiple(async () =>
        {
            Assert.That(await _service.EffectiveForAsync(
                _customer.Id, ContractKind.Customer, Today.AddMonths(-3)), Is.Null);
            Assert.That(await _service.EffectiveForAsync(
                _customer.Id, ContractKind.Customer, Today.AddMonths(1)), Is.Not.Null);
        });
    }

    [Test]
    public async Task Suresi_gecen_sozlesme_islemede_kapanir()
    {
        var contract = await CreateAsync(Today.AddMonths(-13), Today.AddDays(-2));
        await _service.ActivateAsync(contract.Id);

        var (expired, renewed) = await _service.ProcessExpiriesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(expired, Is.EqualTo(1));
            Assert.That(renewed, Is.Zero);
        });

        var reloaded = await _db.Contracts.SingleAsync(c => c.Id == contract.Id);
        Assert.That(reloaded.Status, Is.EqualTo(ContractStatus.Expired));
    }

    [Test]
    public async Task Uzama_sartli_sozlesme_kapanmaz_uzar()
    {
        var contract = await CreateAsync(Today.AddMonths(-13), Today.AddDays(-2), autoRenews: true);
        await _service.ActivateAsync(contract.Id);

        var (expired, renewed) = await _service.ProcessExpiriesAsync();
        var reloaded = await _db.Contracts.SingleAsync(c => c.Id == contract.Id);

        Assert.Multiple(() =>
        {
            Assert.That(renewed, Is.EqualTo(1));
            Assert.That(expired, Is.Zero);
            Assert.That(reloaded.Status, Is.EqualTo(ContractStatus.Active));
            Assert.That(reloaded.EndsOn, Is.EqualTo(Today.AddDays(-2).AddMonths(12)));
        });
    }

    [Test]
    public async Task Bildirim_tarihi_gecen_sozlesme_basa_alinir()
    {
        // 20 gün sonra bitiyor ama bildirim süresi 30 gün: tarih geçmiş, uzama engellenemez.
        var urgent = await CreateAsync(Today.AddMonths(-11), Today.AddDays(20), autoRenews: true,
            terms: new Dictionary<ContractTermType, long>
            {
                [ContractTermType.NoticePeriodDays] = 30,
            });

        await _service.ActivateAsync(urgent.Id);

        var later = await CreateAsync(Today.AddMonths(-6), Today.AddDays(50));
        await _service.ActivateAsync(later.Id);

        var alerts = await _service.ExpiringAsync(60);

        Assert.That(alerts, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(alerts[0].ContractId, Is.EqualTo(urgent.Id));
            Assert.That(alerts[0].NoticeDeadlinePassed, Is.True);
            Assert.That(alerts[1].NoticeDeadlinePassed, Is.False);
        });
    }

    [Test]
    public async Task Pencere_disindaki_sozlesme_uyari_vermez()
    {
        var contract = await CreateAsync(endsOn: Today.AddDays(200));
        await _service.ActivateAsync(contract.Id);

        Assert.That(await _service.ExpiringAsync(60), Is.Empty);
    }

    [Test]
    public async Task Taslak_sozlesme_uyari_listesine_girmez()
    {
        await CreateAsync(endsOn: Today.AddDays(10));

        Assert.That(await _service.ExpiringAsync(60), Is.Empty);
    }

    [Test]
    public async Task Feshedilen_sozlesme_yururlukten_cikar()
    {
        var contract = await CreateAsync();
        await _service.ActivateAsync(contract.Id);
        await _service.TerminateAsync(contract.Id, "Ödeme gecikmeleri");

        Assert.That(await _service.EffectiveForAsync(_customer.Id, ContractKind.Customer), Is.Null);
    }

    [Test]
    public async Task Olmayan_sozlesmede_islemler_hata_doner()
    {
        var missing = Guid.NewGuid();

        Assert.Multiple(async () =>
        {
            Assert.That((await _service.ActivateAsync(missing)).Success, Is.False);
            Assert.That((await _service.RenewAsync(missing)).Success, Is.False);
            Assert.That((await _service.SetTermAsync(missing, ContractTermType.PaymentTermDays, 30)).Success,
                Is.False);
        });
    }
}
