namespace Rota.Application.Common.Interfaces;

/// <summary>Yeteneğin türü — okuma mı, yazma mı.</summary>
public enum AiCapabilityKind
{
    /// <summary>
    /// Bağlam yeteneği: veri okur, modele "grounded context" sağlar. Yan etkisi yoktur,
    /// onay gerektirmez.
    /// </summary>
    Context = 0,

    /// <summary>
    /// Aksiyon yeteneği: sistemi değiştirir. Model bunu <b>öneremez ve doğrudan yürütemez</b> —
    /// yalnızca kullanıcı onayından sonra uygulanır.
    /// </summary>
    Action = 1,
}

/// <summary>Yetenek çalıştırma sonucu — <see cref="Data"/> modele giden JSON'dur.</summary>
public sealed record AiCapabilityResult(
    bool Success, string? Data = null, string? Summary = null, string? ErrorMessage = null)
{
    public static AiCapabilityResult Ok(string data, string? summary = null) => new(true, data, summary);
    public static AiCapabilityResult Failure(string message) => new(false, ErrorMessage: message);
}

/// <summary>Aksiyon yeteneğinin ne yapacağının insan-okunur önizlemesi.</summary>
public sealed record AiActionPreview(bool CanApply, string Summary, string? ErrorMessage = null);

/// <summary>
/// Copilot yeteneği. Her yetenek bir <see cref="RequiredPermission"/> taşır — kullanıcının o izni
/// yoksa yetenek <b>hiç çalıştırılmaz</b> ve verisi modele gitmez. Yetkilendirme, prompt'a
/// bırakılmayacak kadar kritik olduğu için kod tarafında zorlanır.
/// </summary>
public interface IAiCapability
{
    /// <summary>Benzersiz ad — <c>alan.eylem</c> biçiminde (ör. <c>order.count</c>).</summary>
    string Name { get; }

    AiCapabilityKind Kind { get; }

    /// <summary>Modele sunulan açıklama — yeteneğin ne döndürdüğünü/yaptığını anlatır.</summary>
    string Description { get; }

    /// <summary>Bu yeteneği kullanabilmek için gereken izin (<see cref="Security.Permissions"/>).</summary>
    string RequiredPermission { get; }

    /// <summary>
    /// Beklenen argümanların JSON şeması (aksiyon yetenekleri için). Modele bu şema verilir,
    /// böylece argümanları doğru biçimde önerir.
    /// </summary>
    string? ArgumentsSchema { get; }

    /// <summary>Bağlam yeteneğini çalıştırır ve modele verilecek veriyi döndürür.</summary>
    Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default);
}

/// <summary>
/// Aksiyon yeteneği: uygulanmadan önce önizlenebilir. Önizleme, kullanıcıya "tam olarak ne
/// olacak" sorusunun cevabını verir ve uygulanabilirliği doğrular (ör. sipariş hâlâ atanabilir mi).
/// </summary>
public interface IAiActionCapability : IAiCapability
{
    Task<AiActionPreview> PreviewAsync(string? argumentsJson, CancellationToken cancellationToken = default);

    /// <summary>Kullanıcı onayladıktan sonra çalışır.</summary>
    Task<AiCapabilityResult> ApplyAsync(string? argumentsJson, CancellationToken cancellationToken = default);
}

/// <summary>Kayıtlı yetenekleri izin kapsamına göre süzer.</summary>
public interface IAiCapabilityRegistry
{
    /// <summary>Tüm kayıtlı yetenekler.</summary>
    IReadOnlyList<IAiCapability> All { get; }

    /// <summary>Yeteneği adıyla bulur (izin kontrolü yapmaz).</summary>
    IAiCapability? Find(string name);

    /// <summary>
    /// Aktif kullanıcının izinlerine göre kullanılabilir yetenekler. Copilot yalnızca bunları
    /// modele tanıtır ve çalıştırır.
    /// </summary>
    IReadOnlyList<IAiCapability> AvailableFor(IEnumerable<string> permissions, AiCapabilityKind? kind = null);
}
