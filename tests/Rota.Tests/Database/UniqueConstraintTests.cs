using EntityFramework.Exceptions.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Api.ExceptionHandlers;
using Rota.Domain.Entities;
using Rota.Domain.People;

namespace Rota.Tests.Database;

/// <summary>
/// Tekil kısıtların gerçekten çift kaydı reddettiği ve reddin istemciye 400 olarak
/// döndüğü. Bellek içi sağlayıcı ikisini de yapmıyordu: kısıt uygulanmıyor, dolayısıyla
/// <c>UniqueConstraintException</c> hiç doğmuyor, dolayısıyla 400 yolu hiç yürünmüyordu.
/// </summary>
[TestFixture]
public sealed class UniqueConstraintTests : DatabaseTestBase
{
    [Test]
    public async Task Ayni_personele_ayni_donem_ikinci_bordro_yazilamaz()
    {
        var employeeId = Guid.NewGuid();

        await using var db = NewContext();

        db.Payslips.Add(NewPayslip(employeeId));
        await db.SaveChangesAsync();

        db.Payslips.Add(NewPayslip(employeeId));
        await Assert.ThrowsAsync<UniqueConstraintException>(() => db.SaveChangesAsync());
    }

    [Test]
    public async Task Ayni_ekstre_satiri_iki_kez_yuklenemez()
    {
        var accountId = Guid.NewGuid();

        await using var db = NewContext();

        db.BankTransactions.Add(NewTransaction(accountId));
        await db.SaveChangesAsync();

        // Parmak izi (hesap + tarih + tutar + açıklama) aynı; ekstre yeniden yüklenmiş.
        db.BankTransactions.Add(NewTransaction(accountId));
        await Assert.ThrowsAsync<UniqueConstraintException>(() => db.SaveChangesAsync());
    }

    [Test]
    public async Task Bir_sirketin_tur_yil_sayaci_tektir()
    {
        await using var db = NewContext();

        db.NumberSequences.Add(NewSequence());
        await db.SaveChangesAsync();

        // İkinci sayaç satırı, iki sayacın birbirinden habersiz aynı numarayı üretmesi
        // demek olurdu — mükerrer belge numarası.
        db.NumberSequences.Add(NewSequence());
        await Assert.ThrowsAsync<UniqueConstraintException>(() => db.SaveChangesAsync());
    }

    [Test]
    public async Task Ayni_teklif_numarasi_ayni_surumle_iki_kez_yazilamaz()
    {
        await using var db = NewContext();

        db.Quotations.Add(NewQuotation());
        await db.SaveChangesAsync();

        db.Quotations.Add(NewQuotation());
        await Assert.ThrowsAsync<UniqueConstraintException>(() => db.SaveChangesAsync());
    }

    [Test]
    public async Task Ayni_teklif_numarasinin_farkli_surumu_yazilabilir()
    {
        await using var db = NewContext();

        var first = NewQuotation();
        db.Quotations.Add(first);
        await db.SaveChangesAsync();

        // Revizyon zincirinin dayandığı nokta: numara sürümler boyunca korunuyor.
        var revision = first.CreateRevision(
            DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today).AddDays(30));
        db.Quotations.Add(revision);
        await Assert.DoesNotThrowAsync(() => db.SaveChangesAsync());
    }

    [Test]
    public async Task Tekil_kisit_ihlali_istemciye_400_doner()
    {
        await using var db = NewContext();

        db.NumberSequences.Add(NewSequence());
        await db.SaveChangesAsync();
        db.NumberSequences.Add(NewSequence());

        var exception = await Assert.ThrowsAsync<UniqueConstraintException>(() => db.SaveChangesAsync())!;

        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/int/v1/test";
        context.Response.Body = new MemoryStream();

        var handler = new ProblemExceptionHandler(
            new StubProblemDetailsService(), NullLogger<ProblemExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.True, "İşleyici tekil kısıt ihlalini üstlenmeli.");
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        });
    }

    // ── Kurulum yardımcıları ────────────────────────────────────────────────

    private Payslip NewPayslip(Guid employeeId)
    {
        var result = new PayrollResult(
            Gross: 5_000_000, SgkEmployee: 700_000, UnemploymentEmployee: 50_000,
            IncomeTaxBase: 4_250_000, IncomeTax: 637_500, StampDuty: 37_950,
            IncomeTaxExemption: 0, StampDutyExemption: 0, NetPay: 3_574_550,
            SgkEmployer: 1_037_500, UnemploymentEmployer: 100_000,
            TaxBaseBefore: 0, TaxBaseAfter: 4_250_000);

        var payslip = Payslip.Create(employeeId, 2026, 3, result);
        payslip.CompanyId = CompanyId;
        return payslip;
    }

    private BankTransaction NewTransaction(Guid accountId)
    {
        var transaction = BankTransaction.Create(
            accountId, new DateOnly(2026, 3, 14), "EFT — Yıldız Lojistik", 1_250_000);

        transaction.CompanyId = CompanyId;
        return transaction;
    }

    private NumberSequence NewSequence()
    {
        var sequence = NumberSequence.Create(NumberSequenceKinds.Journal, 2026);
        sequence.CompanyId = CompanyId;
        return sequence;
    }

    private Quotation NewQuotation()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);

        var quotation = Quotation.Create(
            "TKF-2026-0001", Guid.NewGuid(), "Yıldız Lojistik", "İstanbul–Ankara parsiyel",
            today, today.AddDays(30));

        quotation.CompanyId = CompanyId;
        return quotation;
    }

    /// <summary>
    /// Gerçek <c>IProblemDetailsService</c> DI'a bağlı; testte tek ilgilendiğimiz
    /// durum kodunun yanıta yazılmış olması.
    /// </summary>
    private sealed class StubProblemDetailsService : IProblemDetailsService
    {
        public ValueTask WriteAsync(ProblemDetailsContext context) => ValueTask.CompletedTask;

        // İşleyici dönüş değerini buradan alıyor; varsayılan gerçekleme yazacak bir
        // ProblemDetailsWriter bulamayıp false döndürüyor.
        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context) => ValueTask.FromResult(true);
    }
}
