using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Cari dekontu — faturaya bağlı olmayan düzeltme.
///
/// <para><b>Bulunan eksik:</b> müşteri bakiyesini tahsilattan başka hiçbir şey
/// düşüremiyordu. İade, ıskonto, şüpheli alacak silme, yuvarlama — hepsi cari hesapta iz
/// bırakması gereken ama belgesi fatura olmayan hareketler. Yolu olmayınca operasyon
/// bunları ya hiç işlemiyor ya da sahte fatura kesiyordu. <c>StatementMovementKind</c>
/// içinde <c>Adjustment</c> değeri ve "Düzeltme" etiketi zaten vardı; onu üreten hiçbir
/// kaynak yoktu.</para>
/// </summary>
[TestFixture]
public sealed class CurrentAccountAdjustmentTests
{
    private static readonly DateOnly Bugun = new(2026, 8, 15);

    private static CurrentAccountAdjustment Adjustment(long amount, string description = "İade") =>
        CurrentAccountAdjustment.Create(
            Guid.CreateVersion7(), PartyKind.Customer, amount, Bugun, description, "610");

    [Test]
    public void Iade_bakiyeyi_dusuruyor()
    {
        var fatura = new StatementMovement(
            new DateOnly(2026, 6, 14), StatementMovementKind.Invoice, "FTR-1",
            "Satış faturası", Debit: 18_000_00, Credit: 0);

        var statement = CurrentAccountStatementBuilder.Build(
            Guid.CreateVersion7(), "Zeynep Kaya", PartyKind.Customer,
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 0,
            [fatura, Adjustment(-5_000_00).ToMovement()]);

        Assert.Multiple(() =>
        {
            Assert.That(statement.ClosingBalance, Is.EqualTo(13_000_00));
            Assert.That(statement.TotalCredit, Is.EqualTo(5_000_00));
        });
    }

    [Test]
    public void Ek_borclandirma_bakiyeyi_yukseltiyor()
    {
        var movement = Adjustment(2_500_00, "Ek borçlandırma").ToMovement();

        Assert.Multiple(() =>
        {
            Assert.That(movement.Debit, Is.EqualTo(2_500_00));
            Assert.That(movement.Credit, Is.Zero);
            Assert.That(movement.Kind, Is.EqualTo(StatementMovementKind.Adjustment));
        });
    }

    [Test]
    public void Aciklama_ekstrede_gorunuyor()
    {
        // Neden düzeltildiği ekstrede yazılı olmalı; müşteri "bu satır ne" diye sorar.
        var movement = Adjustment(-1_000_00, "Hasar bedeli mahsubu").ToMovement();

        Assert.That(movement.Description, Is.EqualTo("Hasar bedeli mahsubu"));
        Assert.That(CurrentAccountStatementBuilder.Label(movement.Kind), Is.EqualTo("Düzeltme"));
    }

    [Test]
    public void Sifir_tutarli_dekont_reddediliyor()
    {
        Assert.Throws<ArgumentException>(() => CurrentAccountAdjustment.Create(
            Guid.CreateVersion7(), PartyKind.Customer, 0, Bugun, "Boş", "610"));
    }

    [Test]
    public void Aciklama_ve_karsi_hesap_zorunlu()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => CurrentAccountAdjustment.Create(
                Guid.CreateVersion7(), PartyKind.Customer, 100_00, Bugun, "  ", "610"));

            Assert.Throws<ArgumentException>(() => CurrentAccountAdjustment.Create(
                Guid.CreateVersion7(), PartyKind.Customer, 100_00, Bugun, "İade", " "));
        });
    }

    [Test]
    public void Yevmiye_baglanabiliyor()
    {
        // Dekont silinirse ters kayıt için yevmiye kimliği gerekiyor.
        var adjustment = Adjustment(-1_000_00);
        var journalId = Guid.CreateVersion7();

        adjustment.AttachJournal(journalId);

        Assert.That(adjustment.JournalId, Is.EqualTo(journalId));
    }
}
