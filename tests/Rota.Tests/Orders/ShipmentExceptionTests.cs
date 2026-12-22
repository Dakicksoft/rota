using Rota.Domain.Entities;

namespace Rota.Tests.Orders;

[TestFixture]
public sealed class ShipmentExceptionTests
{
    private static readonly DateTime Now = new(2026, 7, 10, 14, 0, 0, DateTimeKind.Utc);
    private static readonly Guid OrderId = Guid.CreateVersion7();

    private static ShipmentException New(
        ShipmentExceptionType type = ShipmentExceptionType.Damaged, long? claim = null) =>
        ShipmentException.Create(OrderId, type, "3 koli ezilmiş hâlde teslim edildi", Now,
            claimAmount: claim);

    [Test]
    public void New_Exception_Is_Open_With_A_Suggested_Fault()
    {
        var exception = New();

        Assert.Multiple(() =>
        {
            Assert.That(exception.Status, Is.EqualTo(ShipmentExceptionStatus.Open));
            Assert.That(exception.FaultParty, Is.EqualTo(DelayFaultParty.Carrier));
            Assert.That(exception.IsFaultConfirmed, Is.False, "öneri karar sayılmamalı");
            Assert.That(exception.PublicId, Does.StartWith("exc"));
            Assert.That(exception.IsOpen, Is.True);
        });
    }

    [TestCase(ShipmentExceptionType.Damaged, DelayFaultParty.Carrier)]
    [TestCase(ShipmentExceptionType.Lost, DelayFaultParty.Carrier)]
    [TestCase(ShipmentExceptionType.Theft, DelayFaultParty.Carrier)]
    [TestCase(ShipmentExceptionType.MisDelivery, DelayFaultParty.Carrier)]
    [TestCase(ShipmentExceptionType.TemperatureBreach, DelayFaultParty.Carrier)]
    [TestCase(ShipmentExceptionType.AddressNotFound, DelayFaultParty.Shipper)]
    [TestCase(ShipmentExceptionType.DocumentMissing, DelayFaultParty.Shipper)]
    [TestCase(ShipmentExceptionType.Overage, DelayFaultParty.Shipper)]
    [TestCase(ShipmentExceptionType.Refused, DelayFaultParty.Consignee)]
    [TestCase(ShipmentExceptionType.RecipientAbsent, DelayFaultParty.Consignee)]
    [TestCase(ShipmentExceptionType.Shortage, DelayFaultParty.Undetermined)]
    public void Default_Fault_Follows_The_Exception_Type(
        ShipmentExceptionType type, DelayFaultParty expected)
    {
        Assert.That(ShipmentException.DefaultFault(type), Is.EqualTo(expected));
    }

    [Test]
    public void Every_Type_Has_A_Turkish_Label()
    {
        foreach (var type in Enum.GetValues<ShipmentExceptionType>())
            Assert.That(ShipmentException.Label(type), Is.Not.Empty);
    }

    [Test]
    public void Assigning_Fault_Confirms_It_And_Starts_Review()
    {
        var exception = New();
        exception.AssignFault(DelayFaultParty.Shipper);

        Assert.Multiple(() =>
        {
            Assert.That(exception.FaultParty, Is.EqualTo(DelayFaultParty.Shipper));
            Assert.That(exception.IsFaultConfirmed, Is.True);
            Assert.That(exception.Status, Is.EqualTo(ShipmentExceptionStatus.UnderReview));
        });
    }

    [Test]
    public void Assigning_Fault_On_A_Closed_Exception_Does_Not_Reopen_It()
    {
        var exception = New();
        exception.Resolve(Now.AddDays(2), 5_000_00);
        exception.AssignFault(DelayFaultParty.Carrier);

        Assert.That(exception.Status, Is.EqualTo(ShipmentExceptionStatus.Resolved));
    }

    [Test]
    public void Resolving_Records_The_Settled_Amount()
    {
        var exception = New(claim: 12_000_00);
        exception.Resolve(Now.AddDays(3), 9_000_00, "Sigorta 9.000 TL ödedi");

        Assert.Multiple(() =>
        {
            Assert.That(exception.Status, Is.EqualTo(ShipmentExceptionStatus.Resolved));
            Assert.That(exception.SettledAmount, Is.EqualTo(9_000_00));
            Assert.That(exception.UnrecoveredAmount, Is.EqualTo(3_000_00), "alınamayan kısım zarardır");
            Assert.That(exception.ResolvedAt, Is.EqualTo(Now.AddDays(3)));
            Assert.That(exception.IsOpen, Is.False);
        });
    }

    [Test]
    public void Fully_Recovered_Claim_Leaves_No_Loss()
    {
        var exception = New(claim: 12_000_00);
        exception.Resolve(Now, 12_000_00);

        Assert.That(exception.UnrecoveredAmount, Is.Zero);
    }

    [Test]
    public void Settling_Above_The_Claim_Does_Not_Produce_Negative_Loss()
    {
        var exception = New(claim: 5_000_00);
        exception.Resolve(Now, 6_000_00);

        Assert.That(exception.UnrecoveredAmount, Is.Zero);
    }

    [Test]
    public void Open_Exception_Reports_No_Loss_Yet()
    {
        // Henüz kapanmamış talep zarar sayılamaz; müzakere sürüyor.
        var exception = New(claim: 8_000_00);

        Assert.That(exception.UnrecoveredAmount, Is.Zero);
    }

    [Test]
    public void Rejecting_Zeroes_The_Settlement_And_Keeps_The_Reason()
    {
        var exception = New(claim: 8_000_00);
        exception.Reject(Now.AddDays(1), "Hasar teslim öncesinde oluşmuş");

        Assert.Multiple(() =>
        {
            Assert.That(exception.Status, Is.EqualTo(ShipmentExceptionStatus.Rejected));
            Assert.That(exception.SettledAmount, Is.Zero);
            Assert.That(exception.ResolutionNote, Is.EqualTo("Hasar teslim öncesinde oluşmuş"));
            Assert.That(exception.UnrecoveredAmount, Is.Zero, "reddedilen talep zarar tablosuna girmemeli");
        });
    }

    [Test]
    public void Reject_Requires_A_Reason()
    {
        Assert.Throws<ArgumentException>(() => New().Reject(Now, "  "));
    }

    [Test]
    public void Edi_Reason_Code_Is_Normalised()
    {
        var exception = ShipmentException.Create(
            OrderId, ShipmentExceptionType.Shortage, "Sayım tutmadı", Now, ediReasonCode: " a1 ");

        Assert.That(exception.EdiReasonCode, Is.EqualTo("A1"));
    }

    [Test]
    public void Claim_Can_Be_Updated_After_Reporting()
    {
        // Saha kaydı açar, tutar sonradan eksper raporuyla netleşir.
        var exception = New();
        var fileId = Guid.CreateVersion7();
        exception.UpdateClaim(15_000_00, fileId, "d2");

        Assert.Multiple(() =>
        {
            Assert.That(exception.ClaimAmount, Is.EqualTo(15_000_00));
            Assert.That(exception.EvidenceFileId, Is.EqualTo(fileId));
            Assert.That(exception.EdiReasonCode, Is.EqualTo("D2"));
        });
    }

    [Test]
    public void Empty_Description_Is_Rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            ShipmentException.Create(OrderId, ShipmentExceptionType.Damaged, "   ", Now));
    }

    [Test]
    public void Negative_Amounts_Are_Rejected()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                ShipmentException.Create(OrderId, ShipmentExceptionType.Damaged, "x", Now, claimAmount: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                ShipmentException.Create(OrderId, ShipmentExceptionType.Shortage, "x", Now, affectedQuantity: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => New().Resolve(Now, -1));
        });
    }

    [Test]
    public void Under_Review_Is_Still_Open_Work()
    {
        var exception = New();
        exception.StartReview();

        Assert.Multiple(() =>
        {
            Assert.That(exception.Status, Is.EqualTo(ShipmentExceptionStatus.UnderReview));
            Assert.That(exception.IsOpen, Is.True);
        });
    }
}
