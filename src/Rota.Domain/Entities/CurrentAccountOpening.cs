using Rota.Domain.Common;
using Rota.Domain.Ledger;

namespace Rota.Domain.Entities;

/// <summary>
/// Cari hesap devri — başka bir programdan geçilirken taşınan açılış bakiyesi.
///
/// <para><b>Neden gerekli:</b> ekstre açılış bakiyesini yalnızca sistemdeki hareketlerden
/// hesaplıyordu. Rota'ya geçen şirketin eski borç ve alacakları burada olmadığı için her
/// cari sıfırdan başlıyor, müşteriye "borcunuz yok" diyen bir ekstre çıkıyordu.</para>
///
/// <para><b>Neden tek satır:</b> devir bir belge değil, eski sistemden gelen net bir
/// rakamdır; arkasındaki fatura kırılımı orada kaldı. Bu yüzden taraf başına tek kayıt
/// tutuluyor ve yeniden girildiğinde üzerine yazılıyor — ikinci bir devir eklemek bakiyeyi
/// sessizce ikiye katlardı.</para>
///
/// <para><b>Neden yerel para:</b> devir farklı kurlardaki belgelerin netidir, tek bir
/// dövizle ifade edilemez. Tutar yerel para biriminde saklanır; kur çevrimi eski sistemde
/// yapılmış sayılır.</para>
/// </summary>
public sealed class CurrentAccountOpening : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid PartyId { get; private set; }
    public PartyKind Kind { get; private set; }

    /// <summary>
    /// Devir tutarı (kuruş, yerel para). <b>İşaret muhasebe kuralıdır:</b> pozitif borç
    /// bakiye (taraf bize borçlu), negatif alacak bakiye (biz borçluyuz). Müşteride de
    /// tedarikçide de aynı kural geçerli — işareti taraf tipine göre çevirmek ekstreyi
    /// defterle uyumsuz hâle getirirdi.
    /// </summary>
    public long Amount { get; private set; }

    /// <summary>Devrin geçerli olduğu tarih; bu tarihten önceki hareketler sistemde yok.</summary>
    public DateOnly AsOf { get; private set; }

    public string? Notes { get; private set; }

    private CurrentAccountOpening() { }

    public static CurrentAccountOpening Create(
        Guid partyId, PartyKind kind, long amount, DateOnly asOf, string? notes = null) =>
        new()
        {
            PartyId = partyId,
            Kind = kind,
            Amount = amount,
            AsOf = asOf,
            Notes = notes?.Trim(),
        };

    /// <summary>Devri günceller — yanlış girilen açılış düzeltilebilmeli.</summary>
    public void Update(long amount, DateOnly asOf, string? notes = null)
    {
        Amount = amount;
        AsOf = asOf;
        Notes = notes?.Trim();
    }

    /// <summary>
    /// Ekstreye giren hareket karşılığı. Devir de bir hareket olarak akıyor: böylece
    /// yürüyen bakiye, dönem süzgeci ve açılış hesabı ayrı bir kural yazmadan çalışıyor.
    /// </summary>
    public StatementMovement ToMovement() => new(
        AsOf, StatementMovementKind.Opening, "—", "Devir",
        Debit: Amount > 0 ? Amount : 0,
        Credit: Amount < 0 ? -Amount : 0,
        Id, "opening");
}
