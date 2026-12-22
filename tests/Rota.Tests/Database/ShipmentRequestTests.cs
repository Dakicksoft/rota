using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Portal;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Portaldan gelen taşıma talepleri.
///
/// <para>Talep, müşterinin operasyona dokunabildiği tek yer — o yüzden iki şey sınanıyor:
/// müşterinin yalnızca kendi talebine erişebilmesi ve durum geçişlerinin tek yönlü
/// olması. Reddedilmiş ya da zaten siparişe bağlanmış bir talebin yeniden işlenmesi,
/// aynı yükün iki kez taşınması demek.</para>
/// </summary>
[TestFixture]
public sealed class ShipmentRequestTests : DatabaseTestBase
{
    private static readonly DateTime Now = new(2026, 8, 11, 12, 0, 0, DateTimeKind.Utc);

    private async Task<Guid> SeedCustomerAsync(string name)
    {
        await using var db = NewContext();
        var contact = Contact.Create(name);
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();
        return contact.Id;
    }

    private async Task<Guid> SeedRequestAsync(Guid customerId)
    {
        await using var db = NewContext();
        var request = ShipmentRequest.Create(
            customerId, "İstanbul / Tuzla — Fabrika", "Ankara / OSTİM — Depo", "20 palet beyaz eşya",
            weightKg: 4500, pieceCount: 20);

        db.ShipmentRequests.Add(request);
        await db.SaveChangesAsync();
        return request.Id;
    }

    // ── Alan doğrulaması ────────────────────────────────────────────────────

    [Test]
    public void Zorunlu_alanlar_bos_birakilamiyor()
    {
        var customerId = Guid.NewGuid();

        Assert.Multiple(() =>
        {
            Assert.That(() => ShipmentRequest.Create(customerId, "  ", "Teslim", "Yük"),
                Throws.ArgumentException, "alım adresi boş kabul edildi");
            Assert.That(() => ShipmentRequest.Create(customerId, "Alım", "  ", "Yük"),
                Throws.ArgumentException, "teslim adresi boş kabul edildi");
            Assert.That(() => ShipmentRequest.Create(customerId, "Alım", "Teslim", "  "),
                Throws.ArgumentException, "yük açıklaması boş kabul edildi");
            // Sıfır ağırlık ya da sıfır parça, operasyonda karşılığı olmayan bir talep.
            Assert.That(() => ShipmentRequest.Create(customerId, "A", "B", "Y", weightKg: 0),
                Throws.ArgumentException);
            Assert.That(() => ShipmentRequest.Create(customerId, "A", "B", "Y", pieceCount: 0),
                Throws.ArgumentException);
        });
    }

    // ── Durum geçişleri ─────────────────────────────────────────────────────

    [Test]
    public void Reddedilen_talep_yeniden_islenemiyor()
    {
        var request = ShipmentRequest.Create(Guid.NewGuid(), "A", "B", "Yük");
        request.Reject("Bu güzergâhta aracımız yok.", Now, null);

        Assert.Multiple(() =>
        {
            Assert.That(request.Status, Is.EqualTo(ShipmentRequestStatus.Rejected));
            Assert.That(request.RejectionReason, Is.Not.Null.And.Not.Empty);
            Assert.That(() => request.MarkConverted(Guid.NewGuid(), Now, null),
                Throws.InvalidOperationException, "reddedilen talep siparişe bağlanabildi");
            Assert.That(() => request.Reject("başka gerekçe", Now, null),
                Throws.InvalidOperationException);
        });
    }

    [Test]
    public void Siparise_baglanan_talep_ikinci_kez_baglanamiyor()
    {
        // Asıl risk: aynı yükün iki siparişe dönüşmesi, yani iki kez taşınması.
        var request = ShipmentRequest.Create(Guid.NewGuid(), "A", "B", "Yük");
        request.MarkConverted(Guid.NewGuid(), Now, null);

        Assert.That(() => request.MarkConverted(Guid.NewGuid(), Now, null),
            Throws.InvalidOperationException);
    }

    [Test]
    public void Reddetme_gerekcesi_zorunlu()
    {
        // Gerekçesiz ret, müşterinin aynı talebi tekrar göndermesine yol açar.
        var request = ShipmentRequest.Create(Guid.NewGuid(), "A", "B", "Yük");

        Assert.That(() => request.Reject("  ", Now, null), Throws.ArgumentException);
    }

    [Test]
    public void Karar_verilmis_talep_musteri_tarafindan_iptal_edilemiyor()
    {
        var request = ShipmentRequest.Create(Guid.NewGuid(), "A", "B", "Yük");
        request.MarkConverted(Guid.NewGuid(), Now, null);

        Assert.That(() => request.CancelByCustomer(Now), Throws.InvalidOperationException);
    }

    // ── Sahiplik ────────────────────────────────────────────────────────────

    [Test]
    public async Task Musteri_yalnizca_kendi_taleplerini_goruyor()
    {
        var birinci = await SeedCustomerAsync("Talep Birinci");
        var ikinci = await SeedCustomerAsync("Talep İkinci");
        await SeedRequestAsync(birinci);

        await using var db = NewContext();

        var kendi = await new GetMyShipmentRequestsHandler(db)
            .Handle(new GetMyShipmentRequestsQuery(birinci), default);

        var digeri = await new GetMyShipmentRequestsHandler(db)
            .Handle(new GetMyShipmentRequestsQuery(ikinci), default);

        Assert.Multiple(() =>
        {
            Assert.That(kendi, Has.Count.EqualTo(1));
            Assert.That(kendi[0].StatusLabel, Is.EqualTo("Değerlendiriliyor"));
            Assert.That(digeri, Is.Empty, "başka müşterinin talebi görülebildi");
        });
    }

    [Test]
    public async Task Baskasinin_talebi_iptal_edilemiyor()
    {
        var birinci = await SeedCustomerAsync("İptal Birinci");
        var ikinci = await SeedCustomerAsync("İptal İkinci");
        var requestId = await SeedRequestAsync(birinci);

        await using var db = NewContext();
        var ok = await new CancelShipmentRequestHandler(db, new FixedClock())
            .Handle(new CancelShipmentRequestCommand(requestId, ikinci), default);

        Assert.That(ok, Is.False, "başka müşterinin talebi iptal edilebildi");

        await using var check = NewContext();
        var request = await check.ShipmentRequests.SingleAsync(r => r.Id == requestId);
        Assert.That(request.Status, Is.EqualTo(ShipmentRequestStatus.Pending));
    }

    [Test]
    public async Task Musteri_kendi_talebini_iptal_edebiliyor()
    {
        var customerId = await SeedCustomerAsync("Kendi İptal");
        var requestId = await SeedRequestAsync(customerId);

        await using var db = NewContext();
        var ok = await new CancelShipmentRequestHandler(db, new FixedClock())
            .Handle(new CancelShipmentRequestCommand(requestId, customerId), default);

        await using var check = NewContext();
        var request = await check.ShipmentRequests.SingleAsync(r => r.Id == requestId);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(request.Status, Is.EqualTo(ShipmentRequestStatus.Canceled));
        });
    }

    // ── Konsol tarafı ───────────────────────────────────────────────────────

    [Test]
    public async Task Olmayan_siparise_baglanamiyor()
    {
        // Olmayan bir siparişe bağlanan talep, listede "kabul edildi" görünüp hiçbir
        // yere gitmezdi.
        var customerId = await SeedCustomerAsync("Bağlama Testi");
        var requestId = await SeedRequestAsync(customerId);

        await using var db = NewContext();
        var result = await new LinkShipmentRequestToOrderHandler(db, new FixedClock(), new NoUser())
            .Handle(new LinkShipmentRequestToOrderCommand(requestId, Guid.NewGuid()), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.False);
            Assert.That(result.Error, Does.Contain("Sipariş"));
        });
    }

    [Test]
    public async Task Gercek_siparise_baglaniyor()
    {
        var customerId = await SeedCustomerAsync("Gerçek Bağlama");
        var requestId = await SeedRequestAsync(customerId);

        Guid orderId;
        await using (var seed = NewContext())
        {
            var payload = Payload.Create();
            seed.Payloads.Add(payload);
            await seed.SaveChangesAsync();

            var order = Order.Create(payload.Id, customerId: customerId, customerType: "contact");
            seed.Orders.Add(order);
            await seed.SaveChangesAsync();
            orderId = order.Id;
        }

        await using var db = NewContext();
        var result = await new LinkShipmentRequestToOrderHandler(db, new FixedClock(), new NoUser())
            .Handle(new LinkShipmentRequestToOrderCommand(requestId, orderId), default);

        await using var check = NewContext();
        var request = await check.ShipmentRequests.SingleAsync(r => r.Id == requestId);

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.True, result.Error);
            Assert.That(request.Status, Is.EqualTo(ShipmentRequestStatus.Converted));
            Assert.That(request.OrderId, Is.EqualTo(orderId));
        });
    }

    [Test]
    public async Task Konsol_listesi_suzgece_uyuyor()
    {
        var customerId = await SeedCustomerAsync("Liste Müşterisi");
        var bekleyen = await SeedRequestAsync(customerId);
        var reddedilen = await SeedRequestAsync(customerId);

        await using (var db = NewContext())
        {
            var r = await db.ShipmentRequests.SingleAsync(x => x.Id == reddedilen);
            r.Reject("Kapasitemiz yok.", Now, null);
            await db.SaveChangesAsync();
        }

        await using var check = NewContext();
        var handler = new GetShipmentRequestsHandler(check);

        var bekleyenler = await handler.Handle(
            new GetShipmentRequestsQuery(Status: ShipmentRequestStatus.Pending), default);

        // Süzgeç verilmezse TÜM durumlar dönüyor. Sorguya varsayılan koymak sessiz bir
        // hataydı: ekrandaki "Tümü" seçeneği parametreyi hiç göndermiyor ve sunucu
        // Pending varsayarsa kullanıcı reddedilenleri hiç göremezdi.
        var tumu = await handler.Handle(new GetShipmentRequestsQuery(), default);

        Assert.Multiple(() =>
        {
            Assert.That(bekleyenler.Items.Select(i => i.Id), Does.Contain(bekleyen));
            Assert.That(bekleyenler.Items.Select(i => i.Id), Does.Not.Contain(reddedilen),
                "reddedilmiş talep bekleyenler süzgecinde çıktı");

            Assert.That(tumu.Items.Select(i => i.Id), Does.Contain(bekleyen));
            Assert.That(tumu.Items.Select(i => i.Id), Does.Contain(reddedilen),
                "süzgeçsiz sorgu reddedilmiş talebi göstermedi");

            // Operatör "kim istedi" sorusuna cevap arıyor; GUID ona bir şey söylemiyor.
            Assert.That(bekleyenler.Items.First(i => i.Id == bekleyen).CustomerName,
                Is.EqualTo("Liste Müşterisi"));
        });
    }

    /// <summary>
    /// Sipariş oluşturma ekranı talepten gelindiğinde formu tek talep sorgusuyla dolduruyor.
    /// Listeden arayıp bulmak, sayfa boyutunun dışında kalan talebi "yok" göstermek demekti.
    /// </summary>
    [Test]
    public async Task Tek_talep_kimlikle_geliyor()
    {
        var customerId = await SeedCustomerAsync("Detay Müşterisi");
        var requestId = await SeedRequestAsync(customerId);

        await using var check = NewContext();
        var handler = new GetShipmentRequestHandler(check);

        var bulunan = await handler.Handle(new GetShipmentRequestQuery(requestId), default);
        var olmayan = await handler.Handle(new GetShipmentRequestQuery(Guid.NewGuid()), default);

        Assert.Multiple(() =>
        {
            Assert.That(bulunan, Is.Not.Null);
            Assert.That(bulunan!.Id, Is.EqualTo(requestId));
            Assert.That(bulunan.CustomerId, Is.EqualTo(customerId));
            // Formu dolduran alanlar: müşteri adı, parça sayısı ve ağırlık ekranda
            // hazır koli satırlarına dönüşüyor.
            Assert.That(bulunan.CustomerName, Is.EqualTo("Detay Müşterisi"));
            Assert.That(bulunan.PieceCount, Is.EqualTo(20));
            Assert.That(bulunan.WeightKg, Is.EqualTo(4500));

            Assert.That(olmayan, Is.Null, "olmayan kimlik için kayıt döndü");
        });
    }

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => ShipmentRequestTests.Now;
    }

    private sealed class NoUser : Rota.Application.Common.Services.ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId => null;
        public Guid? CompanyId => null;
    }
}
