using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Bir değerlendirme turunun sonucu.</summary>
public sealed record AlertEvaluationResult(
    int RulesEvaluated, int IncidentsCreated, int Suppressed, int AutoResolved,
    IReadOnlyList<string> Notes)
{
    public static AlertEvaluationResult None { get; } = new(0, 0, 0, 0, []);
}

/// <summary>
/// Uyarı motoru: aktif kuralları veriye karşı değerlendirir, eşiği aşan durumlar için
/// olay (incident) açar, koşulu geçenleri kapatır.
///
/// <para>Periyodik çalışır — olay bazlı tetikleme "sipariş gecikti" gibi <b>zamanın
/// geçmesiyle</b> doğan koşulları yakalayamaz: kimse bir şey yapmadığı için gecikme
/// olur.</para>
/// </summary>
public interface IAlertEngine
{
    /// <summary>Tek şirketin kurallarını değerlendirir.</summary>
    Task<AlertEvaluationResult> EvaluateCompanyAsync(Guid companyId, CancellationToken ct = default);

    /// <summary>Tüm şirketleri sırayla değerlendirir — arka plan işinin girişi.</summary>
    Task<AlertEvaluationResult> EvaluateAllAsync(CancellationToken ct = default);

    /// <summary>Şirkete varsayılan kural setini kurar; zaten var olan tipleri atlar.</summary>
    Task<int> EnsureDefaultRulesAsync(Guid companyId, CancellationToken ct = default);
}
