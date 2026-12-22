using Rota.Application.Features.Analytics.GetOverview;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Kontrol panelindeki "Duruma göre siparişler" listesi.
///
/// <para><b>Bulunan sorun:</b> liste <c>Dictionary&lt;string, int&gt;</c> olarak taşınıyordu
/// ve panel anahtarı olduğu gibi basıyordu — ekranda "created", "dispatched" gibi ham kodlar
/// görünüyordu. Karşılıklar artık sunucudan geliyor, kaynağı da sipariş listesindekiyle aynı
/// (<c>OrderFlow</c>); ikisi aynı durumu farklı adlandıramaz.</para>
/// </summary>
[TestFixture]
public sealed class DashboardStatusLabelTests : DatabaseTestBase
{

    /// <summary>Sabit saat — çevrimiçilik penceresi artık zamana bağlı.</summary>
    private sealed class FixedClock : IDateTime
    {
        public DateTime Now { get; init; } = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
    }
    [Test]
    public async Task Duruma_gore_siparisler_turkce_karsilik_tasiyor()
    {
        await using (var seed = NewContext())
        {
            // created ×2, dispatched ×1 — panelin gösterdiği şekle yakın bir dağılım.
            seed.Orders.Add(Order.Create(Guid.CreateVersion7()));
            seed.Orders.Add(Order.Create(Guid.CreateVersion7()));

            var dispatched = Order.Create(Guid.CreateVersion7());
            dispatched.SetStatus("dispatched");
            seed.Orders.Add(dispatched);

            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new GetAnalyticsOverviewHandler(db, new FixedClock()).Handle(new GetAnalyticsOverviewQuery(), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalOrders, Is.EqualTo(3));

            // Sunucu çoktan aza sıralıyor; ekran kendi sıralamasını yapmıyor.
            Assert.That(result.OrdersByStatus[0].Status, Is.EqualTo("created"));
            Assert.That(result.OrdersByStatus[0].Count, Is.EqualTo(2));

            // Asıl mesele: her satır Türkçe karşılığını taşımalı.
            Assert.That(result.OrdersByStatus[0].StatusLabel, Is.EqualTo("Oluşturuldu"));
            Assert.That(
                result.OrdersByStatus.Single(x => x.Status == "dispatched").StatusLabel,
                Is.EqualTo("Sevk edildi"));
        });
    }

    [Test]
    public async Task Hicbir_satirda_ham_kod_kalmiyor()
    {
        string[] statuses = ["created", "dispatched", "started", "completed", "canceled"];

        await using (var seed = NewContext())
        {
            foreach (var status in statuses)
            {
                var order = Order.Create(Guid.CreateVersion7());
                order.SetStatus(status);
                seed.Orders.Add(order);
            }

            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new GetAnalyticsOverviewHandler(db, new FixedClock()).Handle(new GetAnalyticsOverviewQuery(), default);

        // OrderFlow.Label karşılık bulamazsa gelen kodu geri veriyor; "etiket == kod"
        // tam olarak "karşılığı yok" demek.
        foreach (var row in result.OrdersByStatus)
        {
            Assert.That(row.StatusLabel, Is.Not.EqualTo(row.Status),
                $"{row.Status} için Türkçe karşılık yok — panelde ham kod görünür.");
        }
    }
}
