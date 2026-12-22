using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Geo;

namespace Rota.Tests.Orchestration;

/// <summary>Testin verdiği yanıtı döndüren sahte HTTP işleyicisi.</summary>
internal sealed class StubHttpMessageHandler(
    HttpStatusCode status, string? body = null, Exception? throwOnSend = null) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (throwOnSend is not null) throw throwOnSend;

        return Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body ?? "", Encoding.UTF8, "application/json"),
        });
    }
}

[TestFixture]
public sealed class DistanceMatrixTests
{
    // Kadıköy → Levent → Üsküdar
    private static readonly MatrixPoint[] Points =
    [
        new(29.0245, 40.9900),
        new(29.0100, 41.0820),
        new(29.0150, 41.0250),
    ];

    private static OsrmDistanceMatrixProvider Osrm(
        HttpStatusCode status = HttpStatusCode.OK, string? body = null, Exception? throwOnSend = null) =>
        new(new HttpClient(new StubHttpMessageHandler(status, body, throwOnSend))
            {
                BaseAddress = new Uri("http://osrm.test"),
            },
            NullLogger<OsrmDistanceMatrixProvider>.Instance);

    private static DistanceMatrix Get(IDistanceMatrixProvider provider, IReadOnlyList<MatrixPoint>? points = null) =>
        provider.GetMatrixAsync(points ?? Points).GetAwaiter().GetResult();

    // ── Kuş uçuşu ────────────────────────────────────────────────────────────

    [Test]
    public void Haversine_matrix_is_symmetric_with_zero_diagonal()
    {
        var matrix = Get(new HaversineDistanceMatrixProvider());

        Assert.Multiple(() =>
        {
            for (var i = 0; i < Points.Length; i++)
            {
                Assert.That(matrix.DistanceMeters[i, i], Is.Zero, "Bir noktanın kendine mesafesi sıfır olmalı.");
                for (var j = 0; j < Points.Length; j++)
                    Assert.That(matrix.DistanceMeters[i, j], Is.EqualTo(matrix.DistanceMeters[j, i]),
                        "Kuş uçuşu matris simetrik olmalı.");
            }
        });
    }

    [Test]
    public void Haversine_distances_are_plausible()
    {
        var matrix = Get(new HaversineDistanceMatrixProvider());

        // Kadıköy ↔ Levent yaklaşık 10 km.
        Assert.That(matrix.DistanceMeters[0, 1], Is.InRange(9_000, 12_000));
    }

    [Test]
    public void Haversine_reports_no_durations()
    {
        Assert.That(Get(new HaversineDistanceMatrixProvider()).DurationSeconds, Is.Null,
            "Kuş uçuşu sağlayıcı süre üretmez; çağıran ortalama hızdan türetir.");
    }

    // ── OSRM ─────────────────────────────────────────────────────────────────

    [Test]
    public void Osrm_parses_distances_and_durations()
    {
        const string body = """
        {
          "code": "Ok",
          "distances": [[0, 12000, 5000], [12000, 0, 8000], [5000, 8000, 0]],
          "durations": [[0, 900, 400], [900, 0, 600], [400, 600, 0]]
        }
        """;

        var matrix = Get(Osrm(body: body));

        Assert.Multiple(() =>
        {
            Assert.That(matrix.DistanceMeters[0, 1], Is.EqualTo(12_000));
            Assert.That(matrix.DistanceMeters[2, 1], Is.EqualTo(8_000));
            Assert.That(matrix.DurationSeconds, Is.Not.Null);
            Assert.That(matrix.DurationSeconds![0, 1], Is.EqualTo(900));
        });
    }

    [Test]
    public void Osrm_falls_back_to_haversine_on_http_error()
    {
        var matrix = Get(Osrm(HttpStatusCode.InternalServerError));

        Assert.Multiple(() =>
        {
            Assert.That(matrix.DistanceMeters[0, 1], Is.GreaterThan(0),
                "Servis hatası optimizasyonu durdurmamalı — kuş uçuşuna düşülmeli.");
            Assert.That(matrix.DurationSeconds, Is.Null, "Geri düşen matris süre içermez.");
        });
    }

    [Test]
    public void Osrm_falls_back_when_the_service_is_unreachable()
    {
        var matrix = Get(Osrm(throwOnSend: new HttpRequestException("bağlantı yok")));

        Assert.That(matrix.DistanceMeters[0, 1], Is.GreaterThan(0));
    }

    [Test]
    public void Osrm_falls_back_on_malformed_payload()
    {
        // Matris boyutu nokta sayısıyla uyuşmuyor → güvenilmez, kuş uçuşuna düşülür.
        const string body = """{"code":"Ok","distances":[[0,1]]}""";

        var matrix = Get(Osrm(body: body));

        Assert.That(matrix.DistanceMeters[0, 1], Is.InRange(9_000, 12_000),
            "Bozuk yanıt sessizce kabul edilmemeli.");
    }

    [Test]
    public void Osrm_falls_back_on_invalid_json()
    {
        var matrix = Get(Osrm(body: "{ bozuk"));

        Assert.That(matrix.DistanceMeters[0, 1], Is.GreaterThan(0));
    }

    [Test]
    public void Unreachable_pairs_get_a_prohibitive_cost()
    {
        // OSRM ulaşılamayan çift için null döner (ada, kapalı yol…).
        const string body = """
        {
          "code": "Ok",
          "distances": [[0, null, 5000], [null, 0, 8000], [5000, 8000, 0]]
        }
        """;

        var matrix = Get(Osrm(body: body));

        Assert.That(matrix.DistanceMeters[0, 1], Is.GreaterThan(1_000_000_000),
            "Ulaşılamayan bacak çözücünün kaçınacağı kadar pahalı olmalı.");
    }

    [Test]
    public void Single_point_needs_no_service_call()
    {
        // Tek nokta için OSRM'e gitmeye gerek yok; hata fırlatan istemciyle bile çalışmalı.
        var matrix = Get(Osrm(throwOnSend: new HttpRequestException("çağrılmamalıydı")), [Points[0]]);

        Assert.That(matrix.DistanceMeters.GetLength(0), Is.EqualTo(1));
    }
}
