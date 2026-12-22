using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Infrastructure.Webhooks;

namespace Rota.Tests.Webhooks;

/// <summary>
/// Yayıncının HTTP davranışı: imza başlığı, kalıcı/geçici hata ayrımı, kuyruğa alma ve
/// uç noktanın kendini kapatması. Sahte bir <see cref="HttpMessageHandler"/> kullanır —
/// gerçek ağa çıkılmaz.
/// </summary>
[TestFixture]
public sealed class WebhookPublisherTests
{
    private static readonly Guid CompanyId = Guid.CreateVersion7();

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now { get; set; } = new(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public StubHandler(HttpStatusCode status, string body = "ok")
            : this(_ => new HttpResponseMessage(status) { Content = new StringContent(body) }) { }

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        public List<(string? Signature, string? Event, string Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);

            Requests.Add((
                request.Headers.TryGetValues(WebhookSignature.HeaderName, out var sig) ? sig.FirstOrDefault() : null,
                request.Headers.TryGetValues("X-Rota-Event", out var evt) ? evt.FirstOrDefault() : null,
                body));

            return _respond(request);
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("bağlantı kurulamadı");
    }

    private TestApplicationDbContext _db = null!;
    private FixedClock _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _clock = new FixedClock();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private WebhookPublisher Publisher(HttpMessageHandler handler) =>
        new(_db, new HttpClient(handler), _clock, NullLogger<WebhookPublisher>.Instance);

    private async Task<WebhookEndpoint> AddEndpointAsync(string? events = null, bool active = true)
    {
        var endpoint = WebhookEndpoint.Create("https://musteri.example.com/rota", events);
        endpoint.CompanyId = CompanyId;
        if (!active) endpoint.Disable("test", _clock.Now);

        _db.WebhookEndpoints.Add(endpoint);
        await _db.SaveChangesAsync();
        return endpoint;
    }

    [Test]
    public async Task Successful_Delivery_Is_Recorded_And_Signed()
    {
        var endpoint = await AddEndpointAsync();
        var handler = new StubHandler(HttpStatusCode.OK);

        var result = await Publisher(handler).PublishAsync(
            CompanyId, WebhookEvents.OrderCompleted, new { order = "order_1" });

        var delivery = await _db.WebhookDeliveries.SingleAsync();
        var (signature, eventHeader, body) = handler.Requests.Single();

        Assert.Multiple(() =>
        {
            Assert.That(result.Delivered, Is.EqualTo(1));
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Delivered));
            Assert.That(delivery.ResponseStatusCode, Is.EqualTo(200));
            Assert.That(delivery.CompanyId, Is.EqualTo(CompanyId));
            Assert.That(eventHeader, Is.EqualTo(WebhookEvents.OrderCompleted));
            Assert.That(signature, Is.Not.Null);
            Assert.That(WebhookSignature.Verify(endpoint.Secret, signature!, body, _clock.Now), Is.True,
                "gönderilen imza alıcı tarafında doğrulanamadı");
        });
    }

    [Test]
    public async Task Envelope_Carries_Event_Id_And_Data()
    {
        await AddEndpointAsync();
        var handler = new StubHandler(HttpStatusCode.OK);

        await Publisher(handler).PublishAsync(
            CompanyId, WebhookEvents.OrderDispatched, new { order = "order_7" });

        using var document = JsonDocument.Parse(handler.Requests.Single().Body);
        var root = document.RootElement;

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("event").GetString(), Is.EqualTo(WebhookEvents.OrderDispatched));
            Assert.That(root.GetProperty("id").GetString(), Does.StartWith("evt"));
            Assert.That(root.GetProperty("data").GetProperty("order").GetString(), Is.EqualTo("order_7"));
        });
    }

    [Test]
    public async Task Only_Subscribed_Endpoints_Receive_The_Event()
    {
        await AddEndpointAsync("order.*");
        await AddEndpointAsync("invoice.paid");
        var handler = new StubHandler(HttpStatusCode.OK);

        var result = await Publisher(handler).PublishAsync(
            CompanyId, WebhookEvents.OrderCompleted, new { });

        Assert.Multiple(() =>
        {
            Assert.That(result.Queued, Is.EqualTo(1));
            Assert.That(handler.Requests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Inactive_Endpoint_Receives_Nothing()
    {
        await AddEndpointAsync(active: false);
        var handler = new StubHandler(HttpStatusCode.OK);

        var result = await Publisher(handler).PublishAsync(CompanyId, WebhookEvents.OrderCreated, new { });

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(WebhookPublishResult.None));
            Assert.That(handler.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task Other_Companies_Endpoints_Are_Not_Used()
    {
        await AddEndpointAsync();
        var handler = new StubHandler(HttpStatusCode.OK);

        var result = await Publisher(handler).PublishAsync(
            Guid.CreateVersion7(), WebhookEvents.OrderCreated, new { });

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(WebhookPublishResult.None));
            Assert.That(handler.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task Client_Error_Is_Permanent_And_Not_Requeued()
    {
        // 404 alıcının kalıcı reddi: adres yanlış, tekrar denemek gecikmeyi uzatır.
        await AddEndpointAsync();
        var handler = new StubHandler(HttpStatusCode.NotFound);

        await Publisher(handler).PublishAsync(CompanyId, WebhookEvents.OrderCreated, new { });
        var delivery = await _db.WebhookDeliveries.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Failed));
            Assert.That(delivery.Attempts, Is.EqualTo(1));
            Assert.That(delivery.NextAttemptAt, Is.Null);
        });
    }

    [Test]
    public async Task Rate_Limit_Is_Treated_As_Transient()
    {
        // 429 "şimdi değil" demektir, "hiç olmaz" değil.
        await AddEndpointAsync();
        var handler = new StubHandler(HttpStatusCode.TooManyRequests);

        await Publisher(handler).PublishAsync(CompanyId, WebhookEvents.OrderCreated, new { });
        var delivery = await _db.WebhookDeliveries.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Pending));
            Assert.That(delivery.NextAttemptAt, Is.EqualTo(_clock.Now.AddMinutes(1)));
        });
    }

    [Test]
    public async Task Server_Error_Is_Requeued_And_Retry_Can_Succeed()
    {
        await AddEndpointAsync();

        await Publisher(new StubHandler(HttpStatusCode.InternalServerError))
            .PublishAsync(CompanyId, WebhookEvents.OrderCreated, new { });

        _clock.Now = _clock.Now.AddMinutes(2);
        var okHandler = new StubHandler(HttpStatusCode.OK);
        var retry = await Publisher(okHandler).RetryDueAsync();

        var delivery = await _db.WebhookDeliveries.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(retry.Delivered, Is.EqualTo(1));
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Delivered));
            Assert.That(delivery.Attempts, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Retry_Skips_Deliveries_Whose_Time_Has_Not_Come()
    {
        await AddEndpointAsync();

        await Publisher(new StubHandler(HttpStatusCode.InternalServerError))
            .PublishAsync(CompanyId, WebhookEvents.OrderCreated, new { });

        var handler = new StubHandler(HttpStatusCode.OK);
        var retry = await Publisher(handler).RetryDueAsync();

        Assert.Multiple(() =>
        {
            Assert.That(retry, Is.EqualTo(WebhookPublishResult.None));
            Assert.That(handler.Requests, Is.Empty, "geri çekilme süresi beklenmeden tekrar denendi");
        });
    }

    [Test]
    public async Task Network_Failure_Is_Transient()
    {
        await AddEndpointAsync();

        await Publisher(new ThrowingHandler())
            .PublishAsync(CompanyId, WebhookEvents.OrderCreated, new { });

        var delivery = await _db.WebhookDeliveries.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Pending));
            Assert.That(delivery.Error, Does.Contain("bağlantı"));
        });
    }

    [Test]
    public async Task Endpoint_Disables_Itself_After_Repeated_Failures()
    {
        var endpoint = await AddEndpointAsync();
        var publisher = Publisher(new StubHandler(HttpStatusCode.InternalServerError));

        for (var i = 0; i < WebhookEndpoint.MaxConsecutiveFailures; i++)
            await publisher.PublishAsync(CompanyId, WebhookEvents.OrderCreated, new { });

        var reloaded = await _db.WebhookEndpoints.SingleAsync(e => e.Id == endpoint.Id);

        Assert.Multiple(() =>
        {
            Assert.That(reloaded.IsActive, Is.False);
            Assert.That(reloaded.DisabledReason, Is.Not.Null);
        });
    }

    [Test]
    public async Task Retry_Gives_Up_On_A_Deleted_Endpoint()
    {
        var endpoint = await AddEndpointAsync();

        await Publisher(new StubHandler(HttpStatusCode.InternalServerError))
            .PublishAsync(CompanyId, WebhookEvents.OrderCreated, new { });

        _db.WebhookEndpoints.Remove(endpoint);
        await _db.SaveChangesAsync();

        _clock.Now = _clock.Now.AddMinutes(2);
        await Publisher(new StubHandler(HttpStatusCode.OK)).RetryDueAsync();

        var delivery = await _db.WebhookDeliveries.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(delivery.Status, Is.EqualTo(WebhookDeliveryStatus.Failed));
            Assert.That(delivery.Error, Does.Contain("silinmiş"));
        });
    }

    [Test]
    public async Task Ping_Reaches_The_Endpoint_Regardless_Of_Subscriptions()
    {
        // Kurulum doğrulaması abonelik desenine takılmamalı.
        var endpoint = await AddEndpointAsync("invoice.paid");
        var handler = new StubHandler(HttpStatusCode.OK);

        var result = await Publisher(handler).PingAsync(endpoint.Id);
        var delivery = await _db.WebhookDeliveries.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.Delivered, Is.EqualTo(1));
            Assert.That(delivery.Event, Is.EqualTo(WebhookEvents.Ping));
            Assert.That(handler.Requests.Single().Event, Is.EqualTo(WebhookEvents.Ping));
        });
    }
}
