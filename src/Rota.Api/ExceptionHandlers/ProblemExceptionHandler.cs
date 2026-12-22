// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.


// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using System.Text.RegularExpressions;
using EntityFramework.Exceptions.Common;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Rota.Api.ExceptionHandlers;

public partial class ProblemExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;
    private readonly ILogger<ProblemExceptionHandler> _logger;

    public ProblemExceptionHandler(IProblemDetailsService problemDetailsService, ILogger<ProblemExceptionHandler> logger)
    {
        _problemDetailsService = problemDetailsService;
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problemDetails = exception switch
        {
            ValidationException ex => new HttpValidationProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation Error",
                Detail = "One or more validation errors occurred.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}",
                Errors = ex.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Select(e => e.ErrorMessage).ToArray()
                    )
            },
            UniqueConstraintException e => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Unique Constraint Violation",
                Detail = e.ConstraintName != null && e.ConstraintProperties != null && e.ConstraintProperties.Any()
                        ? $"Unique constraint {e.ConstraintName} violated. Duplicate value for {e.ConstraintProperties[0]}."
                        : e.ConstraintName != null
                        ? $"Unique constraint {e.ConstraintName} violated."
                        : "A unique constraint violation occurred.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}",
            },
            CannotInsertNullException e => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Null Value Error",
                Detail = "A required field was null.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}",
            },
            MaxLengthExceededException e => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Max Length Exceeded",
                Detail = "A value exceeded the maximum allowed length.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}"
            },
            NumericOverflowException => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Numeric Overflow",
                Detail = "A numeric value caused an overflow.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}",
            },
            ReferenceConstraintException e => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Reference Constraint Violation",
                Detail = e.ConstraintName != null && e.ConstraintProperties != null && e.ConstraintProperties.Any()
                     ? $"Foreign key reference constraint {e.ConstraintName} violated. Involved columns: {string.Join(", ", e.ConstraintProperties)}."
                     : e.ConstraintName != null
                     ? $"Foreign key reference constraint {e.ConstraintName} violated."
                     : "A reference constraint violation occurred.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}",
            },
            // DbUpdateException'dan türediği için genel daldan ÖNCE gelmeli. İyimser kilit
            // çakışması istemcinin düzeltebileceği bir durumdur: kayıt arada değişmiştir,
            // yeniden okuyup tekrar denemek gerekir — 400 değil 409.
            DbUpdateConcurrencyException => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Kayıt Çakışması",
                Detail = "Bu kayıt siz işlem yaparken başkası tarafından değiştirildi. "
                         + "Sayfayı yenileyip işlemi tekrarlayın.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}"
            },
            DbUpdateException => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Database Update Error",
                Detail = "An error occurred while updating the database.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}"
            },
            KeyNotFoundException ex => new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Resource Not Found",
                Detail = ex.Message,
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}"
            },
            // Yönetici kapısı (IAdminGate) yetkisiz erişimde bunu fırlatır → 403.
            UnauthorizedAccessException ex => new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Forbidden",
                Detail = ex.Message,
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}"
            },
            InvalidOperationException ex => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid Operation",
                Detail = ex.Message,
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}"
            },
            // Domain guard'ları (ArgumentException.ThrowIfNullOrWhiteSpace vb.) geçersiz girdi demektir;
            // sunucu hatası değil. FluentValidation doğrulaması bunların çoğunu daha okunur alan-bazlı
            // mesajlarla önceden yakalar; bu, geriye kalan durumlar için güvenlik ağıdır.
            ArgumentException => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid Argument",
                Detail = "Gönderilen bilgilerde eksik veya geçersiz bir alan var. Lütfen kontrol edip tekrar deneyin.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}"
            },
            // İstek gövdesi okunamadı/çözümlenemedi. Kendi StatusCode'u var (genelde 400,
            // gövde limiti aşıldığında 413) ve onu kullanmak şart: bu dal yokken istisna
            // genel 500'e düşüyordu. Üç sonucu vardı — istemciye "sunucu bozuldu" deniyordu
            // oysa istek hatalıydı, kullanıcı hangi alanı eksik bıraktığını öğrenemiyordu,
            // ve günlükteki gerçek 500'ler bu gürültünün içinde kayboluyordu.
            BadHttpRequestException ex => BuildBadRequestBody(httpContext, ex),
            _ => new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Internal Server Error",
                Detail = "An unexpected error occurred. Please try again later.",
                Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}"
            }
        };

        if (problemDetails is null)
        {
            return true;
        }

        var status = problemDetails.Status ?? StatusCodes.Status400BadRequest;
        var logLevel = status >= 500 ? LogLevel.Error : LogLevel.Warning;
        _logger.Log(logLevel, exception, "Exception handled: {Title} | {Method} {Path} | Status: {Status}",
            problemDetails.Title,
            SingleLine(httpContext.Request.Method),
            SingleLine(httpContext.Request.Path.Value),
            status);

        httpContext.Response.StatusCode = status;
        // Write ProblemDetails to the response
        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problemDetails
        });
    }

    /// <summary>
    /// Gövde bağlama hatasını, kullanıcının düzeltebileceği bir yanıta çevirir.
    ///
    /// <para>Hangi alanların eksik ya da geçersiz olduğu, mümkünse tek tek yazılıyor.
    /// "Gövde okunamadı" demek, kullanıcıyı formu baştan tarayarak eksik alanı aramaya
    /// bırakırdı. Alan adları istemcinin gönderdiği JSON adları — yani ekranda gördüğü
    /// alanların karşılığı.</para>
    /// </summary>
    private static ProblemDetails BuildBadRequestBody(HttpContext httpContext, BadHttpRequestException exception)
    {
        var instance = $"{httpContext.Request.Method} {httpContext.Request.Path}";

        // Gövde boyutu aşıldığında (413) alan ayrıştırmanın anlamı yok: gövde zaten
        // hiç okunmadı.
        if (exception.StatusCode != StatusCodes.Status400BadRequest)
        {
            return new ProblemDetails
            {
                Status = exception.StatusCode,
                Title = "Hatalı İstek",
                Detail = "İstek işlenemedi. Gönderdiğiniz içeriğin boyutunu ve biçimini kontrol edin.",
                Instance = instance,
            };
        }

        var errors = ExtractFieldErrors(exception);

        if (errors.Count == 0)
        {
            return new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Hatalı İstek Gövdesi",
                Detail = "İstek gövdesi okunamadı. Geçerli bir JSON gönderdiğinizden emin olun.",
                Instance = instance,
            };
        }

        return new HttpValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Hatalı İstek Gövdesi",
            Detail = "İstek gövdesindeki bazı alanlar eksik ya da geçersiz.",
            Instance = instance,
        };
    }

    /// <summary>
    /// İç <see cref="JsonException"/>'dan alan adlarını çıkarır.
    ///
    /// <para>İki durum ayırt ediliyor: zorunlu alanın hiç gönderilmemesi ve gönderilen
    /// değerin alanın tipine çevrilememesi. İkincisinde <see cref="JsonException.Path"/>
    /// alanı doğrudan veriyor; ilkinde adlar yalnızca mesajın içinde geçiyor.</para>
    ///
    /// <para>Ayrıştırma başarısız olursa boş sözlük dönüyor ve çağıran genel mesaja
    /// düşüyor — mesaj biçimi çerçevenin iç ayrıntısı ve sürümle değişebilir, bu yüzden
    /// yanıtın doğruluğu ona bağlanmıyor.</para>
    /// </summary>
    private static Dictionary<string, string[]> ExtractFieldErrors(Exception exception)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (exception.InnerException is not JsonException json) return errors;

        // Adlar yalnızca işaretçiden SONRAKİ bölümden alınıyor. Mesajın başında
        // çözümlenmeye çalışılan .NET tipinin tam adı da tırnak içinde geçiyor; tüm
        // mesajı taramak onu "eksik alan" diye gösterir ve iç tip adını dışarı sızdırırdı.
        var marker = json.Message.IndexOf(MissingMarker, StringComparison.Ordinal);

        if (marker >= 0)
        {
            foreach (var match in QuotedName().Matches(json.Message[(marker + MissingMarker.Length)..]))
                errors[((Match)match).Groups[1].Value] = ["Bu alan zorunlu."];
        }

        // Tip uyuşmazlığında Path "$.scanType" gibi geliyor; kökü ve ayırıcıyı atıp
        // alan adını bırakıyoruz.
        if (errors.Count == 0 && json.Path is { Length: > 0 } path)
        {
            var field = path.TrimStart('$', '.');

            if (!string.IsNullOrWhiteSpace(field))
                errors[field] = ["Bu alanın değeri tanınmadı."];
        }

        return errors;
    }

    /// <summary>
    /// Eksik zorunlu alan listesinin mesajdaki başlangıcı. Ayrıştırma buradan sonrasına
    /// bakıyor; öncesinde .NET tipinin tam adı geçiyor.
    /// </summary>
    private const string MissingMarker = "missing required properties";

    /// <summary>"'email'; 'firstName'." kalıbındaki tırnaklı adları yakalar.</summary>
    [GeneratedRegex(@"'([^']+)'")]
    private static partial Regex QuotedName();

    /// <summary>İstemciden gelen metindeki satır sonlarını siler; aksi hâlde sahte günlük satırı yazılabilirdi.</summary>
    private static string SingleLine(string? value) =>
        (value ?? "").Replace("\r", "").Replace("\n", "");
}
