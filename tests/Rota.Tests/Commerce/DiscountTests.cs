using Rota.Domain.Entities;

namespace Rota.Tests.Commerce;

[TestFixture]
public sealed class DiscountCodeTests
{
    [TestCase("YAZ25", "YAZ25")]
    [TestCase("yaz25", "YAZ25")]
    [TestCase(" yaz-25 ", "YAZ25")]
    [TestCase("YAZ_25", "YAZ25")]
    public void Code_Comparison_Ignores_Case_And_Punctuation(string input, string expected)
    {
        // Müşteri kodu küçük harfle ve tireli yazar; kupon yine tutmalı.
        Assert.That(Discount.NormalizeCode(input), Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("---")]
    public void Empty_Code_Yields_Empty_Key(string? input)
    {
        Assert.That(Discount.NormalizeCode(input), Is.Empty);
    }
}

[TestFixture]
public sealed class DiscountCreationTests
{
    [Test]
    public void Percent_Above_Hundred_Is_Rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            Discount.Create("X", "Test", DiscountType.Percent, 101));
    }

    [Test]
    public void Zero_Value_Is_Rejected_Except_For_Free_Delivery()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() =>
                Discount.Create("X", "Test", DiscountType.Amount, 0));

            // Teslimat bedava kuponunun değeri yoktur; indirim teslimat ücreti kadardır.
            Assert.DoesNotThrow(() =>
                Discount.Create("X", "Test", DiscountType.FreeDelivery, 0));
        });
    }

    [Test]
    public void Inverted_Date_Window_Is_Rejected()
    {
        Assert.Throws<ArgumentException>(() => Discount.Create(
            "X", "Test", DiscountType.Percent, 10,
            startsAt: new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
            endsAt: new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc)));
    }
}

[TestFixture]
public sealed class DiscountValidationTests
{
    private static readonly DateTime Now = new(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc);

    private static Discount Coupon(
        DiscountType type = DiscountType.Percent, long value = 20,
        long minimumSubtotal = 0, DateTime? startsAt = null, DateTime? endsAt = null,
        int? usageLimit = null, int? perCustomerLimit = null, Guid? storeId = null) =>
        Discount.Create("YAZ25", "Yaz kampanyası", type, value, minimumSubtotal,
            startsAt: startsAt, endsAt: endsAt, usageLimit: usageLimit,
            perCustomerLimit: perCustomerLimit, storeId: storeId);

    [Test]
    public void Valid_Coupon_Passes()
    {
        Assert.That(Coupon().Validate(100_00, Now), Is.EqualTo(DiscountRejection.None));
    }

    [Test]
    public void Inactive_Coupon_Is_Rejected()
    {
        var coupon = Coupon();
        coupon.SetActive(false);

        Assert.That(coupon.Validate(100_00, Now), Is.EqualTo(DiscountRejection.Inactive));
    }

    [Test]
    public void Coupon_Before_Its_Window_Is_Rejected()
    {
        var coupon = Coupon(startsAt: Now.AddDays(1));

        Assert.That(coupon.Validate(100_00, Now), Is.EqualTo(DiscountRejection.NotStarted));
    }

    [Test]
    public void Expired_Coupon_Is_Rejected()
    {
        var coupon = Coupon(endsAt: Now.AddDays(-1));

        Assert.That(coupon.Validate(100_00, Now), Is.EqualTo(DiscountRejection.Expired));
    }

    [Test]
    public void Window_Boundaries_Are_Inclusive()
    {
        var coupon = Coupon(startsAt: Now, endsAt: Now);

        Assert.That(coupon.Validate(100_00, Now), Is.EqualTo(DiscountRejection.None));
    }

    [Test]
    public void Exhausted_Usage_Limit_Is_Rejected()
    {
        var coupon = Coupon(usageLimit: 2);
        coupon.RecordUse();
        coupon.RecordUse();

        Assert.That(coupon.Validate(100_00, Now), Is.EqualTo(DiscountRejection.UsageLimitReached));
    }

    [Test]
    public void Cancelled_Order_Returns_The_Usage_Right()
    {
        var coupon = Coupon(usageLimit: 1);
        coupon.RecordUse();
        coupon.ReleaseUse();

        Assert.Multiple(() =>
        {
            Assert.That(coupon.UsedCount, Is.Zero);
            Assert.That(coupon.Validate(100_00, Now), Is.EqualTo(DiscountRejection.None));
        });
    }

    [Test]
    public void Release_Does_Not_Go_Negative()
    {
        var coupon = Coupon();
        coupon.ReleaseUse();

        Assert.That(coupon.UsedCount, Is.Zero);
    }

    [Test]
    public void Per_Customer_Limit_Blocks_A_Repeat_User()
    {
        var coupon = Coupon(perCustomerLimit: 1);

        Assert.Multiple(() =>
        {
            Assert.That(coupon.Validate(100_00, Now, customerUseCount: 0), Is.EqualTo(DiscountRejection.None));
            Assert.That(coupon.Validate(100_00, Now, customerUseCount: 1),
                Is.EqualTo(DiscountRejection.AlreadyUsedByCustomer));
        });
    }

    [Test]
    public void Below_Minimum_Subtotal_Is_Rejected()
    {
        var coupon = Coupon(minimumSubtotal: 200_00);

        Assert.Multiple(() =>
        {
            Assert.That(coupon.Validate(199_99, Now), Is.EqualTo(DiscountRejection.BelowMinimum));
            Assert.That(coupon.Validate(200_00, Now), Is.EqualTo(DiscountRejection.None));
        });
    }

    [Test]
    public void Store_Scoped_Coupon_Does_Not_Work_Elsewhere()
    {
        var storeId = Guid.CreateVersion7();
        var coupon = Coupon(storeId: storeId);

        Assert.Multiple(() =>
        {
            Assert.That(coupon.Validate(100_00, Now, storeId), Is.EqualTo(DiscountRejection.None));
            Assert.That(coupon.Validate(100_00, Now, Guid.CreateVersion7()),
                Is.EqualTo(DiscountRejection.WrongStore));
        });
    }

    [Test]
    public void Every_Rejection_Has_A_Turkish_Message()
    {
        foreach (var rejection in Enum.GetValues<DiscountRejection>())
            Assert.That(Discount.Label(rejection), Is.Not.Empty);
    }
}

[TestFixture]
public sealed class DiscountAmountTests
{
    [Test]
    public void Percent_Discount_Is_Computed_On_The_Subtotal()
    {
        var coupon = Discount.Create("A", "Test", DiscountType.Percent, 20);

        Assert.That(coupon.ComputeDiscount(250_00), Is.EqualTo(50_00));
    }

    [Test]
    public void Percent_Discount_Respects_Its_Cap()
    {
        // "%20 indirim, en çok 100 TL" kampanyası: üst sınır olmadan büyük sepetlerde
        // indirim kontrolden çıkar.
        var coupon = Discount.Create("A", "Test", DiscountType.Percent, 20,
            maxDiscountAmount: 100_00);

        Assert.Multiple(() =>
        {
            Assert.That(coupon.ComputeDiscount(400_00), Is.EqualTo(80_00));
            Assert.That(coupon.ComputeDiscount(1_000_00), Is.EqualTo(100_00));
        });
    }

    [Test]
    public void Fixed_Discount_Never_Exceeds_The_Subtotal()
    {
        // İndirim sepeti aşarsa müşteriye para ödemiş oluruz.
        var coupon = Discount.Create("A", "Test", DiscountType.Amount, 100_00);

        Assert.That(coupon.ComputeDiscount(40_00), Is.EqualTo(40_00));
    }

    [Test]
    public void Free_Delivery_Discounts_Only_The_Delivery_Fee()
    {
        var coupon = Discount.Create("A", "Test", DiscountType.FreeDelivery, 0);

        Assert.Multiple(() =>
        {
            Assert.That(coupon.ComputeDiscount(250_00, deliveryFee: 35_00), Is.EqualTo(35_00));
            Assert.That(coupon.ComputeDiscount(250_00, deliveryFee: 0), Is.Zero);
        });
    }

    [Test]
    public void Rounding_Is_Away_From_Zero()
    {
        // 33,33 TL'nin %15'i 4,9995 → 5,00 TL. Aşağı yuvarlamak müşterinin aleyhine olur.
        var coupon = Discount.Create("A", "Test", DiscountType.Percent, 15);

        Assert.That(coupon.ComputeDiscount(33_33), Is.EqualTo(5_00));
    }

    [Test]
    public void Negative_Subtotal_Produces_No_Discount()
    {
        var coupon = Discount.Create("A", "Test", DiscountType.Amount, 50_00);

        Assert.That(coupon.ComputeDiscount(-1), Is.Zero);
    }
}
