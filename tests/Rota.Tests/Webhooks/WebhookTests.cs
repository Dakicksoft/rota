using Rota.Domain.Entities;

namespace Rota.Tests.Webhooks;

[TestFixture]
public sealed class WebhookEventMatchingTests
{
    [TestCase("*", "order.created", true)]
    [TestCase("*", "ping", true)]
    [TestCase("order.*", "order.created", true)]
    [TestCase("order.*", "order.driver_assigned", true)]
    [TestCase("order.*", "invoice.paid", false)]
    [TestCase("order.created", "order.created", true)]
    [TestCase("order.created", "order.completed", false)]
    [TestCase("ORDER.CREATED", "order.created", true)]
    public void Matches_Handles_Patterns(string pattern, string eventName, bool expected)
    {
        Assert.That(WebhookEvents.Matches(pattern, eventName), Is.EqualTo(expected));
    }

    [Test]
    public void Family_Pattern_Does_Not_Leak_Into_Similar_Prefix()
    {
        // "order.*" deseninin "orders.x" ya da "order_archive.x" olaylarını yakalaması,
        // müşterinin abone olmadığı veriyi göndermek demektir.
        Assert.Multiple(() =>
        {
            Assert.That(WebhookEvents.Matches("order.*", "orders.created"), Is.False);
            Assert.That(WebhookEvents.Matches("order.*", "order_archive.created"), Is.False);
        });
    }

    [TestCase("", "order.created")]
    [TestCase("   ", "order.created")]
    [TestCase("*", "")]
    public void Empty_Inputs_Never_Match(string pattern, string eventName)
    {
        Assert.That(WebhookEvents.Matches(pattern, eventName), Is.False);
    }

    [Test]
    public void Catalog_Has_No_Duplicates()
    {
        Assert.That(WebhookEvents.All, Is.Unique);
    }
}

[TestFixture]
public sealed class WebhookSignatureTests
{
    private const string Secret = "whsec_test0123456789";
    private const string Payload = """{"event":"order.created","data":{"id":"ord_1"}}""";

    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    private static long Timestamp => new DateTimeOffset(Now, TimeSpan.Zero).ToUnixTimeSeconds();

    [Test]
    public void Signature_Is_Deterministic_And_Hex()
    {
        var first = WebhookSignature.Compute(Secret, Timestamp, Payload);
        var second = WebhookSignature.Compute(Secret, Timestamp, Payload);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(second));
            Assert.That(first, Has.Length.EqualTo(64), "HMAC-SHA256 onaltılık gösterimi 64 karakter");
            Assert.That(first, Does.Match("^[0-9a-f]+$"));
        });
    }

    [Test]
    public void Valid_Header_Verifies()
    {
        var header = WebhookSignature.BuildHeader(Secret, Timestamp, Payload);

        Assert.That(WebhookSignature.Verify(Secret, header, Payload, Now), Is.True);
    }

    [Test]
    public void Tampered_Payload_Fails()
    {
        var header = WebhookSignature.BuildHeader(Secret, Timestamp, Payload);
        var tampered = Payload.Replace("ord_1", "ord_2");

        Assert.That(WebhookSignature.Verify(Secret, header, tampered, Now), Is.False);
    }

    [Test]
    public void Wrong_Secret_Fails()
    {
        var header = WebhookSignature.BuildHeader(Secret, Timestamp, Payload);

        Assert.That(WebhookSignature.Verify("whsec_baska", header, Payload, Now), Is.False);
    }

    [Test]
    public void Replayed_Old_Request_Fails()
    {
        // Zaman damgası imzaya dâhil olmasaydı saldırgan eski isteği aynen tekrar
        // gönderebilirdi; tolerans bunu keser.
        var header = WebhookSignature.BuildHeader(Secret, Timestamp, Payload);

        Assert.That(WebhookSignature.Verify(Secret, header, Payload, Now.AddMinutes(10)), Is.False);
    }

    [Test]
    public void Request_Inside_Tolerance_Passes()
    {
        var header = WebhookSignature.BuildHeader(Secret, Timestamp, Payload);

        Assert.That(WebhookSignature.Verify(Secret, header, Payload, Now.AddMinutes(4)), Is.True);
    }

    [Test]
    public void Future_Timestamp_Beyond_Tolerance_Fails()
    {
        // Saati ileri alınmış istemci de reddedilmeli, yoksa tolerans tek yönlü kalır.
        var header = WebhookSignature.BuildHeader(Secret, Timestamp, Payload);

        Assert.That(WebhookSignature.Verify(Secret, header, Payload, Now.AddMinutes(-10)), Is.False);
    }

    [TestCase("")]
    [TestCase("gecersiz")]
    [TestCase("t=abc,v1=deadbeef")]
    [TestCase("v1=deadbeef")]
    [TestCase("t=1780000000")]
    public void Malformed_Header_Fails(string header)
    {
        Assert.That(WebhookSignature.Verify(Secret, header, Payload, Now), Is.False);
    }
}

[TestFixture]
public sealed class WebhookEndpointTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static WebhookEndpoint New(string? events = null) =>
        WebhookEndpoint.Create("https://musteri.example.com/rota", events);

    [Test]
    public void Create_Generates_Prefixed_Secret_And_Public_Id()
    {
        var endpoint = New();

        Assert.Multiple(() =>
        {
            Assert.That(endpoint.PublicId, Does.StartWith("whk"));
            Assert.That(endpoint.Secret, Does.StartWith("whsec_"));
            Assert.That(endpoint.IsActive, Is.True);
            Assert.That(endpoint.Events, Is.EqualTo("*"), "abonelik verilmezse tüm olaylar");
        });
    }

    [TestCase("ftp://musteri.example.com")]
    [TestCase("musteri.example.com")]
    [TestCase("   ")]
    public void Create_Rejects_Non_Http_Url(string url)
    {
        Assert.Throws<ArgumentException>(() => WebhookEndpoint.Create(url));
    }

    [Test]
    public void Events_Are_Normalized_And_Deduplicated()
    {
        var endpoint = New(" Order.Created , order.created ,invoice.paid ");

        Assert.That(endpoint.Events, Is.EqualTo("order.created,invoice.paid"));
    }

    [Test]
    public void Subscribes_Uses_Every_Pattern()
    {
        var endpoint = New("order.*,invoice.paid");

        Assert.Multiple(() =>
        {
            Assert.That(endpoint.Subscribes(WebhookEvents.OrderCompleted), Is.True);
            Assert.That(endpoint.Subscribes(WebhookEvents.InvoicePaid), Is.True);
            Assert.That(endpoint.Subscribes(WebhookEvents.InvoiceIssued), Is.False);
        });
    }

    [Test]
    public void Endpoint_Disables_Itself_After_Consecutive_Failures()
    {
        // Ölü adrese sonsuza kadar istek atmak hem bizim kaynağımızı hem müşterinin
        // log'unu boşuna doldurur.
        var endpoint = New();

        for (var i = 0; i < WebhookEndpoint.MaxConsecutiveFailures; i++)
            endpoint.RecordFailure(Now);

        Assert.Multiple(() =>
        {
            Assert.That(endpoint.IsActive, Is.False);
            Assert.That(endpoint.DisabledAt, Is.EqualTo(Now));
            Assert.That(endpoint.DisabledReason, Does.Contain("ardışık"));
        });
    }

    [Test]
    public void Success_Resets_Failure_Counter()
    {
        var endpoint = New();
        endpoint.RecordFailure(Now);
        endpoint.RecordFailure(Now);
        endpoint.RecordSuccess(Now);

        for (var i = 0; i < WebhookEndpoint.MaxConsecutiveFailures - 1; i++)
            endpoint.RecordFailure(Now);

        Assert.Multiple(() =>
        {
            Assert.That(endpoint.IsActive, Is.True, "sayaç sıfırlanmadığı için erken kapandı");
            Assert.That(endpoint.LastSuccessAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public void Enable_Clears_Disable_State()
    {
        var endpoint = New();
        endpoint.Disable("elle", Now);
        endpoint.Enable();

        Assert.Multiple(() =>
        {
            Assert.That(endpoint.IsActive, Is.True);
            Assert.That(endpoint.ConsecutiveFailures, Is.Zero);
            Assert.That(endpoint.DisabledReason, Is.Null);
        });
    }

    [Test]
    public void Rotating_Secret_Invalidates_Old_Signatures()
    {
        var endpoint = New();
        var old = endpoint.Secret;
        var rotated = endpoint.RotateSecret();

        const string payload = """{"a":1}""";
        var header = WebhookSignature.BuildHeader(old, 1780000000, payload);

        Assert.Multiple(() =>
        {
            Assert.That(rotated, Is.Not.EqualTo(old));
            Assert.That(WebhookSignature.Verify(endpoint.Secret, header, payload, Now), Is.False);
        });
    }

    [Test]
    public void Masked_Secret_Reveals_Only_Last_Four()
    {
        var endpoint = New();

        Assert.Multiple(() =>
        {
            Assert.That(endpoint.MaskedSecret, Does.EndWith(endpoint.Secret[^4..]));
            Assert.That(endpoint.MaskedSecret, Does.Not.Contain(endpoint.Secret[6..20]));
        });
    }
}

[TestFixture]
public sealed class WebhookDeliveryTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static WebhookDelivery New() =>
        WebhookDelivery.Create(Guid.CreateVersion7(), WebhookEvents.OrderCreated, """{"a":1}""", Now);

    [Test]
    public void New_Delivery_Is_Due_Immediately()
    {
        var delivery = New();

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Pending));
            Assert.That(delivery.IsDue(Now), Is.True);
            Assert.That(delivery.PublicId, Does.StartWith("whd"));
        });
    }

    [Test]
    public void Backoff_Grows_With_Each_Attempt()
    {
        // Alıcı sistem çökmüşse saniyede bir denemek onu daha da zorlar.
        Assert.Multiple(() =>
        {
            Assert.That(WebhookDelivery.BackoffFor(1), Is.EqualTo(TimeSpan.FromMinutes(1)));
            Assert.That(WebhookDelivery.BackoffFor(2), Is.EqualTo(TimeSpan.FromMinutes(5)));
            Assert.That(WebhookDelivery.BackoffFor(3), Is.EqualTo(TimeSpan.FromMinutes(30)));
            Assert.That(WebhookDelivery.BackoffFor(4), Is.EqualTo(TimeSpan.FromHours(2)));
        });
    }

    [Test]
    public void Transient_Failure_Reschedules_And_Is_Not_Due_Yet()
    {
        var delivery = New();
        delivery.MarkFailed("bağlantı hatası", Now);

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Pending));
            Assert.That(delivery.NextAttemptAt, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(delivery.IsDue(Now), Is.False);
            Assert.That(delivery.IsDue(Now.AddMinutes(1)), Is.True);
        });
    }

    [Test]
    public void Permanent_Failure_Stops_Immediately()
    {
        // 4xx alıcının kalıcı reddi: yeniden denemek yalnızca gecikmeyi uzatır.
        var delivery = New();
        delivery.MarkFailed("HTTP 404", Now, 404, permanent: true);

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Failed));
            Assert.That(delivery.Attempts, Is.EqualTo(1));
            Assert.That(delivery.NextAttemptAt, Is.Null);
            Assert.That(delivery.IsDue(Now.AddDays(1)), Is.False);
        });
    }

    [Test]
    public void Delivery_Fails_After_Max_Attempts()
    {
        var delivery = New();
        for (var i = 0; i < WebhookDelivery.MaxAttempts; i++)
            delivery.MarkFailed("HTTP 500", Now, 500);

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Failed));
            Assert.That(delivery.Attempts, Is.EqualTo(WebhookDelivery.MaxAttempts));
            Assert.That(delivery.NextAttemptAt, Is.Null);
        });
    }

    [Test]
    public void Delivered_Clears_Queue_State()
    {
        var delivery = New();
        delivery.MarkFailed("HTTP 500", Now, 500);
        delivery.MarkDelivered(200, 143, Now.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Delivered));
            Assert.That(delivery.ResponseStatusCode, Is.EqualTo(200));
            Assert.That(delivery.DurationMs, Is.EqualTo(143));
            Assert.That(delivery.NextAttemptAt, Is.Null);
            Assert.That(delivery.Error, Is.Null);
            Assert.That(delivery.Attempts, Is.EqualTo(2));
        });
    }

    [Test]
    public void Requeue_Gives_A_Failed_Delivery_A_Fresh_Budget()
    {
        var delivery = New();
        for (var i = 0; i < WebhookDelivery.MaxAttempts; i++)
            delivery.MarkFailed("HTTP 500", Now, 500);

        delivery.Requeue(Now.AddHours(3));

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Pending));
            Assert.That(delivery.Attempts, Is.Zero);
            Assert.That(delivery.IsDue(Now.AddHours(3)), Is.True);
        });
    }

    [Test]
    public void Long_Response_Body_And_Error_Are_Truncated()
    {
        var delivery = New();
        delivery.MarkFailed(new string('e', 900), Now, 500, new string('b', 5000));

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Error, Has.Length.EqualTo(512));
            Assert.That(delivery.ResponseBody, Has.Length.EqualTo(1000));
        });
    }
}
