using Rota.Domain.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Cari bakiyede para birimi.
///
/// <para><b>Bulunan hata:</b> ekstre belgelerin tutarlarını çevirmeden topluyordu. Gerçek
/// veride Zeynep Kaya'nın üç faturası vardı — 18.000 TL, <b>12.500 USD</b> ve 32.000 TL —
/// ve ekran bunları "62.500,00 ₺ borç" diye topluyordu. Dolar faturası lira sayıldığı için
/// müşterinin borcu gerçeğin çok altında görünüyordu; üstelik kesin bir rakam gibi.</para>
///
/// <para>Cari bakiye tek bir toplamdır, dolayısıyla hareketler yerel para birimine
/// çevrilerek girmeli. Belgenin kendi tutarı ayrıca taşınıyor: müşteri ekstrede kendi
/// faturasını tanıyamazsa mutabakat tartışmaya döner.</para>
/// </summary>
[TestFixture]
public sealed class CurrentAccountCurrencyTests
{
    private static readonly DateOnly From = new(2026, 1, 1);
    private static readonly DateOnly To = new(2026, 12, 31);

    private static StatementMovement Invoice(
        int month, int day, string no, long amount, string currency = "TRY", decimal rate = 1m) =>
        new(new DateOnly(2026, month, day), StatementMovementKind.Invoice, no, "Satış faturası",
            Debit: CurrencyConversion.ToBase(amount, rate), Credit: 0,
            OriginalCurrency: currency, OriginalAmount: amount, Rate: rate);

    [Test]
    public void Dolar_faturasi_lira_sayilmiyor()
    {
        // Ekrandaki gerçek veri: iki TL faturası + bir dolar faturası, kur 34,20.
        const decimal kur = 34.20m;

        var statement = CurrentAccountStatementBuilder.Build(
            Guid.CreateVersion7(), "Zeynep Kaya", PartyKind.Customer, From, To, 0,
            [
                Invoice(6, 14, "FTR-2026-0041", 18_000_00),
                Invoice(7, 27, "FTR-2026-0061", 12_500_00, "USD", kur),
                Invoice(7, 29, "FTR-2026-0052", 32_000_00),
            ]);

        // 18.000 + (12.500 × 34,20 = 427.500) + 32.000 = 477.500 TL
        Assert.Multiple(() =>
        {
            Assert.That(statement.ClosingBalance, Is.EqualTo(477_500_00));
            Assert.That(statement.ClosingBalance, Is.Not.EqualTo(62_500_00),
                "çevrilmeden toplanan eski hatalı değer");
            Assert.That(statement.BalanceLabel, Is.EqualTo("Borç"));
        });
    }

    [Test]
    public void Ozgun_tutar_ve_kur_ekstrede_taşınıyor()
    {
        var statement = CurrentAccountStatementBuilder.Build(
            Guid.CreateVersion7(), "Zeynep Kaya", PartyKind.Customer, From, To, 0,
            [Invoice(7, 27, "FTR-2026-0061", 12_500_00, "USD", 34.20m)]);

        var line = statement.Lines.Single();

        Assert.Multiple(() =>
        {
            Assert.That(line.Movement.IsForeignCurrency, Is.True);
            Assert.That(line.Movement.OriginalAmount, Is.EqualTo(12_500_00));
            Assert.That(line.Movement.OriginalCurrency, Is.EqualTo("USD"));
            Assert.That(line.Debit, Is.EqualTo(427_500_00), "ekstredeki tutar yerel");
        });
    }

    [Test]
    public void Yerel_para_belgesi_yabanci_sayilmiyor()
    {
        var line = CurrentAccountStatementBuilder.Build(
            Guid.CreateVersion7(), "X", PartyKind.Customer, From, To, 0,
            [Invoice(6, 14, "FTR-1", 18_000_00)]).Lines.Single();

        Assert.That(line.Movement.IsForeignCurrency, Is.False);
        Assert.That(line.Debit, Is.EqualTo(18_000_00), "kur 1 olduğunda tutar değişmemeli");
    }

    [Test]
    public void Tahsilat_da_ceviriliyor()
    {
        // Dolar faturası dolar tahsilatla kapanmalı; ikisi de aynı kurdan çevrilirse
        // bakiye sıfırlanır. Biri çevrilip diğeri çevrilmeseydi kapanmış fatura açık
        // kalırdı.
        const decimal kur = 34.20m;

        var statement = CurrentAccountStatementBuilder.Build(
            Guid.CreateVersion7(), "X", PartyKind.Customer, From, To, 0,
            [
                Invoice(7, 27, "FTR-1", 12_500_00, "USD", kur),
                new(new DateOnly(2026, 8, 1), StatementMovementKind.InvoicePayment, "FTR-1",
                    "Tahsilat", Debit: 0, Credit: CurrencyConversion.ToBase(12_500_00, kur),
                    OriginalCurrency: "USD", OriginalAmount: 12_500_00, Rate: kur),
            ]);

        Assert.That(statement.ClosingBalance, Is.Zero);
        Assert.That(statement.BalanceLabel, Is.EqualTo("Kapalı"));
    }

    [Test]
    public void Acilis_bakiyesi_de_cevrilmis_tutarlardan_geliyor()
    {
        var movements = new[]
        {
            Invoice(1, 15, "ESKI-1", 1_000_00, "USD", 30m),   // dönem öncesi
            Invoice(6, 14, "FTR-1", 5_000_00),
        };

        var opening = CurrentAccountStatementBuilder.OpeningBalanceFrom(
            movements, new DateOnly(2026, 3, 1));

        Assert.That(opening, Is.EqualTo(30_000_00), "1.000 USD × 30");
    }
}
