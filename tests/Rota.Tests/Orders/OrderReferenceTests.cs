using Microsoft.EntityFrameworkCore;
using Rota.Domain.Entities;

namespace Rota.Tests.Orders;

[TestFixture]
public sealed class OrderReferenceNormalizationTests
{
    [TestCase("SIP-12345", "SIP12345")]
    [TestCase("sip 12345", "SIP12345")]
    [TestCase("Sip/12345", "SIP12345")]
    [TestCase("  sip_12345  ", "SIP12345")]
    [TestCase("PO#4471", "PO4471")]
    [TestCase("MSKU 123456-7", "MSKU1234567")]
    public void Punctuation_And_Case_Do_Not_Change_The_Search_Key(string input, string expected)
    {
        // Müşteri "SIP-12345" yazdığı numarayı telefonda "sip 12345" diye söyler.
        Assert.That(OrderReference.Normalize(input), Is.EqualTo(expected));
    }

    [Test]
    public void Turkish_Letters_Normalise_Consistently()
    {
        // Noktalı/noktasız i ayrımı .NET'in varsayılan büyütmesinde şaşırtır.
        Assert.That(OrderReference.Normalize("işmerkezi-1"), Is.EqualTo(OrderReference.Normalize("İŞMERKEZİ 1")));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("---")]
    public void Value_Without_Letters_Or_Digits_Yields_An_Empty_Key(string? input)
    {
        Assert.That(OrderReference.Normalize(input), Is.Empty);
    }

    [Test]
    public void Reference_Keeps_The_Typed_Form_And_Stores_A_Search_Key()
    {
        var reference = OrderReference.Create(
            Guid.CreateVersion7(), OrderReferenceType.CustomerOrder, " SIP-12345 ", "Migros EDI");

        Assert.Multiple(() =>
        {
            Assert.That(reference.Value, Is.EqualTo("SIP-12345"), "ekranda girildiği gibi görünmeli");
            Assert.That(reference.NormalizedValue, Is.EqualTo("SIP12345"));
            Assert.That(reference.Source, Is.EqualTo("Migros EDI"));
        });
    }

    [Test]
    public void Reference_Must_Contain_Something_Searchable()
    {
        Assert.Throws<ArgumentException>(() =>
            OrderReference.Create(Guid.CreateVersion7(), OrderReferenceType.Edi, "--/--"));
    }

    [Test]
    public void Empty_Value_Is_Rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            OrderReference.Create(Guid.CreateVersion7(), OrderReferenceType.Edi, "  "));
    }

    [Test]
    public void Every_Type_Has_A_Turkish_Label()
    {
        foreach (var type in Enum.GetValues<OrderReferenceType>())
            Assert.That(OrderReference.Label(type), Is.Not.Empty);
    }
}

/// <summary>
/// Aramanın veritabanı tarafı: bir siparişin birden çok referansı olabilir, aynı numara
/// birden çok siparişte görünebilir (parçalı sevkiyat).
/// </summary>
[TestFixture]
public sealed class OrderReferenceLookupTests
{
    private static readonly Guid CompanyId = Guid.CreateVersion7();

    private TestApplicationDbContext _db = null!;

    [SetUp]
    public void SetUp() => _db = TestApplicationDbContext.CreateInMemory();

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<Order> AddOrderAsync(string? internalId = null)
    {
        var order = Order.Create(Guid.CreateVersion7(), internalId: internalId);
        order.CompanyId = CompanyId;
        _db.Orders.Add(order);
        await _db.SaveChangesAsync();
        return order;
    }

    private async Task AddReferenceAsync(Order order, OrderReferenceType type, string value)
    {
        var reference = OrderReference.Create(order.Id, type, value);
        reference.CompanyId = CompanyId;
        _db.OrderReferences.Add(reference);
        await _db.SaveChangesAsync();
    }

    private async Task<List<Guid>> FindAsync(string search)
    {
        var normalized = OrderReference.Normalize(search);

        return await _db.OrderReferences.AsNoTracking()
            .Where(r => r.NormalizedValue.Contains(normalized))
            .Select(r => r.OrderId)
            .Distinct()
            .ToListAsync();
    }

    [Test]
    public async Task Customer_Number_Finds_The_Order_However_It_Is_Typed()
    {
        var order = await AddOrderAsync();
        await AddReferenceAsync(order, OrderReferenceType.CustomerOrder, "SIP-12345");

        foreach (var typed in new[] { "SIP-12345", "sip 12345", "SIP12345", "12345" })
            Assert.That(await FindAsync(typed), Does.Contain(order.Id), $"'{typed}' bulunamadı");
    }

    [Test]
    public async Task One_Order_Can_Carry_Several_Reference_Types()
    {
        var order = await AddOrderAsync();
        await AddReferenceAsync(order, OrderReferenceType.CustomerOrder, "SIP-1");
        await AddReferenceAsync(order, OrderReferenceType.PurchaseOrder, "PO-9988");
        await AddReferenceAsync(order, OrderReferenceType.Container, "MSKU 123456-7");

        var references = await _db.OrderReferences.Where(r => r.OrderId == order.Id).ToListAsync();
        var byPurchaseOrder = await FindAsync("PO 9988");
        var byContainer = await FindAsync("msku1234567");

        Assert.Multiple(() =>
        {
            Assert.That(references, Has.Count.EqualTo(3));
            Assert.That(byPurchaseOrder, Does.Contain(order.Id));
            Assert.That(byContainer, Does.Contain(order.Id));
        });
    }

    [Test]
    public async Task The_Same_Purchase_Order_Can_Span_Several_Shipments()
    {
        // Parçalı sevkiyatta aynı PO numarası birden çok siparişte görünür; benzersiz
        // kısıt koymak bu gerçeği bozardı.
        var first = await AddOrderAsync();
        var second = await AddOrderAsync();

        await AddReferenceAsync(first, OrderReferenceType.PurchaseOrder, "PO-777");
        await AddReferenceAsync(second, OrderReferenceType.PurchaseOrder, "PO-777");

        Assert.That(await FindAsync("PO777"), Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Unknown_Number_Finds_Nothing()
    {
        var order = await AddOrderAsync();
        await AddReferenceAsync(order, OrderReferenceType.CustomerOrder, "SIP-1");

        Assert.That(await FindAsync("ZZZ-999"), Is.Empty);
    }
}
