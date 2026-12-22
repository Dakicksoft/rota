using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Cari devri — başka programdan taşınan açılış bakiyesi.
///
/// <para><b>Bulunan eksik:</b> ekstre açılış bakiyesini yalnızca sistemdeki hareketlerden
/// hesaplıyordu. Rota'ya geçen şirketin eski borç ve alacakları burada olmadığı için her
/// cari sıfırdan başlıyor, müşteriye "borcunuz yok" diyen bir ekstre çıkıyordu.</para>
///
/// <para>Devir bir hareket olarak akıyor: yürüyen bakiye, dönem süzgeci ve açılış hesabı
/// böylece ayrı bir kural yazmadan çalışıyor.</para>
/// </summary>
[TestFixture]
public sealed class CurrentAccountOpeningTests
{
    private static readonly DateOnly Devir = new(2026, 1, 1);

    private static StatementMovement Invoice(int month, int day, long amount) =>
        new(new DateOnly(2026, month, day), StatementMovementKind.Invoice, "FTR-1",
            "Satış faturası", Debit: amount, Credit: 0);

    [Test]
    public void Borclu_devir_bakiyeyi_yukseltiyor()
    {
        var opening = CurrentAccountOpening.Create(
            Guid.CreateVersion7(), PartyKind.Customer, 50_000_00, Devir);

        var statement = CurrentAccountStatementBuilder.Build(
            Guid.CreateVersion7(), "Zeynep Kaya", PartyKind.Customer,
            Devir, new DateOnly(2026, 12, 31), 0,
            [opening.ToMovement(), Invoice(6, 14, 18_000_00)]);

        Assert.Multiple(() =>
        {
            Assert.That(statement.ClosingBalance, Is.EqualTo(68_000_00));
            Assert.That(statement.Lines.First().Description, Is.EqualTo("Devir"));
            Assert.That(statement.Lines.First().Debit, Is.EqualTo(50_000_00));
        });
    }

    [Test]
    public void Alacakli_devir_eksi_yaziliyor()
    {
        // Negatif tutar alacak bakiye: biz o tarafa borçluyuz. İşareti taraf tipine göre
        // çevirmek ekstreyi defterle uyumsuz hâle getirirdi.
        var opening = CurrentAccountOpening.Create(
            Guid.CreateVersion7(), PartyKind.Vendor, -30_000_00, Devir);

        var movement = opening.ToMovement();

        Assert.Multiple(() =>
        {
            Assert.That(movement.Debit, Is.Zero);
            Assert.That(movement.Credit, Is.EqualTo(30_000_00));
            Assert.That(movement.Kind, Is.EqualTo(StatementMovementKind.Opening));
        });
    }

    [Test]
    public void Devir_donem_disindaysa_acilis_bakiyesine_giriyor()
    {
        // Dönem 2026 Haziran'dan başlıyorsa Ocak'taki devir satır olarak görünmez ama
        // açılış bakiyesine girer; yoksa bakiye yanlış yerden başlardı.
        var opening = CurrentAccountOpening.Create(
            Guid.CreateVersion7(), PartyKind.Customer, 50_000_00, Devir);

        var movements = new[] { opening.ToMovement(), Invoice(7, 1, 10_000_00) };
        var from = new DateOnly(2026, 6, 1);

        var acilis = CurrentAccountStatementBuilder.OpeningBalanceFrom(movements, from);

        var statement = CurrentAccountStatementBuilder.Build(
            Guid.CreateVersion7(), "X", PartyKind.Customer, from, new DateOnly(2026, 12, 31),
            acilis, movements);

        Assert.Multiple(() =>
        {
            Assert.That(acilis, Is.EqualTo(50_000_00));
            Assert.That(statement.Lines, Has.Count.EqualTo(1), "devir satırı dönem dışında");
            Assert.That(statement.ClosingBalance, Is.EqualTo(60_000_00));
        });
    }

    [Test]
    public void Devir_guncellenebiliyor()
    {
        // Yanlış girilen açılış düzeltilebilmeli; ikinci bir devir eklemek bakiyeyi
        // sessizce ikiye katlardı.
        var opening = CurrentAccountOpening.Create(
            Guid.CreateVersion7(), PartyKind.Customer, 50_000_00, Devir);

        opening.Update(35_000_00, new DateOnly(2026, 2, 1), "Eski programdan düzeltildi");

        Assert.Multiple(() =>
        {
            Assert.That(opening.Amount, Is.EqualTo(35_000_00));
            Assert.That(opening.AsOf, Is.EqualTo(new DateOnly(2026, 2, 1)));
            Assert.That(opening.Notes, Is.EqualTo("Eski programdan düzeltildi"));
        });
    }

    [Test]
    public void Devir_etiketi_turkce()
    {
        Assert.That(CurrentAccountStatementBuilder.Label(StatementMovementKind.Opening),
            Is.EqualTo("Devir"));
    }
}
