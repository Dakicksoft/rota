using Rota.Domain.Entities;

namespace Rota.Tests.Ledger;

[TestFixture]
public sealed class NegotiableInstrumentTests
{
    private static readonly DateTime Now = new(2026, 8, 10, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 8, 10);

    /// <summary>
    /// Vadesi geçmiş çek daha eski bir tarihte keşide edilmiş olmalı; keşide tarihi
    /// vadeden sonra olamaz.
    /// </summary>
    private static NegotiableInstrument Received(int dueInDays = 30) =>
        NegotiableInstrument.Create(
            InstrumentKind.Cheque, InstrumentDirection.Received, "0012345", 50_000_00,
            Today.AddDays(Math.Min(0, dueInDays) - 1), Today.AddDays(dueInDays),
            "Anadolu Gıda A.Ş.", bankName: "Ziraat Bankası");

    private static NegotiableInstrument Issued(int dueInDays = 30) =>
        NegotiableInstrument.Create(
            InstrumentKind.Cheque, InstrumentDirection.Issued, "0099887", 30_000_00,
            Today, Today.AddDays(dueInDays), "Rota Lojistik", bankName: "Garanti");

    // ── Oluşturma ───────────────────────────────────────────────────────────

    [Test]
    public void Received_Instrument_Starts_In_Portfolio()
    {
        var cheque = Received();

        Assert.Multiple(() =>
        {
            Assert.That(cheque.Status, Is.EqualTo(InstrumentStatus.InPortfolio));
            Assert.That(cheque.IsOpen, Is.True);
            Assert.That(cheque.PublicId, Does.StartWith("chq"));
        });
    }

    [Test]
    public void Issued_Instrument_Starts_As_Issued()
    {
        var cheque = Issued();

        Assert.Multiple(() =>
        {
            Assert.That(cheque.Status, Is.EqualTo(InstrumentStatus.Issued));
            Assert.That(cheque.PublicId, Does.StartWith("ochq"));
        });
    }

    [Test]
    public void Cheque_Requires_A_Bank_But_A_Note_Does_Not()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => NegotiableInstrument.Create(
                InstrumentKind.Cheque, InstrumentDirection.Received, "1", 100_00,
                Today, Today, "Keşideci"));

            Assert.DoesNotThrow(() => NegotiableInstrument.Create(
                InstrumentKind.PromissoryNote, InstrumentDirection.Received, "1", 100_00,
                Today, Today, "Keşideci"));
        });
    }

    [Test]
    public void Due_Date_Before_Issue_Date_Is_Rejected()
    {
        Assert.Throws<ArgumentException>(() => NegotiableInstrument.Create(
            InstrumentKind.PromissoryNote, InstrumentDirection.Received, "1", 100_00,
            Today, Today.AddDays(-1), "Keşideci"));
    }

    [Test]
    public void Zero_Amount_Is_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NegotiableInstrument.Create(
            InstrumentKind.PromissoryNote, InstrumentDirection.Received, "1", 0,
            Today, Today, "Keşideci"));
    }

    // ── Alınan evrakın yolu ─────────────────────────────────────────────────

    [Test]
    public void Portfolio_Cheque_Can_Be_Sent_To_Collection_Then_Collected()
    {
        var cheque = Received();

        Assert.Multiple(() =>
        {
            Assert.That(cheque.SendToCollection("Ziraat", Now), Is.True);
            Assert.That(cheque.Status, Is.EqualTo(InstrumentStatus.AtBankForCollection));
            Assert.That(cheque.CollectionBank, Is.EqualTo("Ziraat"));

            Assert.That(cheque.MarkCollected(Now.AddDays(30)), Is.True);
            Assert.That(cheque.Status, Is.EqualTo(InstrumentStatus.Collected));
            Assert.That(cheque.IsOpen, Is.False);
        });
    }

    [Test]
    public void Portfolio_Cheque_Can_Be_Collected_Without_Going_To_Bank()
    {
        // Elden tahsil edilen çek de vardır; bankaya vermeyi zorunlu kılmak akışı bozar.
        var cheque = Received();

        Assert.That(cheque.MarkCollected(Now), Is.True);
    }

    [Test]
    public void Collected_Cheque_Cannot_Be_Collected_Again()
    {
        var cheque = Received();
        cheque.MarkCollected(Now);

        Assert.Multiple(() =>
        {
            Assert.That(cheque.MarkCollected(Now), Is.False);
            Assert.That(cheque.CanTransitionTo(InstrumentStatus.Endorsed), Is.False);
        });
    }

    [Test]
    public void Bounced_Cheque_Can_Still_Be_Collected_Later()
    {
        // Karşılıksız çekin takibi bırakılmaz; sonradan tahsil edilebilir.
        var cheque = Received();
        cheque.SendToCollection("Ziraat", Now);
        cheque.MarkBounced("Yetersiz bakiye", Now.AddDays(30));

        Assert.Multiple(() =>
        {
            Assert.That(cheque.Status, Is.EqualTo(InstrumentStatus.Bounced));
            Assert.That(cheque.BounceReason, Is.EqualTo("Yetersiz bakiye"));
            Assert.That(cheque.IsOpen, Is.True, "karşılıksız çek hâlâ takipte");

            Assert.That(cheque.MarkCollected(Now.AddDays(45)), Is.True);
            Assert.That(cheque.BounceReason, Is.Null, "tahsil edilince gerekçe geçersiz");
        });
    }

    [Test]
    public void Portfolio_Cheque_Can_Be_Endorsed_To_A_Vendor()
    {
        var cheque = Received();
        var vendorId = Guid.CreateVersion7();

        Assert.Multiple(() =>
        {
            Assert.That(cheque.Endorse(vendorId, Now), Is.True);
            Assert.That(cheque.EndorsedToVendorId, Is.EqualTo(vendorId));
            Assert.That(cheque.IsOpen, Is.False);
        });
    }

    [Test]
    public void Cheque_At_Bank_Cannot_Be_Endorsed()
    {
        // Bankadaki çek elimizde değil; ciro etmek fiziken mümkün değil.
        var cheque = Received();
        cheque.SendToCollection("Ziraat", Now);

        Assert.That(cheque.Endorse(Guid.CreateVersion7(), Now), Is.False);
    }

    [Test]
    public void Endorsed_Cheque_Cannot_Be_Collected()
    {
        var cheque = Received();
        cheque.Endorse(Guid.CreateVersion7(), Now);

        Assert.That(cheque.MarkCollected(Now), Is.False);
    }

    [Test]
    public void Bounce_Requires_A_Reason()
    {
        var cheque = Received();
        cheque.SendToCollection("Ziraat", Now);

        Assert.Throws<ArgumentException>(() => cheque.MarkBounced("  ", Now));
    }

    // ── Verilen evrakın yolu ────────────────────────────────────────────────

    [Test]
    public void Issued_Cheque_Can_Be_Paid()
    {
        var cheque = Issued();

        Assert.Multiple(() =>
        {
            Assert.That(cheque.MarkPaid(Now.AddDays(30)), Is.True);
            Assert.That(cheque.Status, Is.EqualTo(InstrumentStatus.Paid));
            Assert.That(cheque.IsOpen, Is.False);
        });
    }

    [Test]
    public void Issued_Cheque_Cannot_Be_Sent_To_Collection()
    {
        // Kendi çekimizi tahsile veremeyiz; karşı taraf verir.
        Assert.That(Issued().SendToCollection("Garanti", Now), Is.False);
    }

    [Test]
    public void Received_Cheque_Cannot_Be_Marked_Paid()
    {
        Assert.That(Received().MarkPaid(Now), Is.False);
    }

    // ── Vade ────────────────────────────────────────────────────────────────

    [Test]
    public void Open_Instrument_Past_Its_Due_Date_Is_Overdue()
    {
        var cheque = Received(dueInDays: -5);

        Assert.Multiple(() =>
        {
            Assert.That(cheque.IsOverdue(Today), Is.True);
            Assert.That(cheque.DaysToDue(Today), Is.EqualTo(-5));
        });
    }

    [Test]
    public void Collected_Instrument_Is_Never_Overdue()
    {
        var cheque = Received(dueInDays: -30);
        cheque.MarkCollected(Now);

        Assert.That(cheque.IsOverdue(Today), Is.False);
    }

    [Test]
    public void Due_Today_Is_Not_Yet_Overdue()
    {
        Assert.That(Received(dueInDays: 0).IsOverdue(Today), Is.False);
    }

    [Test]
    public void Every_Status_Kind_And_Direction_Has_A_Turkish_Label()
    {
        Assert.Multiple(() =>
        {
            foreach (var status in Enum.GetValues<InstrumentStatus>())
                Assert.That(NegotiableInstrument.Label(status), Is.Not.Empty);

            foreach (var kind in Enum.GetValues<InstrumentKind>())
                Assert.That(NegotiableInstrument.Label(kind), Is.Not.Empty);

            foreach (var direction in Enum.GetValues<InstrumentDirection>())
                Assert.That(NegotiableInstrument.Label(direction), Is.Not.Empty);
        });
    }
}
