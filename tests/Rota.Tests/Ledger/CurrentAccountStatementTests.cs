using Rota.Domain.Ledger;

namespace Rota.Tests.Ledger;

[TestFixture]
public sealed class CurrentAccountStatementTests
{
    private static readonly Guid PartyId = Guid.CreateVersion7();
    private static readonly DateOnly From = new(2026, 1, 1);
    private static readonly DateOnly To = new(2026, 12, 31);

    private static StatementMovement Invoice(int month, int day, long amount, string no = "FTR-1") =>
        new(new DateOnly(2026, month, day), StatementMovementKind.Invoice, no, "Satış faturası", amount, 0);

    private static StatementMovement Payment(int month, int day, long amount, string no = "FTR-1") =>
        new(new DateOnly(2026, month, day), StatementMovementKind.InvoicePayment, no, "Tahsilat", 0, amount);

    private static CurrentAccountStatement Build(
        IEnumerable<StatementMovement> movements, long opening = 0,
        PartyKind kind = PartyKind.Customer, DateOnly? from = null, DateOnly? to = null) =>
        CurrentAccountStatementBuilder.Build(
            PartyId, "Anadolu Gıda A.Ş.", kind, from ?? From, to ?? To, opening, movements);

    [Test]
    public void Running_Balance_Accumulates_Debits_And_Credits()
    {
        var statement = Build([Invoice(2, 10, 10_000_00), Payment(3, 5, 4_000_00)]);

        Assert.Multiple(() =>
        {
            Assert.That(statement.Lines[0].RunningBalance, Is.EqualTo(10_000_00));
            Assert.That(statement.Lines[1].RunningBalance, Is.EqualTo(6_000_00));
            Assert.That(statement.ClosingBalance, Is.EqualTo(6_000_00));
            Assert.That(statement.TotalDebit, Is.EqualTo(10_000_00));
            Assert.That(statement.TotalCredit, Is.EqualTo(4_000_00));
        });
    }

    [Test]
    public void Opening_Balance_Starts_The_Running_Total()
    {
        // Devir olmadan ekstre okunduğunda bakiye havada kalır.
        var statement = Build([Invoice(2, 10, 5_000_00)], opening: 3_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(statement.OpeningBalance, Is.EqualTo(3_000_00));
            Assert.That(statement.Lines[0].RunningBalance, Is.EqualTo(8_000_00));
            Assert.That(statement.ClosingBalance, Is.EqualTo(8_000_00));
        });
    }

    [Test]
    public void Movements_Outside_The_Period_Are_Excluded()
    {
        var statement = Build(
            [Invoice(1, 5, 1_000_00), Invoice(6, 5, 2_000_00), Invoice(11, 5, 3_000_00)],
            from: new DateOnly(2026, 5, 1), to: new DateOnly(2026, 9, 30));

        Assert.Multiple(() =>
        {
            Assert.That(statement.Lines, Has.Count.EqualTo(1));
            Assert.That(statement.TotalDebit, Is.EqualTo(2_000_00));
        });
    }

    [Test]
    public void Opening_Balance_Is_Computed_From_Earlier_Movements()
    {
        var all = new[] { Invoice(1, 5, 1_000_00), Payment(1, 20, 400_00), Invoice(6, 5, 2_000_00) };

        var opening = CurrentAccountStatementBuilder.OpeningBalanceFrom(all, new DateOnly(2026, 5, 1));

        Assert.That(opening, Is.EqualTo(600_00));
    }

    [Test]
    public void Movements_Are_Ordered_By_Date_Regardless_Of_Input_Order()
    {
        var statement = Build([Payment(6, 5, 1_000_00), Invoice(2, 10, 5_000_00)]);

        Assert.Multiple(() =>
        {
            Assert.That(statement.Lines[0].Date, Is.EqualTo(new DateOnly(2026, 2, 10)));
            Assert.That(statement.Lines[1].Date, Is.EqualTo(new DateOnly(2026, 6, 5)));
        });
    }

    [Test]
    public void Same_Day_Debit_Comes_Before_Credit()
    {
        // Fatura kesildiği gün tahsil edilirse ekstre "önce borçlandı, sonra kapandı"
        // sırasıyla okunmalı; tersi bakiyeyi eksiye düşmüş gösterir.
        var statement = Build([Payment(4, 1, 2_000_00), Invoice(4, 1, 2_000_00)]);

        Assert.Multiple(() =>
        {
            Assert.That(statement.Lines[0].Debit, Is.EqualTo(2_000_00));
            Assert.That(statement.Lines[0].RunningBalance, Is.EqualTo(2_000_00));
            Assert.That(statement.Lines[1].RunningBalance, Is.Zero);
        });
    }

    [Test]
    public void Customer_With_Positive_Balance_Is_A_Debtor()
    {
        var statement = Build([Invoice(2, 10, 10_000_00)]);

        Assert.Multiple(() =>
        {
            Assert.That(statement.BalanceLabel, Is.EqualTo("Borç"));
            Assert.That(statement.BalanceAmount, Is.EqualTo(10_000_00));
            Assert.That(statement.IsSettled, Is.False);
        });
    }

    [Test]
    public void Vendor_Settlement_Leaves_A_Credit_Balance()
    {
        // Hakediş bizim borcumuz: satıcı hesabı alacak bakiye verir.
        var settlement = new StatementMovement(
            new DateOnly(2026, 3, 1), StatementMovementKind.Settlement, "HKD-1",
            "Taşıyıcı hakedişi", 0, 50_000_00);

        var statement = Build([settlement], kind: PartyKind.Vendor);

        Assert.Multiple(() =>
        {
            Assert.That(statement.ClosingBalance, Is.EqualTo(-50_000_00));
            Assert.That(statement.BalanceLabel, Is.EqualTo("Alacak"));
            Assert.That(statement.BalanceAmount, Is.EqualTo(50_000_00));
        });
    }

    [Test]
    public void Fully_Paid_Account_Is_Settled()
    {
        var statement = Build([Invoice(2, 10, 5_000_00), Payment(3, 10, 5_000_00)]);

        Assert.Multiple(() =>
        {
            Assert.That(statement.IsSettled, Is.True);
            Assert.That(statement.BalanceLabel, Is.EqualTo("Kapalı"));
        });
    }

    [Test]
    public void Empty_Period_Keeps_The_Opening_Balance()
    {
        var statement = Build([], opening: 7_500_00);

        Assert.Multiple(() =>
        {
            Assert.That(statement.Lines, Is.Empty);
            Assert.That(statement.ClosingBalance, Is.EqualTo(7_500_00));
            Assert.That(statement.TotalDebit, Is.Zero);
        });
    }

    [Test]
    public void Period_Boundaries_Are_Inclusive()
    {
        var statement = Build(
            [Invoice(5, 1, 1_000_00), Invoice(9, 30, 2_000_00)],
            from: new DateOnly(2026, 5, 1), to: new DateOnly(2026, 9, 30));

        Assert.That(statement.Lines, Has.Count.EqualTo(2));
    }

    [Test]
    public void Every_Movement_Kind_Has_A_Turkish_Label()
    {
        foreach (var kind in Enum.GetValues<StatementMovementKind>())
            Assert.That(CurrentAccountStatementBuilder.Label(kind), Is.Not.Empty);
    }
}
