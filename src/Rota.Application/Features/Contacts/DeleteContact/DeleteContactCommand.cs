using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Contacts.DeleteContact;

/// <summary>Silme sonucu: bulunamadı, engellendi ya da silindi.</summary>
public sealed record DeleteContactResult(bool Found, bool Deleted, string? Error = null)
{
    public static readonly DeleteContactResult NotFound = new(false, false);
    public static DeleteContactResult Blocked(string error) => new(true, false, error);
    public static readonly DeleteContactResult Ok = new(true, true);
}

public sealed record DeleteContactCommand(Guid Id) : IRequest<DeleteContactResult>;

/// <summary>
/// Kişiyi siler — yalnızca ticari geçmişi yoksa.
///
/// <para>Silme yumuşak, yani satır duruyor; ama global süzgeç onu gizlediği için kişiyi
/// müşteri olarak taşıyan sipariş ve faturalar ekranda <b>adı boş</b> görünmeye başlar.
/// Faturada müşteri adının kaybolması muhasebe açısından sıradan bir görüntü sorunu değil,
/// o yüzden geçmişi olan kişi silinmiyor.</para>
///
/// <para><c>Order.CustomerId</c> çok biçimli (contact | vendor) ve yabancı anahtar değil;
/// veritabanı bu bağı korumuyor, kontrol bu yüzden burada.</para>
///
/// <para>Müşteri portalı hesabı ayrı bir engel: hesap kalsaydı müşteri giriş yapabilir ama
/// arkasındaki kişi hiçbir ekranda görünmezdi.</para>
/// </summary>
internal sealed class DeleteContactHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteContactCommand, DeleteContactResult>
{
    public async ValueTask<DeleteContactResult> Handle(DeleteContactCommand request, CancellationToken cancellationToken)
    {
        var contact = await db.Contacts.FirstOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (contact is null)
            return DeleteContactResult.NotFound;

        var id = request.Id;

        var referanslar = new (string Ad, int Adet)[]
        {
            ("sipariş", await db.Orders.CountAsync(o => o.CustomerId == id, cancellationToken)),
            ("fatura", await db.LedgerInvoices.CountAsync(i => i.CustomerId == id, cancellationToken)),
            ("teklif", await db.Quotations.CountAsync(q => q.CustomerId == id, cancellationToken)),
        };

        var engelleyen = referanslar.Where(r => r.Adet > 0).ToList();
        if (engelleyen.Count > 0)
        {
            var detay = string.Join(", ", engelleyen.Select(r => $"{r.Adet} {r.Ad}"));
            return DeleteContactResult.Blocked(
                $"Bu kişinin ticari geçmişi var ({detay}), silinemez. "
                + "Artık çalışmıyorsanız pasife alın — geçmiş belgelerde adı görünmeye devam eder.");
        }

        var hesapVar = await db.CustomerAccounts.AnyAsync(a => a.ContactId == id, cancellationToken);
        if (hesapVar)
            return DeleteContactResult.Blocked(
                "Bu kişinin müşteri portalı hesabı var, silinemez. Önce hesabı kapatın.");

        db.Contacts.Remove(contact);
        await db.SaveChangesAsync(cancellationToken);
        return DeleteContactResult.Ok;
    }
}
