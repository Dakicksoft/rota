using Rota.Domain.Entities;
using Rota.Domain.People;

namespace Rota.Application.Common.Interfaces;

/// <summary>İşten ayrılışın mali sonucu.</summary>
/// <param name="Severance">Kıdem tazminatı; hak edilmediyse sıfır.</param>
/// <param name="Notice">İhbar tazminatı; işveren ihbar süresini kullandırırsa ödenmez.</param>
public sealed record TerminationSettlement(
    Guid EmployeeId, string FullName, DateOnly HiredOn, DateOnly TerminatedOn,
    SeveranceResult Severance, NoticePayResult Notice, long UnusedLeaveDays, long UnusedLeavePay)
{
    /// <summary>Toplam brüt ödeme: kıdem + ihbar + kullanılmayan izin ücreti.</summary>
    public long TotalGross => Severance.Gross + Notice.Gross + UnusedLeavePay;
}

/// <summary>
/// Resmî tatil takvimi.
///
/// <para><b>Neden gerekli:</b> izin gün sayısı yalnızca hafta sonlarını atlıyordu. Resmî
/// tatile denk gelen izin günü çalışanın hakkından düşülmemeli; düşülürse çalışan her
/// bayramda birkaç gün izin hakkı kaybeder.</para>
/// </summary>
public interface IHolidayService
{
    Task<IReadOnlyList<PublicHoliday>> ListAsync(int year, CancellationToken ct = default);

    /// <summary>
    /// Bir yılın tarihi sabit ulusal bayramlarını kurar (idempotent). Dinî bayramlar
    /// hicrî takvime bağlı olduğu için <b>kurulmaz</b>; tahmin edilen bir tarih yanlış
    /// izin hesabı üretir, elle girilmeleri gerekir.
    /// </summary>
    Task<int> SeedNationalAsync(int year, CancellationToken ct = default);

    Task<PublicHoliday> UpsertAsync(
        DateOnly date, string name, HolidayKind kind = HolidayKind.Religious,
        bool isHalfDay = false, CancellationToken ct = default);

    Task<bool> DeleteAsync(Guid holidayId, CancellationToken ct = default);

    /// <summary>Aralıktaki iş günü sayısı — hafta sonu ve tatiller düşülmüş.</summary>
    Task<int> WorkingDaysAsync(DateOnly startsOn, DateOnly endsOn, CancellationToken ct = default);
}

/// <summary>
/// İşten ayrılış hesabı ve MUHSGK veri seti.
///
/// <para>Kıdem tavanı gibi yıla göre değişen değerler bordro parametrelerinden gelir;
/// koda gömülmez.</para>
/// </summary>
public interface ITerminationService
{
    /// <summary>
    /// Ayrılış hesabını önizler; kayıt yazmaz. Personel henüz ayrılmamışsa verilen
    /// tarih varsayılır — teklif aşamasında "bu kişinin maliyeti ne" sorusu için.
    /// </summary>
    Task<TerminationSettlement?> PreviewAsync(
        Guid employeeId, DateOnly terminatedOn, long monthlyBenefits = 0,
        bool payNotice = true, CancellationToken ct = default);

    /// <summary>Bir dönemin MUHSGK veri seti; bordrolardan üretilir.</summary>
    Task<MuhsgkDeclaration?> BuildMuhsgkAsync(int year, int month, CancellationToken ct = default);
}
