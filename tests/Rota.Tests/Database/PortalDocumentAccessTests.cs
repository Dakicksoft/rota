using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Portal;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Tests.Database;

/// <summary>
/// Portalda belge erişimi: faturalar ve teslim kanıtları.
///
/// <para><b>Neden ayrı ve titiz:</b> belgeler sevkiyattan daha hassas. Fatura tutarı,
/// bakiye ve teslim kanıtındaki imza/fotoğraf, yanlış kişiye gösterildiğinde geri
/// alınamaz. Sahiplik zinciri (müşteri → sipariş → kanıt → dosya) her halkasıyla
/// sınanıyor; tek bir halkanın atlanması yeterli olurdu.</para>
/// </summary>
[TestFixture]
public sealed class PortalDocumentAccessTests : DatabaseTestBase
{
    private async Task<Guid> SeedCustomerAsync(string name)
    {
        await using var db = NewContext();
        var contact = Contact.Create(name);
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();
        return contact.Id;
    }

    private async Task<Guid> SeedInvoiceAsync(Guid customerId, InvoiceStatus status, DateOnly? due = null)
    {
        await using var db = NewContext();

        var invoice = LedgerInvoice.Create(
            number: $"FT-{Guid.NewGuid():N}"[..12],
            issueDate: new DateOnly(2026, 8, 1),
            customerId: customerId,
            customerType: "contact",
            dueDate: due);

        db.LedgerInvoices.Add(invoice);
        await db.SaveChangesAsync();

        // Kalem eklenmeden tutar sıfır kalıyor ve sıfır bakiyeli fatura gecikmiş
        // sayılmıyor — doğru davranış, ama vade testinin gerçek bir borç görmesi gerek.
        var item = LedgerInvoiceItem.Create(invoice.Id, "Taşıma hizmeti", unitPrice: 100_000);
        db.LedgerInvoiceItems.Add(item);
        invoice.Recalculate([item]);

        if (status != InvoiceStatus.Draft)
            invoice.MarkSent(new DateTime(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc));

        await db.SaveChangesAsync();
        return invoice.Id;
    }

    [Test]
    public async Task Musteri_kendi_faturalarini_goruyor()
    {
        var customerId = await SeedCustomerAsync("Fatura Müşterisi");
        await SeedInvoiceAsync(customerId, InvoiceStatus.Sent);

        await using var db = NewContext();
        var result = await new GetPortalInvoicesHandler(db, new FixedClock())
            .Handle(new GetPortalInvoicesQuery(customerId), default);

        Assert.Multiple(() =>
        {
            Assert.That(result, Has.Count.EqualTo(1));
            Assert.That(result[0].StatusLabel, Is.Not.Empty, "durum Türkçe karşılığıyla dönmeli");
        });
    }

    [Test]
    public async Task Baskasinin_faturasi_gorunmuyor()
    {
        var birinci = await SeedCustomerAsync("Birinci");
        var ikinci = await SeedCustomerAsync("İkinci");
        await SeedInvoiceAsync(birinci, InvoiceStatus.Sent);

        await using var db = NewContext();
        var result = await new GetPortalInvoicesHandler(db, new FixedClock())
            .Handle(new GetPortalInvoicesQuery(ikinci), default);

        Assert.That(result, Is.Empty, "başka müşterinin faturası görülebildi");
    }

    [Test]
    public async Task Taslak_fatura_gosterilmiyor()
    {
        // Henüz kesinleşmemiş, tutarı değişebilecek bir belgeyi göstermek sonradan
        // değişince güven sorunu yaratır.
        var customerId = await SeedCustomerAsync("Taslak Müşterisi");
        await SeedInvoiceAsync(customerId, InvoiceStatus.Draft);

        await using var db = NewContext();
        var result = await new GetPortalInvoicesHandler(db, new FixedClock())
            .Handle(new GetPortalInvoicesQuery(customerId), default);

        Assert.That(result, Is.Empty, "taslak fatura müşteriye gösterildi");
    }

    [Test]
    public async Task Vadesi_gecen_fatura_isaretleniyor()
    {
        // Müşterinin en çok baktığı bilgi bu ve sunucuda hesaplanıyor: istemcide
        // hesaplamak, tarayıcının saatine güvenmek demekti.
        var customerId = await SeedCustomerAsync("Vade Müşterisi");
        await SeedInvoiceAsync(customerId, InvoiceStatus.Sent, due: new DateOnly(2026, 1, 1));

        await using var db = NewContext();
        var result = await new GetPortalInvoicesHandler(db, new FixedClock())
            .Handle(new GetPortalInvoicesQuery(customerId), default);

        Assert.That(result[0].Overdue, Is.True, "vadesi geçmiş fatura işaretlenmedi");
    }

    [Test]
    public async Task Baskasinin_faturasinin_pdf_i_alinamiyor()
    {
        var birinci = await SeedCustomerAsync("PDF Birinci");
        var ikinci = await SeedCustomerAsync("PDF İkinci");
        var invoiceId = await SeedInvoiceAsync(birinci, InvoiceStatus.Sent);

        await using var db = NewContext();
        var pdf = await new GetPortalInvoicePdfHandler(db, new FakePdf(), new FixedUser(CompanyId))
            .Handle(new GetPortalInvoicePdfQuery(invoiceId, ikinci), default);

        Assert.That(pdf, Is.Null, "başka müşterinin faturası PDF olarak indirilebildi");
    }

    [Test]
    public async Task Baskasinin_sevkiyatinin_kanitlari_gorunmuyor()
    {
        var birinci = await SeedCustomerAsync("Kanıt Birinci");
        var ikinci = await SeedCustomerAsync("Kanıt İkinci");

        Guid orderId;
        await using (var db = NewContext())
        {
            var payload = Payload.Create();
            db.Payloads.Add(payload);
            await db.SaveChangesAsync();

            var order = Order.Create(payload.Id, customerId: birinci, customerType: "contact");
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        }

        await using var check = NewContext();
        var proofs = await new GetPortalProofsHandler(check)
            .Handle(new GetPortalProofsQuery(orderId, ikinci), default);

        Assert.That(proofs, Is.Empty, "başka müşterinin teslim kanıtları görülebildi");
    }

    [Test]
    public async Task Baskasinin_sevkiyatinin_kanit_belgesi_alinamiyor()
    {
        var birinci = await SeedCustomerAsync("Belge Birinci");
        var ikinci = await SeedCustomerAsync("Belge İkinci");

        Guid orderId;
        await using (var db = NewContext())
        {
            var payload = Payload.Create();
            db.Payloads.Add(payload);
            await db.SaveChangesAsync();

            var order = Order.Create(payload.Id, customerId: birinci, customerType: "contact");
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        }

        await using var check = NewContext();

        // Sender bilerek null: sahiplik tutmadığında belge paketine <b>hiç</b> gidilmemeli.
        // Gidilseydi bu test NullReferenceException ile düşer, sessizce geçmezdi.
        var pack = await new GetPortalProofPackHandler(check, null!)
            .Handle(new GetPortalProofPackQuery(orderId, ikinci), default);

        Assert.That(pack, Is.Null, "başka müşterinin teslim kanıtı belgesi alınabildi");
    }

    private sealed class FixedClock : Rota.Application.Common.Interfaces.IDateTime
    {
        // Vade testindeki 2026-01-01 bu tarihe göre geçmişte kalıyor.
        public DateTime Now => new(2026, 8, 11, 12, 0, 0, DateTimeKind.Utc);
    }

    private sealed class FixedUser(Guid companyId) : Rota.Application.Common.Services.ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId => null;
        public Guid? CompanyId { get; } = companyId;
    }

    /// <summary>PDF üretimi burada sınanmıyor; sınanan şey erişim kontrolü.</summary>
    private sealed class FakePdf : Rota.Application.Common.Interfaces.IDocumentPdfService
    {
        public byte[] RenderPayslip(PayslipDocument document) => [];
        public byte[] RenderContract(ContractDocument document) => [];
        public byte[] RenderReconciliationLetter(ReconciliationLetter letter) => [];
        public byte[] RenderLoadPlan(LoadPlanDocument document) => [];
        public byte[] RenderInvoice(InvoiceDocument document) => [1];
        public byte[] RenderProofOfDelivery(ProofOfDeliveryDocument document) => [];
    }
}
