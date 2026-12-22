using Rota.Domain.Entities;

namespace Rota.Domain.Compliance;

/// <summary>Tek bir belgenin uygunluk durumu.</summary>
public enum DocumentState
{
    /// <summary>Geçerli.</summary>
    Valid = 0,

    /// <summary>Geçerli ama süresi yaklaşıyor.</summary>
    ExpiringSoon = 1,

    /// <summary>Süresi dolmuş.</summary>
    Expired = 2,

    /// <summary>Hiç girilmemiş.</summary>
    Missing = 3,
}

/// <summary>Bir belgenin uygunluk özeti.</summary>
/// <param name="DaysToExpiry">Süresiz belgede null; dolmuşsa eksi.</param>
public sealed record DocumentStatus(
    ComplianceDocumentType Type, DocumentState State, bool IsBlocking,
    DateOnly? ExpiresOn, int? DaysToExpiry, string? DocumentNumber)
{
    public string Label => ComplianceDocument.Label(Type);

    /// <summary>Bu belge seferi durdurur mu.</summary>
    public bool Blocks => IsBlocking && State is DocumentState.Expired or DocumentState.Missing;
}

/// <summary>
/// Bir araç ya da sürücünün yola çıkabilirlik değerlendirmesi.
/// </summary>
public sealed record ReadinessCheck(
    DocumentHolderType HolderType, Guid HolderId, string HolderName,
    IReadOnlyList<DocumentStatus> Documents)
{
    /// <summary>Seferi durduran belgeler.</summary>
    public IReadOnlyList<DocumentStatus> Blocking => Documents.Where(d => d.Blocks).ToList();

    /// <summary>Süresi yaklaşan belgeler — durdurmaz ama uyarır.</summary>
    public IReadOnlyList<DocumentStatus> Warnings =>
        Documents.Where(d => d.State == DocumentState.ExpiringSoon).ToList();

    public bool IsReady => Blocking.Count == 0;

    /// <summary>Engelin insan-okunur özeti; engel yoksa null.</summary>
    public string? Reason => Blocking.Count == 0
        ? null
        : $"{HolderName}: " + string.Join(", ", Blocking.Select(d =>
            d.State == DocumentState.Missing
                ? $"{d.Label} girilmemiş"
                : $"{d.Label} {d.ExpiresOn:dd.MM.yyyy} tarihinde doldu"));
}

/// <summary>
/// Sefer öncesi uygunluk değerlendirmesi — saf, yan-etkisiz.
///
/// <para><b>Neden ayrı bir motor:</b> "belge var mı" sorusu göründüğünden karmaşık.
/// Belgenin yokluğu ile süresinin dolması ayrı durumlardır ama sonucu aynıdır: araç
/// yola çıkamaz. Kasko gibi bazı belgelerin yokluğu ise seferi durdurmaz. Süresi
/// yaklaşan belge de durdurmaz, ama görülmezse bir hafta sonra durdurur — bu yüzden
/// uyarı ayrı bir liste olarak döner.</para>
/// </summary>
public static class DispatchReadiness
{
    /// <summary>Bu kadar gün kalınca uyarı verilir.</summary>
    public const int DefaultWarningDays = 30;

    /// <summary>
    /// Bir sahibin belgelerini değerlendirir.
    /// </summary>
    /// <param name="documents">Sahibe ait belgeler; arşivlenmişler dışarıda bırakılır.</param>
    /// <param name="requiredTypes">
    /// Aranacak belge türleri. Verilmezse yalnızca sefer durduran türler aranır —
    /// ADR gibi yalnızca belirli yüklerde gereken belgeler her seferde sorulmaz.
    /// </param>
    public static ReadinessCheck Evaluate(
        DocumentHolderType holderType, Guid holderId, string holderName,
        IReadOnlyList<ComplianceDocument> documents, DateOnly today,
        IReadOnlyList<ComplianceDocumentType>? requiredTypes = null,
        int warningDays = DefaultWarningDays)
    {
        var types = requiredTypes
            ?? ComplianceDocument.TypesFor(holderType)
                .Where(ComplianceDocument.IsBlocking)
                .ToList();

        var active = documents.Where(d => !d.IsArchived && d.HolderId == holderId).ToList();
        var statuses = new List<DocumentStatus>();

        foreach (var type in types)
        {
            // Aynı türden birden çok belge olabilir (yenileme); en geç bitenli olan geçerlidir.
            var newest = active
                .Where(d => d.Type == type)
                .OrderByDescending(d => d.ExpiresOn ?? DateOnly.MaxValue)
                .ThenByDescending(d => d.IssuedOn)
                .FirstOrDefault();

            if (newest is null)
            {
                statuses.Add(new DocumentStatus(
                    type, DocumentState.Missing, ComplianceDocument.IsBlocking(type), null, null, null));

                continue;
            }

            var days = newest.DaysToExpiry(today);

            var state = newest.IsValidOn(today)
                ? days is { } remaining && remaining <= warningDays
                    ? DocumentState.ExpiringSoon
                    : DocumentState.Valid
                : DocumentState.Expired;

            statuses.Add(new DocumentStatus(
                type, state, ComplianceDocument.IsBlocking(type),
                newest.ExpiresOn, days, newest.DocumentNumber));
        }

        return new ReadinessCheck(holderType, holderId, holderName, statuses);
    }

    /// <summary>
    /// Araç ve sürücünün birlikte değerlendirilmesi. Sefer ikisine birden bağlıdır:
    /// biri uygun değilse sefer başlamaz.
    /// </summary>
    public static (bool IsReady, IReadOnlyList<string> Reasons) Combine(
        params ReadinessCheck?[] checks)
    {
        var reasons = checks
            .Where(c => c is not null)
            .Select(c => c!.Reason)
            .Where(r => r is not null)
            .Select(r => r!)
            .ToList();

        return (reasons.Count == 0, reasons);
    }

    public static string Label(DocumentState state) => state switch
    {
        DocumentState.Valid => "Geçerli",
        DocumentState.ExpiringSoon => "Süresi yaklaşıyor",
        DocumentState.Expired => "Süresi doldu",
        DocumentState.Missing => "Girilmemiş",
        _ => state.ToString(),
    };
}
