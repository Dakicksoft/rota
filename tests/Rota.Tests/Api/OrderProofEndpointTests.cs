using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;

namespace Rota.Tests.Api;

/// <summary>
/// Teslim kanıtı uçları — HTTP boru hattından.
///
/// <para><b>Neden sınanıyor:</b> kanıt, teslimatın yapıldığına dair tek dayanak. Uçlar
/// eklenene kadar konsolda görülecek yer yoktu ve kanıt yalnızca müşteri portalından
/// erişilebiliyordu — yani teslimatı yapan şirket kendi kanıtını göremiyordu. Bir daha
/// sessizce kapanmaması için yetki, zincir ve belge ayrı ayrı sabitleniyor.</para>
/// </summary>
[TestFixture]
public sealed class OrderProofEndpointTests : ApiTestBase
{
    /// <summary>1×1 saydam olmayan PNG — QuestPDF'in gerçekten çözebildiği bir görüntü.</summary>
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private Guid _orderId;
    private Guid _otherOrderId;
    private Guid _proofId;

    [SetUp]
    public async Task CreateProofAsync()
    {
        await WithDbAsync(async db =>
        {
            // Seed'in siparişleri kullanılıyor: sipariş kurmak yük, koli, durak ve takip
            // zincirinin tamamını kurmak demek ve bu testin sınadığı şey o değil.
            var orders = await db.Orders.IgnoreQueryFilters()
                .Where(o => o.CompanyId == ApiFixture.CompanyId)
                .OrderBy(o => o.Created)
                .Select(o => o.Id)
                .Take(2)
                .ToListAsync();

            Assert.That(orders, Is.Not.Empty, "seed sipariş kurmadıysa bu testler bir şey doğrulamıyor");

            _orderId = orders[0];

            // İkinci sipariş yoksa var olmayan bir kimlik: zincir testi için ikisi de
            // "bu siparişin kanıtı değil" anlamına geliyor.
            _otherOrderId = orders.Count > 1 ? orders[1] : Guid.CreateVersion7();

            var key = $"test-proof/{Guid.CreateVersion7():N}.png";

            // İçerik de şirkete bağlı (ICompanyScoped): kiracı süzgeci burada da işliyor ve
            // CompanyId verilmezse dosya yüklenmiş görünür ama indirilemez.
            var upload = FileUpload.Create(key, "image/png", Png);
            upload.CompanyId = ApiFixture.CompanyId;
            db.FileUploads.Add(upload);

            var file = StoredFile.Create("imza.png", "image/png", Png.Length, key, "database", "proof");
            file.CompanyId = ApiFixture.CompanyId;
            db.Files.Add(file);

            var proof = Proof.Create(
                _orderId, _orderId, "order", file.Id, "Kapıcıya teslim edildi",
                data: "{\"kind\":\"signature\"}");

            proof.CompanyId = ApiFixture.CompanyId;
            db.Proofs.Add(proof);

            await db.SaveChangesAsync();
            _proofId = proof.Id;
        });
    }

    [Test]
    public async Task Kimliksiz_istek_401_doner()
    {
        using var client = AnonymousClient();

        var response = await client.GetAsync($"/int/v1/orders/{_orderId}/proofs");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Yetkisiz_kullanici_403_alir()
    {
        // Kimliği var ama sipariş görme izni yok; kanıt teslimatın belgesi, açık kalmamalı.
        using var client = ClientWith(Permissions.FleetOpsListDriver);

        var response = await client.GetAsync($"/int/v1/orders/{_orderId}/proofs");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Kanit_listesi_imzayi_turuyle_donuyor()
    {
        using var client = ClientWith(Permissions.FleetOpsViewOrder);

        var response = await client.GetAsync($"/int/v1/orders/{_orderId}/proofs");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var proofs = await response.Content.ReadFromJsonAsync<List<ProofRow>>();
        var proof = proofs?.FirstOrDefault(p => p.Id == _proofId);

        Assert.That(proof, Is.Not.Null, "yüklenen kanıt listede yok");

        Assert.Multiple(() =>
        {
            // Tür jsonb alanından okunuyor; okunamazsa ekranda "Kanıt" yazardı ve imza ile
            // fotoğraf birbirinden ayırt edilemezdi.
            Assert.That(proof!.Kind, Is.EqualTo("signature"));
            Assert.That(proof.KindLabel, Is.EqualTo("İmza"));
            Assert.That(proof.Remarks, Is.EqualTo("Kapıcıya teslim edildi"));
            Assert.That(proof.FileId, Is.Not.Null);
        });
    }

    [Test]
    public async Task Kanit_dosyasi_siparis_uzerinden_iniyor()
    {
        // Dosya izni YOK: kanıt görmek için şirketin bütün dosya deposuna yetki
        // gerekmemeli, zincir sipariş → kanıt → dosya olarak doğrulanıyor.
        using var client = ClientWith(Permissions.FleetOpsViewOrder);

        var response = await client.GetAsync($"/int/v1/orders/{_orderId}/proofs/{_proofId}/file");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/png"));
        Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(Png));
    }

    [Test]
    public async Task Baska_siparisin_kaniti_bu_siparisten_inmiyor()
    {
        using var client = ClientWith(Permissions.FleetOpsViewOrder);

        var response = await client.GetAsync($"/int/v1/orders/{_otherOrderId}/proofs/{_proofId}/file");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound),
            "kanıt yalnızca kendi siparişi üzerinden inmeli");
    }

    [Test]
    public async Task Belge_pdf_olarak_uretiliyor()
    {
        using var client = ClientWith(Permissions.FleetOpsViewOrder);

        var response = await client.GetAsync($"/int/v1/orders/{_orderId}/proofs/pdf");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"));

        var pdf = await response.Content.ReadAsByteArrayAsync();

        Assert.Multiple(() =>
        {
            Assert.That(pdf.Take(4).ToArray(), Is.EqualTo("%PDF"u8.ToArray()), "PDF imzası yok");

            // Görüntü gömülemediğinde belge yine üretiliyor ama gözle görülür biçimde
            // küçük kalıyor; boyut, kanıtın gerçekten kâğıda girdiğinin en ucuz kanıtı.
            Assert.That(pdf.Length, Is.GreaterThan(2_000));
        });
    }

    private sealed record ProofRow(
        Guid Id, string PublicId, string Kind, string KindLabel,
        Guid? FileId, string? Remarks, DateTime? At);
}
