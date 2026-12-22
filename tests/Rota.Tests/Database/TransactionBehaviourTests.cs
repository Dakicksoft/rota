using EntityFramework.Exceptions.Common;
using Microsoft.EntityFrameworkCore;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// İşlem sınırının gerçekten geri aldığı.
///
/// <para><b>Neden bellek içi sağlayıcıda anlamsızdı:</b> <c>BeginTransactionAsync</c>
/// ilişkisel olmayan sağlayıcıda <c>NoOpTransactionScope</c> döndürüyor. Yani "mal kabul
/// atomik" diyen testler aslında hiçbir şey doğrulamıyordu — geri alınacak bir işlem
/// hiç açılmamıştı. Atomiklik ancak gerçek PostgreSQL'de sınanabilir.</para>
/// </summary>
[TestFixture]
public sealed class TransactionBehaviourTests : DatabaseTestBase
{
    [Test]
    public async Task Gercek_saglayicida_islem_kapsami_no_op_degil()
    {
        await using var db = NewContext();
        await using var scope = await db.BeginTransactionAsync();

        Assert.That(db.Database.CurrentTransaction, Is.Not.Null,
            "İlişkisel sağlayıcıda gerçek bir işlem açılmalı; no-op kapsam sessiz veri kaybı demek.");
    }

    [Test]
    public async Task Commit_edilmeyen_kapsam_geri_alinir()
    {
        var employeeId = Guid.NewGuid();

        await using (var db = NewContext())
        {
            await using var scope = await db.BeginTransactionAsync();

            db.Payslips.Add(NewPayslip(employeeId, 1));
            await db.SaveChangesAsync();

            // Commit yok: kapsam kapanırken rollback bekleniyor.
        }

        await using var verify = NewContext();
        Assert.That(await verify.Payslips.CountAsync(p => p.EmployeeId == employeeId), Is.Zero);
    }

    [Test]
    public async Task Commit_edilen_kapsam_kalici_olur()
    {
        var employeeId = Guid.NewGuid();

        await using (var db = NewContext())
        {
            await using var scope = await db.BeginTransactionAsync();

            db.Payslips.Add(NewPayslip(employeeId, 1));
            await db.SaveChangesAsync();
            await scope.CommitAsync();
        }

        await using var verify = NewContext();
        Assert.That(await verify.Payslips.CountAsync(p => p.EmployeeId == employeeId), Is.EqualTo(1));
    }

    [Test]
    public async Task Ic_ice_kapsam_distakini_erken_commit_etmez()
    {
        var employeeId = Guid.NewGuid();

        await using (var db = NewContext())
        {
            await using var outer = await db.BeginTransactionAsync();

            db.Payslips.Add(NewPayslip(employeeId, 1));
            await db.SaveChangesAsync();

            // İç kapsam no-op olmalı: commit'i de dispose'u da dıştakini etkilememeli.
            await using (var inner = await db.BeginTransactionAsync())
            {
                await inner.CommitAsync();
            }

            // Dış kapsam commit edilmeden kapanıyor → yazma geri alınmalı.
        }

        await using var verify = NewContext();
        Assert.That(await verify.Payslips.CountAsync(p => p.EmployeeId == employeeId), Is.Zero,
            "İç kapsamın commit'i dıştaki işlemi erken kapatmış — yarım iş kalıcı oldu.");
    }

    [Test]
    public async Task Ikinci_yazma_kisita_takilirsa_ilki_de_kalmaz()
    {
        var employeeId = Guid.NewGuid();

        await using (var db = NewContext())
        {
            await using var scope = await db.BeginTransactionAsync();

            db.Payslips.Add(NewPayslip(employeeId, 1));
            await db.SaveChangesAsync();

            // Aynı personel + aynı dönem: tekil kısıt ihlali.
            db.Payslips.Add(NewPayslip(employeeId, 1));
            await Assert.ThrowsAsync<UniqueConstraintException>(() => db.SaveChangesAsync());
        }

        await using var verify = NewContext();
        Assert.That(await verify.Payslips.CountAsync(p => p.EmployeeId == employeeId), Is.Zero,
            "Hata yolunda ilk yazma kalıcı olmuş — işlem yarıda kesilmiş demektir.");
    }

    [Test]
    public async Task Kapsam_disinda_yazma_kendi_basina_kalicidir()
    {
        var employeeId = Guid.NewGuid();

        await using (var db = NewContext())
        {
            // Kapsam açılmadan yazılan kayıt kendi örtük işleminde commit edilir;
            // bu davranış bozulursa "kapsam açmayı unutmak" sessiz veri kaybı olurdu.
            db.Payslips.Add(NewPayslip(employeeId, 2));
            await db.SaveChangesAsync();
        }

        await using var verify = NewContext();
        Assert.That(await verify.Payslips.CountAsync(p => p.EmployeeId == employeeId), Is.EqualTo(1));
    }

    private Payslip NewPayslip(Guid employeeId, int month)
    {
        var result = new Rota.Domain.People.PayrollResult(
            Gross: 5_000_000, SgkEmployee: 700_000, UnemploymentEmployee: 50_000,
            IncomeTaxBase: 4_250_000, IncomeTax: 637_500, StampDuty: 37_950,
            IncomeTaxExemption: 0, StampDutyExemption: 0, NetPay: 3_574_550,
            SgkEmployer: 1_037_500, UnemploymentEmployer: 100_000,
            TaxBaseBefore: 0, TaxBaseAfter: 4_250_000);

        var payslip = Payslip.Create(employeeId, 2026, month, result);
        payslip.CompanyId = CompanyId;
        return payslip;
    }
}
