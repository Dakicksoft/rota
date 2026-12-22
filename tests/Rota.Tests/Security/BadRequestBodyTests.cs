using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Api.ExceptionHandlers;

namespace Rota.Tests.Security;

/// <summary>
/// Gövdesi okunamayan isteklerin yanıtı.
///
/// <para>Bu istisnaların hiçbir dala uymayıp genel 500'e düştüğü bir dönem vardı. Üç
/// sonucu oluyordu: istemciye "sunucu bozuldu" deniyordu oysa istek hatalıydı, kullanıcı
/// hangi alanı eksik bıraktığını öğrenemiyordu, ve günlükteki gerçek 500'ler bu gürültünün
/// içinde kayboluyordu.</para>
/// </summary>
[TestFixture]
public sealed class BadRequestBodyTests
{
    /// <summary>Yanıtı yazmak yerine yakalayan sahte servis — sınanan şey yanıtın içeriği.</summary>
    private sealed class CapturingProblemDetailsService : IProblemDetailsService
    {
        public ProblemDetails? Captured { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            Captured = context.ProblemDetails;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            Captured = context.ProblemDetails;
            return ValueTask.FromResult(true);
        }
    }

    private static async Task<(ProblemDetails Problem, int StatusCode)> HandleAsync(Exception exception)
    {
        var service = new CapturingProblemDetailsService();
        var handler = new ProblemExceptionHandler(
            service, NullLogger<ProblemExceptionHandler>.Instance);

        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/account/signup";

        await handler.TryHandleAsync(context, exception, default);

        Assert.That(service.Captured, Is.Not.Null, "yanıt hiç yazılmadı");
        return (service.Captured!, context.Response.StatusCode);
    }

    /// <summary>Çerçevenin gövde bağlama sırasında ürettiği istisnanın birebir şekli.</summary>
    private static BadHttpRequestException MissingRequiredProperties() =>
        new("Failed to read parameter \"SignupRequest request\" from the request body as JSON.",
            StatusCodes.Status400BadRequest,
            new JsonException(
                "JSON deserialization for type 'Rota.Api.SignupRequest' was missing required " +
                "properties including: 'email'; 'firstName'; 'lastName'; 'password'; 'companyLegalName'."));

    [Test]
    public async Task Eksik_alanli_govde_400_donuyor()
    {
        var (problem, statusCode) = await HandleAsync(MissingRequiredProperties());

        Assert.Multiple(() =>
        {
            Assert.That(problem.Status, Is.EqualTo(StatusCodes.Status400BadRequest),
                "hatalı istek gövdesi sunucu hatası olarak raporlandı");
            Assert.That(statusCode, Is.EqualTo(StatusCodes.Status400BadRequest),
                "yanıtın HTTP durum kodu ProblemDetails ile uyuşmuyor");
        });
    }

    [Test]
    public async Task Eksik_alanlarin_adlari_yaniti_donuyor()
    {
        var (problem, _) = await HandleAsync(MissingRequiredProperties());

        var errors = (problem as HttpValidationProblemDetails)?.Errors;

        Assert.That(errors, Is.Not.Null, "alan hataları üretilmedi — kullanıcı neyi eksik bıraktığını göremez");

        Assert.Multiple(() =>
        {
            Assert.That(errors!.Keys, Is.EquivalentTo(
                new[] { "email", "firstName", "lastName", "password", "companyLegalName" }));

            // İç tip adı da mesajda tırnak içinde geçiyor; alan sanılırsa hem yanlış
            // bilgi verilir hem de uygulamanın iç yapısı dışarı sızar.
            Assert.That(errors.Keys, Does.Not.Contain("Rota.Api.SignupRequest"));
            Assert.That(string.Join(" ", errors.Keys), Does.Not.Contain("Rota."),
                "yanıtta .NET tip adı sızdı");
        });
    }

    [Test]
    public async Task Deger_cevrilemedigi_alan_adiyla_bildiriliyor()
    {
        // Tip uyuşmazlığında adlar mesajda değil, JsonException.Path içinde geliyor.
        var exception = new BadHttpRequestException(
            "Failed to read parameter \"DriverScanBody body\" from the request body as JSON.",
            StatusCodes.Status400BadRequest,
            new JsonException("The JSON value could not be converted to ParcelScanType.", "$.scanType", 0, 36));

        var (problem, _) = await HandleAsync(exception);
        var errors = (problem as HttpValidationProblemDetails)?.Errors;

        Assert.That(errors, Is.Not.Null);
        Assert.That(errors!.Keys, Is.EquivalentTo(new[] { "scanType" }));
    }

    [Test]
    public async Task Govde_limiti_asildiginda_kendi_kodu_korunuyor()
    {
        // 413'ü 400'e çevirmek yanlış olurdu: istemcinin yapması gereken şey farklı.
        var (problem, statusCode) = await HandleAsync(new BadHttpRequestException(
            "Request body too large.", StatusCodes.Status413PayloadTooLarge));

        Assert.Multiple(() =>
        {
            Assert.That(problem.Status, Is.EqualTo(StatusCodes.Status413PayloadTooLarge));
            Assert.That(statusCode, Is.EqualTo(StatusCodes.Status413PayloadTooLarge));
        });
    }

    [Test]
    public async Task Ayristirilamayan_govde_yine_de_400_donuyor()
    {
        // Mesaj biçimi çerçevenin iç ayrıntısı ve sürümle değişebilir. Ayrıştırma
        // başarısız olsa bile yanıt 500 olmamalı.
        var (problem, statusCode) = await HandleAsync(new BadHttpRequestException(
            "Beklenmedik bir biçim.", StatusCodes.Status400BadRequest,
            new JsonException("tanınmayan mesaj")));

        Assert.Multiple(() =>
        {
            Assert.That(problem.Status, Is.EqualTo(StatusCodes.Status400BadRequest));
            Assert.That(statusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
            Assert.That(problem.Detail, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public async Task Gercek_sunucu_hatasi_hala_500_donuyor()
    {
        // Düzeltmenin kapsamı gövde bağlamayla sınırlı: beklenmedik bir hata hâlâ 500
        // olmalı, aksi hâlde gerçek arızalar istemciye "senin hatan" diye gösterilirdi.
        var (problem, statusCode) = await HandleAsync(new NotSupportedException("beklenmedik"));

        Assert.Multiple(() =>
        {
            Assert.That(problem.Status, Is.EqualTo(StatusCodes.Status500InternalServerError));
            Assert.That(statusCode, Is.EqualTo(StatusCodes.Status500InternalServerError));
        });
    }
}
