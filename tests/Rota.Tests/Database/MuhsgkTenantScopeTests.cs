using Microsoft.Extensions.Options;
using Rota.Domain.Entities;
using Rota.Domain.People;
using Rota.Infrastructure.EInvoice;
using Rota.Infrastructure.People;

namespace Rota.Tests.Database;

/// <summary>
/// MUHSGK beyannamesi yalnız kendi personelini içermeli.
///
/// <para><b>Neden ayrı test:</b> personel adları çekilirken kiracı süzgeci atlanıyor —
/// çıkışı yapılan personel yumuşak silinir ama bordrosu durur, adı beyannameye yazılmalı.
/// Atlanan süzgeç yumuşak silmeyi ve kiracıyı <i>birlikte</i> kaldırdığı için, kapsam
/// elle geri konmazsa başka bir şirketin personeli de eşleşebilir. SGK'ya yanlış kişi
/// bildirmek düzeltmesi pahalı bir hatadır.</para>
/// </summary>
[TestFixture]
public sealed class MuhsgkTenantScopeTests
{
    private Guid _first;
    private Guid _second;

    [SetUp]
    public void PrepareTenants()
    {
        PostgresFixture.RequireDatabase();

        _first = Guid.NewGuid();
        _second = Guid.NewGuid();
    }

    [Test]
    public async Task Beyanname_baska_sirketin_personelini_icermez()
    {
        var mine = await SeedEmployeeWithPayslipAsync(_first, "Yıldız Sürücü", "11111111110");
        await SeedEmployeeWithPayslipAsync(_second, "Rakip Sürücü", "22222222220");

        var declaration = await ServiceFor(_first).BuildMuhsgkAsync(2026, 4);

        Assert.That(declaration, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(declaration!.Lines, Has.Count.EqualTo(1),
                "Beyannameye başka şirketin bordrosu karışmış.");
            Assert.That(declaration.Lines[0].FullName, Is.EqualTo("Yıldız Sürücü"));
            Assert.That(declaration.Lines[0].NationalId, Is.EqualTo(mine.NationalId));
        });
    }

    [Test]
    public async Task Cikisi_yapilan_personelin_adi_beyannamede_kalir()
    {
        var employee = await SeedEmployeeWithPayslipAsync(_first, "Ayrılan Sürücü", "11111111110");

        await using (var db = PostgresFixture.CreateContext(_first))
        {
            // Yumuşak silme: personel listeden düşer, bordrosu durur. Üretimde bunu
            // AuditableEntityInterceptor Remove'u Modified'a çevirerek yapıyor; o
            // interceptor uygulamanın denetim grafiğine bağlı olduğu için bu katmanda
            // yok, işaretleme burada elle yapılıyor.
            var tracked = await db.Employees.FindAsync(employee.Id);
            tracked!.Deleted = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
            await db.SaveChangesAsync();
        }

        var declaration = await ServiceFor(_first).BuildMuhsgkAsync(2026, 4);

        Assert.That(declaration, Is.Not.Null);
        Assert.That(declaration!.Lines[0].FullName, Is.EqualTo("Ayrılan Sürücü"),
            "Çıkışı yapılan personel beyannamede adsız kalmış.");
    }

    // ── Kurulum ─────────────────────────────────────────────────────────────

    private static async Task<Employee> SeedEmployeeWithPayslipAsync(
        Guid companyId, string fullName, string nationalId)
    {
        await using var db = PostgresFixture.CreateContext(companyId);

        var employee = Employee.Create(
            $"PER-{nationalId[..4]}", fullName, new DateOnly(2024, 1, 15), 5_000_000,
            nationalId: nationalId);

        employee.CompanyId = companyId;
        db.Employees.Add(employee);

        var payslip = Payslip.Create(employee.Id, 2026, 4, new PayrollResult(
            Gross: 5_000_000, SgkEmployee: 700_000, UnemploymentEmployee: 50_000,
            IncomeTaxBase: 4_250_000, IncomeTax: 637_500, StampDuty: 37_950,
            IncomeTaxExemption: 0, StampDutyExemption: 0, NetPay: 3_574_550,
            SgkEmployer: 1_037_500, UnemploymentEmployer: 100_000,
            TaxBaseBefore: 0, TaxBaseAfter: 4_250_000));

        payslip.CompanyId = companyId;
        db.Payslips.Add(payslip);

        await db.SaveChangesAsync();
        return employee;
    }

    // MUHSGK yolu personel servisine hiç dokunmuyor; bağımlılık yalnız yapıcıda duruyor.
    // Onlarca üyeyi fırlatan bir sahte yazmak testin okunurluğunu düşürürdü — yol o
    // bağımlılığı kullanmaya başlarsa test NullReferenceException ile bunu söyler.
    private static TerminationService ServiceFor(Guid companyId) => new(
        PostgresFixture.CreateContext(companyId),
        null!,
        Options.Create(new EInvoiceSettings { Vkn = "1234567808", Title = "Rota Lojistik" }));
}
