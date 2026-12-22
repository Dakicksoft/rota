using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Copilot görevinin yaşam döngüsü.</summary>
public enum AiTaskStatus
{
    /// <summary>Yetenekler çalıştırılıyor / model yanıtı bekleniyor.</summary>
    Running = 0,

    /// <summary>Yanıt hazır; önerilen aksiyon yoksa görev burada biter.</summary>
    Answered = 1,

    /// <summary>Bir aksiyon önerildi ve <b>kullanıcı onayı bekliyor</b>.</summary>
    AwaitingApproval = 2,

    /// <summary>Kullanıcı onayladı, aksiyon uygulandı.</summary>
    Applied = 3,

    /// <summary>Kullanıcı önerilen aksiyonu reddetti.</summary>
    Rejected = 4,

    /// <summary>Model/yetenek hatası.</summary>
    Failed = 5,
}

/// <summary>Görev adımının türü — denetim izinde ne yapıldığını ayırt eder.</summary>
public enum AiStepKind
{
    /// <summary>Okuma yeteneği çalıştırıldı (grounded context toplandı).</summary>
    Context = 0,

    /// <summary>Modele istek gönderildi.</summary>
    Model = 1,

    /// <summary>Yazma yeteneği uygulandı (kullanıcı onayından sonra).</summary>
    Action = 2,

    /// <summary>İzin yetersizliği nedeniyle yetenek atlandı.</summary>
    Denied = 3,
}

/// <summary>
/// Copilot sohbet oturumu (Fleetbase <c>ai_sessions</c> karşılığı). Bir kullanıcının bir konu
/// etrafındaki turlarını (<see cref="AiTask"/>) bir arada tutar.
/// </summary>
public sealed class AiSession : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Oturumu açan kullanıcı — copilot yalnızca bu kullanıcının izinleriyle çalışır.</summary>
    public Guid UserId { get; private set; }

    public string Title { get; private set; } = null!;
    public bool IsArchived { get; private set; }
    public DateTime? LastActivityAt { get; private set; }

    private AiSession() { }

    public static AiSession Create(Guid userId, string? title = null) =>
        new()
        {
            PublicId = PublicIdGenerator.New("ai_session"),
            UserId = userId,
            Title = string.IsNullOrWhiteSpace(title) ? "Yeni sohbet" : title.Trim(),
        };

    /// <summary>Başlık ilk soruyla otomatik oluşur; kullanıcı sonradan değiştirebilir.</summary>
    public void Rename(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Title = title.Trim();
    }

    public void Touch(DateTime at) => LastActivityAt = at;
    public void Archive() => IsArchived = true;
}

/// <summary>
/// Tek bir copilot turu: kullanıcının sorusu, modelin yanıtı ve (varsa) <b>önerilen aksiyon</b>.
///
/// <para><b>Temel güvenlik kararı:</b> model otonom olarak eylem yürütmez. Bir aksiyon önerdiğinde
/// görev <see cref="AiTaskStatus.AwaitingApproval"/> durumunda bekler; yalnızca kullanıcı onayladıktan
/// sonra uygulanır. Böylece her yazma işleminin arkasında insan iradesi ve denetim izi olur.</para>
/// </summary>
public sealed class AiTask : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid SessionId { get; private set; }
    public Guid UserId { get; private set; }

    public string Prompt { get; private set; } = null!;
    public string? Answer { get; private set; }
    public AiTaskStatus Status { get; private set; } = AiTaskStatus.Running;

    /// <summary>Önerilen aksiyonun yetenek adı (ör. <c>order.assign</c>) — yoksa salt bilgi turudur.</summary>
    public string? ProposedAction { get; private set; }

    /// <summary>Aksiyon parametreleri (jsonb) — onay ekranında kullanıcıya bu gösterilir.</summary>
    public string? ProposedArguments { get; private set; }

    /// <summary>Aksiyonun insan-okunur özeti ("3 siparişi Ali Vural'a ata").</summary>
    public string? ActionSummary { get; private set; }

    /// <summary>Uygulama sonucu (jsonb) — ne değiştiğinin kaydı.</summary>
    public string? ActionResult { get; private set; }

    public Guid? ApprovedByUserId { get; private set; }
    public DateTime? ApprovedAt { get; private set; }

    public string? Model { get; private set; }
    public int InputTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public string? ErrorMessage { get; private set; }

    private AiTask() { }

    public static AiTask Create(Guid sessionId, Guid userId, string prompt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);

        return new AiTask
        {
            PublicId = PublicIdGenerator.New("ai_task"),
            SessionId = sessionId,
            UserId = userId,
            Prompt = prompt.Trim(),
        };
    }

    /// <summary>Yanıtı kaydeder. Aksiyon önerilmişse görev onay bekler, aksi hâlde biter.</summary>
    public void SetAnswer(
        string answer, string? model, int inputTokens, int outputTokens,
        string? proposedAction = null, string? proposedArguments = null, string? actionSummary = null)
    {
        Answer = answer;
        Model = model;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        ProposedAction = proposedAction;
        ProposedArguments = proposedArguments;
        ActionSummary = actionSummary;
        Status = string.IsNullOrWhiteSpace(proposedAction)
            ? AiTaskStatus.Answered
            : AiTaskStatus.AwaitingApproval;
    }

    /// <summary>
    /// Onaylanıp uygulandı. Yalnızca onay bekleyen görev uygulanabilir — böylece aynı aksiyon
    /// iki kez yürütülemez.
    /// </summary>
    public bool Apply(Guid approvedByUserId, DateTime at, string? resultJson)
    {
        if (Status != AiTaskStatus.AwaitingApproval) return false;

        Status = AiTaskStatus.Applied;
        ApprovedByUserId = approvedByUserId;
        ApprovedAt = at;
        ActionResult = resultJson;
        return true;
    }

    public bool Reject(Guid userId, DateTime at)
    {
        if (Status != AiTaskStatus.AwaitingApproval) return false;

        Status = AiTaskStatus.Rejected;
        ApprovedByUserId = userId;
        ApprovedAt = at;
        return true;
    }

    public void Fail(string? reason)
    {
        Status = AiTaskStatus.Failed;
        ErrorMessage = reason?.Trim();
    }
}

/// <summary>
/// Görev adımı — copilot'un ne yaptığının denetim izi. Hangi yeteneğin çalıştığı, ne döndürdüğü,
/// izin yetersizliğinden neyin atlandığı ve model maliyeti burada durur.
/// </summary>
public sealed class AiTaskStep : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid TaskId { get; private set; }
    public int Sequence { get; private set; }
    public AiStepKind Kind { get; private set; }

    /// <summary>Yetenek adı (<c>order.count</c>) veya model adı.</summary>
    public string Name { get; private set; } = null!;

    /// <summary>Çağrı girdisi (jsonb).</summary>
    public string? Input { get; private set; }

    /// <summary>Çağrı çıktısı (jsonb) — modele giden grounded context'in aynısı.</summary>
    public string? Output { get; private set; }

    public bool Success { get; private set; } = true;
    public string? Message { get; private set; }
    public int DurationMs { get; private set; }

    private AiTaskStep() { }

    public static AiTaskStep Create(
        Guid taskId, int sequence, AiStepKind kind, string name,
        string? input = null, string? output = null, bool success = true,
        string? message = null, int durationMs = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new AiTaskStep
        {
            TaskId = taskId,
            Sequence = sequence,
            Kind = kind,
            Name = name.Trim(),
            Input = input,
            Output = output,
            Success = success,
            Message = message?.Trim(),
            DurationMs = durationMs,
        };
    }
}
