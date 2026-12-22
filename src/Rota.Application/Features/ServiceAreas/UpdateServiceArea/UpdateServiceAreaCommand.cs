using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.ServiceAreas.UpdateServiceArea;

/// <summary>
/// Hizmet alanının adını ve renklerini günceller.
///
/// <para><b>Sınır bu uçta değiştirilmiyor.</b> Sınır harita üzerinde çizilen bir çokgen,
/// forma yazılan bir alan değil. Aynı isteğe konsaydı adı düzelten bir kaydetme, gövdede
/// sınır olmadığı için onu da temizler ve alan hiçbir noktayı kapsamaz hâle gelirdi —
/// bölgeye göre çalışan fiyatlandırma ve filo ataması sessizce boşa düşerdi. Sınır çizimi
/// kendi ucunda kalıyor.</para>
///
/// <para><b>Tür ve ülke de yok:</b> varlık bu ikisi için bir davranış sunmuyor (yalnızca
/// <c>Rename</c> ve <c>SetColors</c> var). İstekte kabul edilip sessizce yok sayılmaları,
/// kaydettiğini sanan kullanıcı için düzenlemenin hiç olmamasından kötü olurdu.</para>
/// </summary>
public sealed record UpdateServiceAreaCommand(
    Guid Id, string Name, string? Color, string? StrokeColor)
    : IRequest<bool>, IRequiresValidation;

public sealed class UpdateServiceAreaValidator : AbstractValidator<UpdateServiceAreaCommand>
{
    public UpdateServiceAreaValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Bölge adı zorunludur.").MaximumLength(256);
    }
}

internal sealed class UpdateServiceAreaHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateServiceAreaCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateServiceAreaCommand request, CancellationToken cancellationToken)
    {
        var area = await db.ServiceAreas.FirstOrDefaultAsync(a => a.Id == request.Id, cancellationToken);
        if (area is null) return false;

        area.Rename(request.Name);
        area.SetColors(request.Color, request.StrokeColor);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
