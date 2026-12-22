using Rota.Domain.Entities;

namespace Rota.Tests.Ledger;

/// <summary>
/// Taşıyıcı hakedişinin yaşam döngüsü. Tutarlar muhasebeye yazıldığı için onay eşiği,
/// kesinti işareti ve fazla ödeme koruması sabitleniyor.
/// </summary>
[TestFixture]
public sealed class CarrierSettlementTests
{
    private static readonly DateOnly Start = new(2026, 7, 1);
    private static readonly DateOnly End = new(2026, 7, 31);
    private static readonly DateTime Now = new(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc);

    private static CarrierSettlement NewSettlement()
    {
        var settlement = CarrierSettlement.Create(
            CarrierSettlement.BuildNumber(2026, 1), Guid.CreateVersion7(), Start, End,
            DateOnly.FromDateTime(Now));

        settlement.Recalculate(subtotal: 100_000_00, deductionTotal: 0);
        return settlement;
    }

    // ── Numara ve dönem ─────────────────────────────────────────────────────────

    [Test]
    public void Number_follows_the_expected_format()
    {
        Assert.That(CarrierSettlement.BuildNumber(2026, 42), Is.EqualTo("HAK2026000042"));
    }

    [Test]
    public void Period_end_cannot_precede_start()
    {
        Assert.Throws<ArgumentException>(() => CarrierSettlement.Create(
            "HAK2026000001", Guid.CreateVersion7(), End, Start, DateOnly.FromDateTime(Now)));
    }

    // ── Tutar hesabı ────────────────────────────────────────────────────────────

    [Test]
    public void Deductions_reduce_the_payable_total()
    {
        var settlement = NewSettlement();
        settlement.Recalculate(subtotal: 100_000_00, deductionTotal: 15_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(settlement.Subtotal, Is.EqualTo(100_000_00));
            Assert.That(settlement.DeductionTotal, Is.EqualTo(15_000_00));
            Assert.That(settlement.Total, Is.EqualTo(85_000_00));
        });
    }

    [Test]
    public void Deductions_exceeding_the_total_floor_at_zero()
    {
        var settlement = NewSettlement();
        settlement.Recalculate(subtotal: 10_000_00, deductionTotal: 25_000_00);

        // Taşıyıcıya negatif ödeme yapılmaz; kalan bakiye sonraki döneme devreder.
        Assert.That(settlement.Total, Is.Zero);
    }

    [Test]
    public void Deduction_lines_are_stored_positive()
    {
        var line = CarrierSettlementLine.Create(
            Guid.CreateVersion7(), 1, SettlementLineType.Deduction, "Hasar kesintisi", 5_000_00);

        // Negatif tutar taşımak raporlamada işaret hatası üretir; yön Type'tan okunur.
        Assert.Multiple(() =>
        {
            Assert.That(line.Amount, Is.EqualTo(5_000_00));
            Assert.That(line.IsDeduction, Is.True);
        });
    }

    [Test]
    public void Negative_line_amount_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => CarrierSettlementLine.Create(
            Guid.CreateVersion7(), 1, SettlementLineType.Deduction, "Hatalı", -100));
    }

    [Test]
    public void Advance_offset_counts_as_a_deduction()
    {
        var line = CarrierSettlementLine.Create(
            Guid.CreateVersion7(), 1, SettlementLineType.AdvanceOffset, "Avans mahsubu", 20_000_00);

        Assert.That(line.IsDeduction, Is.True);
    }

    // ── Onay ────────────────────────────────────────────────────────────────────

    [Test]
    public void Draft_is_editable_but_approved_is_not()
    {
        var settlement = NewSettlement();
        Assert.That(settlement.IsEditable, Is.True);

        settlement.Approve(Now);

        Assert.Multiple(() =>
        {
            Assert.That(settlement.IsEditable, Is.False);
            // Tahakkuk etmiş gideri sessizce değiştirmek mizanı bozar.
            Assert.That(() => settlement.Recalculate(50_000_00, 0), Throws.InvalidOperationException);
            Assert.That(() => settlement.SetDueDate(End), Throws.InvalidOperationException);
        });
    }

    [Test]
    public void Zero_total_cannot_be_approved()
    {
        var settlement = NewSettlement();
        settlement.Recalculate(0, 0);

        Assert.Throws<InvalidOperationException>(() => settlement.Approve(Now));
    }

    [Test]
    public void Approving_twice_is_rejected()
    {
        var settlement = NewSettlement();
        settlement.Approve(Now);

        Assert.Throws<InvalidOperationException>(() => settlement.Approve(Now));
    }

    // ── Ödeme ───────────────────────────────────────────────────────────────────

    [Test]
    public void Payment_requires_approval_first()
    {
        var settlement = NewSettlement();

        // Taslak hakedişe ödeme yapmak, tahakkuk etmemiş bir borcu kapatmak olurdu.
        Assert.Throws<InvalidOperationException>(() => settlement.RecordPayment(10_000_00, Now));
    }

    [Test]
    public void Partial_payment_moves_to_partially_paid()
    {
        var settlement = NewSettlement();
        settlement.Approve(Now);
        settlement.RecordPayment(40_000_00, Now, "EFT-1");

        Assert.Multiple(() =>
        {
            Assert.That(settlement.Status, Is.EqualTo(SettlementStatus.PartiallyPaid));
            Assert.That(settlement.AmountPaid, Is.EqualTo(40_000_00));
            Assert.That(settlement.OutstandingAmount, Is.EqualTo(60_000_00));
            Assert.That(settlement.PaidAt, Is.Null, "tamamı ödenmeden kapanış damgası vurulmaz");
        });
    }

    [Test]
    public void Full_payment_closes_the_settlement()
    {
        var settlement = NewSettlement();
        settlement.Approve(Now);
        settlement.RecordPayment(60_000_00, Now);
        settlement.RecordPayment(40_000_00, Now.AddDays(5));

        Assert.Multiple(() =>
        {
            Assert.That(settlement.Status, Is.EqualTo(SettlementStatus.Paid));
            Assert.That(settlement.OutstandingAmount, Is.Zero);
            Assert.That(settlement.PaidAt, Is.EqualTo(Now.AddDays(5)));
        });
    }

    [Test]
    public void Overpayment_is_rejected()
    {
        var settlement = NewSettlement();
        settlement.Approve(Now);
        settlement.RecordPayment(90_000_00, Now);

        // Borçtan fazlasını ödemek cari hesabı bozar ve muhasebede alacak bakiye üretir.
        Assert.Throws<InvalidOperationException>(() => settlement.RecordPayment(20_000_00, Now));
    }

    [Test]
    public void Non_positive_payment_is_rejected()
    {
        var settlement = NewSettlement();
        settlement.Approve(Now);

        Assert.Throws<ArgumentException>(() => settlement.RecordPayment(0, Now));
    }

    // ── İptal ───────────────────────────────────────────────────────────────────

    [Test]
    public void Paid_settlement_cannot_be_cancelled()
    {
        var settlement = NewSettlement();
        settlement.Approve(Now);
        settlement.RecordPayment(10_000_00, Now);

        // Para çıkmışsa belge iptal edilemez; iade ayrı bir işlemdir.
        Assert.Throws<InvalidOperationException>(settlement.Cancel);
    }

    [Test]
    public void Unpaid_settlement_can_be_cancelled()
    {
        var settlement = NewSettlement();
        settlement.Approve(Now);
        settlement.Cancel();

        Assert.That(settlement.Status, Is.EqualTo(SettlementStatus.Cancelled));
    }
}
