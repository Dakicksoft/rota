using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;

namespace Rota.Tests.Api;

/// <summary>
/// Cari hesap uçları — HTTP boru hattından.
///
/// <para><b>Neden burası:</b> devir ve dekont uçları bu oturumda eklendi ve yalnızca elle
/// tarayıcıda denendi. Yönlendirme, model bağlama (<c>PartyKind</c> enum'u, <c>DateOnly</c>),
/// yetki ayrımı ve durum kodları hiç sınanmamıştı.</para>
/// </summary>
[TestFixture]
public sealed class CurrentAccountEndpointTests : ApiTestBase
{
    private Guid _customerId;

    [SetUp]
    public async Task CreateCustomerAsync()
    {
        var customer = Contact.Create($"Test Müşteri {Guid.NewGuid():N}"[..24], "customer");
        customer.CompanyId = ApiFixture.CompanyId;
        _customerId = customer.Id;

        await WithDbAsync(async db =>
        {
            db.Contacts.Add(customer);
            await db.SaveChangesAsync();
        });
    }

    [Test]
    public async Task Ekstre_yetkisiz_kullaniciya_kapali()
    {
        using var client = ClientWith(Permissions.FleetOpsListDriver);

        var response = await client.GetAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}?kind=Customer");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Ekstre_bos_cariyi_de_donduruyor()
    {
        using var client = ClientWith(Permissions.LedgerViewReport);

        var response = await client.GetAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}?kind=Customer");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var statement = await response.Content.ReadFromJsonAsync<StatementResponse>();

        Assert.That(statement, Is.Not.Null);
        Assert.That(statement!.ClosingBalance, Is.Zero);
        Assert.That(statement.Lines, Is.Empty);
    }

    [Test]
    public async Task Olmayan_taraf_404_doner()
    {
        using var client = ClientWith(Permissions.LedgerViewReport);

        var response = await client.GetAsync(
            $"/int/v1/ledger/current-accounts/{Guid.CreateVersion7()}?kind=Customer");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // ── Devir ───────────────────────────────────────────────────────────────

    [Test]
    public async Task Devir_yoksa_204_doner()
    {
        // Ekran bunu "devir tanımlı değil" diye okuyor; 404 dönseydi hata sayardı.
        using var client = ClientWith(Permissions.LedgerViewReport);

        var response = await client.GetAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}/opening?kind=Customer");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
    }

    [Test]
    public async Task Devir_kaydedilip_ekstreye_giriyor()
    {
        using var writer = ClientWith(Permissions.LedgerCreateJournal);
        using var reader = ClientWith(Permissions.LedgerViewReport);

        var saved = await writer.PutAsJsonAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}/opening",
            new { kind = "Customer", amount = 50_000_00L, asOf = "2026-01-01", notes = "Eski program" });

        Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var statement = await reader.GetFromJsonAsync<StatementResponse>(
            $"/int/v1/ledger/current-accounts/{_customerId}?kind=Customer&from=2026-01-01&to=2026-12-31");

        Assert.Multiple(() =>
        {
            Assert.That(statement!.ClosingBalance, Is.EqualTo(50_000_00));
            Assert.That(statement.Lines, Has.Count.EqualTo(1));
            Assert.That(statement.Lines[0].Description, Is.EqualTo("Devir"));
        });
    }

    [Test]
    public async Task Devir_okuma_izniyle_yazilamiyor()
    {
        // Devir bakiyeyi doğrudan değiştiriyor; rapor izni bunu vermemeli.
        using var client = ClientWith(Permissions.LedgerViewReport);

        var response = await client.PutAsJsonAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}/opening",
            new { kind = "Customer", amount = 1_000_00L, asOf = "2026-01-01" });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Sifir_devir_kaydi_kaldiriyor()
    {
        using var writer = ClientWith(Permissions.LedgerCreateJournal);

        await writer.PutAsJsonAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}/opening",
            new { kind = "Customer", amount = 25_000_00L, asOf = "2026-01-01" });

        await writer.PutAsJsonAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}/opening",
            new { kind = "Customer", amount = 0L, asOf = "2026-01-01" });

        using var reader = ClientWith(Permissions.LedgerViewReport);

        var response = await reader.GetAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}/opening?kind=Customer");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
    }

    // ── Dekont ──────────────────────────────────────────────────────────────

    [Test]
    public async Task Dekont_ekstreye_ve_yevmiyeye_giriyor()
    {
        using var writer = ClientWith(Permissions.LedgerCreateJournal);

        var created = await writer.PostAsJsonAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}/adjustments",
            new
            {
                kind = "Customer", amount = -5_000_00L, entryDate = "2026-08-15",
                description = "İade", counterAccountCode = "610",
            });

        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var reader = ClientWith(Permissions.LedgerViewReport);

        var statement = await reader.GetFromJsonAsync<StatementResponse>(
            $"/int/v1/ledger/current-accounts/{_customerId}?kind=Customer&from=2026-01-01&to=2026-12-31");

        Assert.That(statement!.ClosingBalance, Is.EqualTo(-5_000_00), "iade bakiyeyi düşürmeli");

        // Yardımcı defter büyük defterden ayrılmamalı: dekont yevmiye de üretiyor.
        await WithDbAsync(async db =>
        {
            var journals = await db.LedgerJournals.AsNoTracking()
                .Where(j => j.SourceType == "adjustment").CountAsync();

            Assert.That(journals, Is.GreaterThan(0), "dekont yevmiye üretmeli");
        });
    }

    [Test]
    public async Task Sifir_tutarli_dekont_reddediliyor()
    {
        using var client = ClientWith(Permissions.LedgerCreateJournal);

        var response = await client.PostAsJsonAsync(
            $"/int/v1/ledger/current-accounts/{_customerId}/adjustments",
            new
            {
                kind = "Customer", amount = 0L, entryDate = "2026-08-15",
                description = "Boş", counterAccountCode = "610",
            });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
    }

    private sealed record StatementResponse(
        Guid PartyId, string PartyName, long OpeningBalance, List<StatementLine> Lines,
        long TotalDebit, long TotalCredit, long ClosingBalance, string BalanceLabel);

    private sealed record StatementLine(
        DateOnly Date, string KindLabel, string DocumentNo, string Description,
        long Debit, long Credit, long RunningBalance);
}
