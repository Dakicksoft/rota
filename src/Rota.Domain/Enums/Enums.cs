// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Rota.Domain.Enums;

public enum ProcessState { Pending, Queued, Finished, Failed }

// ─── LLM ─────────────────────────────────────────────────────────────────────

/// <summary>Desteklenen LLM sağlayıcıları.</summary>
public enum LLMProvider
{
    OpenAI = 0,
    Anthropic = 1,
    Google = 2
}

// ─── Alarm ───────────────────────────────────────────────────────────────────

/// <summary>
/// Operasyon alarm türleri. Her tür farklı bir tetikleyici koşula karşılık gelir.
/// </summary>
public enum AlertType
{
    OrderDelayed = 0,        // Sipariş planlanan saatte teslim edilmedi
    OrderUnassigned = 1,     // Sipariş belirlenen süredir sürücüye atanmadı
    DriverOffline = 2,       // Görevdeki sürücü konum göndermeyi kesti
    GeofenceBreach = 3,      // Araç tanımlı hizmet alanının dışına çıktı
    MaintenanceDue = 4,      // Araç bakım zamanı geldi
    InvoiceOverdue = 5,      // Fatura vadesi geçti, tahsilat yapılmadı
}

// ─── Rapor ───────────────────────────────────────────────────────────────────

/// <summary>İndirilebilir rapor formatları.</summary>
public enum ReportFormat
{
    PDF = 0,
    Excel = 1,
    Json = 2
}

/// <summary>Kullanıcı geri bildiriminin türü.</summary>
public enum FeedbackType
{
    /// <summary>Öneri — ürünü iyileştirecek bir fikir.</summary>
    Suggestion = 0,

    /// <summary>İstek — yeni bir özellik veya değişiklik talebi.</summary>
    Request = 1,

    /// <summary>Hata bildirimi — çalışmayan veya yanlış davranan bir şey.</summary>
    BugReport = 2,

    /// <summary>Diğer — yukarıdakilere girmeyen her şey.</summary>
    Other = 3
}

/// <summary>Geri bildirimin ekip tarafındaki durumu.</summary>
public enum FeedbackStatus
{
    /// <summary>Yeni gönderildi, henüz incelenmedi.</summary>
    New = 0,

    /// <summary>Ekip tarafından inceleniyor.</summary>
    InReview = 1,

    /// <summary>Çözüldü / kapatıldı.</summary>
    Resolved = 2
}
