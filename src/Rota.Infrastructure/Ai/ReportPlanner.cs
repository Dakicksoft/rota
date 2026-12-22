using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;

namespace Rota.Infrastructure.Ai;

/// <summary>
/// Doğal dil sorusunu rapor tarifine çeviren planlayıcı.
///
/// <para><b>Model veriyi görmez.</b> Kendisine yalnızca katalog verilir — hangi veri
/// kümesinin hangi alanları var. Ürettiği şey bir sorgu tarifi; sorguyu motor kurar,
/// çalıştırır ve sonucu döndürür. Modelin yanlış bir tarif üretmesinin en kötü sonucu
/// alakasız bir tablodur: kiracı verisi sızdıramaz, kayıt değiştiremez, tanımlı olmayan
/// bir alana erişemez.</para>
///
/// <para><b>Neden tek çağrı:</b> "önce küme seç, sonra alanları seç" iki turlu bir akış
/// gecikmeyi ikiye katlardı. Katalog birkaç bin belirteç tutuyor ve sistem istemi turlar
/// arasında değişmediği için sağlayıcı önbelleğinden faydalanıyor.</para>
/// </summary>
internal sealed class ReportPlanner(
    IChatClient chatClient,
    AiOptions options,
    ILogger<ReportPlanner> logger) : IReportPlanner
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private sealed record FilterReply(string? Field, string? Op, string? Value, List<string>? Values);

    private sealed record PlanReply(
        string? Dataset, List<FilterReply>? Filters, string? DateField, string? Range,
        string? From, string? To, string? Bucket, List<string>? GroupBy, List<string>? Measures,
        string? SortBy, bool? Desc, int? Limit, string? Chart,
        string? Explanation, string? Clarification);

    public async Task<ReportPlan> PlanAsync(
        string question, IReadOnlyList<ReportDatasetInfo> available, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(question)) return ReportPlan.Failure("Soru boş olamaz.");

        if (!options.IsConfigured)
            return ReportPlan.Failure(
                "Yapay zekâ yapılandırılmamış — yöneticinizin Ai:ApiKey ayarını girmesi gerekiyor.");

        if (available.Count == 0)
            return ReportPlan.Failure("Erişebildiğiniz bir rapor veri kümesi yok.");

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, BuildSystemPrompt(available)),
            new(ChatRole.User, question.Trim()),
        };

        try
        {
            var response = await chatClient.GetResponseAsync(
                messages, new ChatOptions { Temperature = options.Temperature }, cancellationToken);

            var reply = Parse(response.Text ?? string.Empty);
            if (reply is null)
                return ReportPlan.Failure("Soru anlaşılamadı — biraz daha açık yazar mısınız?");

            if (!string.IsNullOrWhiteSpace(reply.Clarification) && string.IsNullOrWhiteSpace(reply.Dataset))
                return ReportPlan.NeedsClarification(reply.Clarification!);

            var dataset = available.FirstOrDefault(
                d => string.Equals(d.Key, reply.Dataset, StringComparison.OrdinalIgnoreCase));

            if (dataset is null)
                return ReportPlan.Failure(
                    "Bu soruya karşılık gelen bir veri kümesi bulunamadı. Soruyu farklı bir şekilde sorun.");

            return new ReportPlan(
                true,
                ToSpec(reply, dataset),
                reply.Explanation,
                Model: response.ModelId,
                InputTokens: (int)(response.Usage?.InputTokenCount ?? 0),
                OutputTokens: (int)(response.Usage?.OutputTokenCount ?? 0));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Rapor planlanamadı: uç={Endpoint}, model={Model}",
                options.Endpoint, options.ResolvedModel);

            return ReportPlan.Failure("Yapay zekâ şu anda yanıt veremiyor. Biraz sonra tekrar deneyin.");
        }
    }

    public async Task<string> NarrateAsync(
        string question, ReportResult result, CancellationToken cancellationToken = default)
    {
        // Model yoksa sayısal özet yine üretilir: yorum olmadan da rapor kullanılabilir olmalı.
        if (!options.IsConfigured || !result.Success) return Describe(result);

        try
        {
            var response = await chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System,
                        """
                        Sen bir lojistik şirketinin rapor yorumcususun. Sana bir soru ve o soruya karşılık
                        veritabanından dönen sonuç tablosu veriliyor. Görevin sonucu Türkçe, en fazla üç
                        cümleyle yorumlamak.

                        Kurallar:
                        - Yalnızca tablodaki sayılara dayan. Tabloda olmayan bir şeyi söyleme, tahmin etme.
                        - Tablo boşsa "kayıt bulunamadı" de; sebebini uydurma.
                        - Para sütunları kuruş cinsindendir; yorumda TL olarak (100'e bölerek) yaz.
                        - Öne çıkanı söyle: en yüksek, en düşük, toplam, dikkat çeken değişim.
                        - Tabloyu satır satır tekrarlama.
                        """),
                    new ChatMessage(ChatRole.User, BuildNarrationInput(question, result)),
                ],
                new ChatOptions { Temperature = options.Temperature },
                cancellationToken);

            var text = response.Text?.Trim();
            return string.IsNullOrWhiteSpace(text) ? Describe(result) : text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Rapor yorumlanamadı; sayısal özete düşülüyor.");
            return Describe(result);
        }
    }

    /// <summary>Model yorumlayamadığında kullanılan sayısal özet.</summary>
    private static string Describe(ReportResult result)
    {
        if (!result.Success) return result.ErrorMessage ?? "Rapor alınamadı.";
        if (result.SafeRows.Count == 0) return "Bu ölçütlere uyan kayıt bulunamadı.";

        var measure = result.SafeColumns.FirstOrDefault(c => c.IsMeasure);
        if (measure is null) return $"{result.SafeRows.Count} satır bulundu.";

        var index = result.SafeColumns.ToList().IndexOf(measure);
        var total = result.SafeRows
            .Select(r => r[index] as decimal?)
            .Where(v => v is not null)
            .Sum(v => v!.Value);

        return $"{result.SafeRows.Count} satır. {measure.Label} toplamı: {Format(total, measure.Kind)}.";
    }

    private static string Format(decimal value, ReportValueKind kind) => kind switch
    {
        ReportValueKind.Money => $"{value / 100m:N2} ₺",
        ReportValueKind.Quantity => $"{value / 1000m:N2}",
        ReportValueKind.Distance => $"{value / 1000m:N1} km",
        ReportValueKind.Duration => $"{value / 3600m:N1} saat",
        _ => value.ToString("N0", CultureInfo.GetCultureInfo("tr-TR")),
    };

    private static string BuildNarrationInput(string question, ReportResult result)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"Soru: {question}");
        builder.AppendLine($"Dönem: {result.RangeLabel ?? "belirtilmemiş"}");
        builder.AppendLine();
        builder.AppendLine(string.Join(" | ", result.SafeColumns.Select(c =>
            c.Kind == ReportValueKind.Money ? $"{c.Label} (kuruş)" : c.Label)));

        // Yorum için ilk 30 satır yeter; tablonun tamamını göndermek maliyeti satır sayısıyla
        // birlikte büyütürdü ve model zaten öne çıkanı anlatıyor.
        foreach (var row in result.SafeRows.Take(30))
            builder.AppendLine(string.Join(" | ", row.Select(v => v switch
            {
                null => "-",
                DateTime date => date.ToString("dd.MM.yyyy"),
                decimal number => number.ToString("0.##", CultureInfo.InvariantCulture),
                _ => v.ToString(),
            })));

        if (result.SafeRows.Count > 30)
            builder.AppendLine($"… ve {result.SafeRows.Count - 30} satır daha.");

        return builder.ToString();
    }

    /// <summary>Model yanıtını tarife çevirir; tanınmayan alanları motor zaten düşürür.</summary>
    private static ReportSpec ToSpec(PlanReply reply, ReportDatasetInfo dataset)
    {
        var filters = (reply.Filters ?? [])
            .Where(f => !string.IsNullOrWhiteSpace(f.Field))
            .Select(f => new ReportFilter(
                f.Field!, string.IsNullOrWhiteSpace(f.Op) ? ReportOperators.Equal : f.Op!, f.Value, f.Values))
            .ToList();

        return new ReportSpec(
            Dataset: dataset.Key,
            Filters: filters,
            DateField: reply.DateField,
            Range: reply.Range,
            From: ParseDate(reply.From),
            To: ParseDate(reply.To),
            Bucket: reply.Bucket,
            GroupBy: reply.GroupBy ?? [],
            Measures: reply.Measures ?? [],
            SortBy: reply.SortBy,
            Desc: reply.Desc ?? true,
            Limit: reply.Limit,
            Chart: reply.Chart);
    }

    private static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParse(value, CultureInfo.InvariantCulture, out var date) ? date : null;

    private static PlanReply? Parse(string text)
    {
        var trimmed = text.Trim();

        // Model bazen JSON'u kod bloğuna sarıyor.
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var newline = trimmed.IndexOf('\n');
            if (newline > 0) trimmed = trimmed[(newline + 1)..];
            if (trimmed.EndsWith("```", StringComparison.Ordinal)) trimmed = trimmed[..^3];
            trimmed = trimmed.Trim();
        }

        if (!trimmed.StartsWith('{')) return null;

        try
        {
            return JsonSerializer.Deserialize<PlanReply>(trimmed, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string BuildSystemPrompt(IReadOnlyList<ReportDatasetInfo> datasets)
    {
        var builder = new StringBuilder();

        builder.AppendLine("""
            Sen Rota lojistik platformunun rapor planlayıcısısın. Yöneticinin Türkçe sorusunu,
            aşağıdaki katalogdan bir SORGU TARİFİNE çevirirsin. Veriyi sen görmezsin ve sorguyu
            sen çalıştırmazsın; yalnızca tarifi üretirsin.

            Yalnızca JSON döndür, başka metin ekleme:
            {"dataset":"...","filters":[{"field":"...","op":"eq","value":"..."}],
             "dateField":"...","range":"thisWeek","from":null,"to":null,
             "bucket":"none","groupBy":[],"measures":["..."],
             "sortBy":null,"desc":true,"limit":50,"chart":"table",
             "explanation":"tek cümleyle ne sorguladığın"}

            Soru katalogla karşılanamıyorsa yalnızca şunu döndür:
            {"clarification":"kullanıcıya soracağın netleştirme sorusu"}

            KURALLAR
            - dataset, groupBy, measures, dateField ve filters.field değerleri KATALOGDAKİ
              anahtarlarla birebir aynı olmalı. Anahtar uydurma.
            - filters.value için alanın "değerler" listesi varsa oradan birebir seç.
            - Süzgeç operatörleri: eq, ne, contains, in, gt, gte, lt, lte, isnull, notnull.
              Çok değer için: {"field":"...","op":"in","values":["a","b"]}
            - range: today, yesterday, thisWeek, lastWeek, thisMonth, lastMonth, thisQuarter,
              thisYear, lastYear, last7d, last30d, last90d, last12m, allTime, custom.
              custom seçersen from ve to alanlarını YYYY-AA-GG biçiminde doldur (to dahildir).
              Soruda dönem yoksa allTime kullan.
            - bucket (zaman kırılımı): none, day, week, month, quarter, year.
              Trend/grafik istenmiyorsa none bırak.
            - groupBy en fazla 2 alan, measures en fazla 4 ölçü alır.
            - chart: table (tek sayı ya da liste), bar (kategori karşılaştırma),
              line (zaman içinde değişim), pie/donut (paylaşım/dağılım).
            - Para alanları KURUŞ cinsindendir. Tutar süzgeci yazacaksan kuruş yaz: 1.000 ₺ için 100000.
            - "Kaç aracım / kaç sürücüm" gibi sorularda satır sayısı değil TEKİL sayım ölçüsü
              kullanılır (vehicleCount, driverCount gibi).
            - Fiilen yapılan teslim/alım için "stops" kümesi ve arrivedAt tarih alanı kullanılır;
              siparişin kendisinde tamamlanma zamanı tutulmuyor.

            KATALOG
            """);

        foreach (var dataset in datasets)
        {
            builder.AppendLine();
            builder.AppendLine($"## {dataset.Key} — {dataset.Label}");
            builder.AppendLine(dataset.Description);

            if (dataset.Dimensions.Count > 0)
            {
                builder.AppendLine("boyutlar:");
                foreach (var dimension in dataset.Dimensions)
                    builder.AppendLine($"  - {dimension.Key} ({dimension.Label}){Describe(dimension)}");
            }

            if (dataset.DateFields.Count > 0)
                builder.AppendLine(
                    $"tarih alanları: {string.Join(", ", dataset.DateFields.Select(d => $"{d.Key} ({d.Label})"))}" +
                    $" — varsayılan: {dataset.DefaultDateField}");

            builder.AppendLine("ölçüler:");
            foreach (var measure in dataset.Measures)
                builder.AppendLine($"  - {measure.Key} ({measure.Label}){Describe(measure)}");
        }

        return builder.ToString();
    }

    private static string Describe(ReportFieldInfo field)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(field.Hint)) parts.Add(field.Hint!);
        if (field.Values is { Count: > 0 }) parts.Add($"değerler: {string.Join(", ", field.Values)}");
        if (field.Kind == ReportValueKind.Money) parts.Add("kuruş");
        if (field.Kind == ReportValueKind.Quantity) parts.Add("binde");
        if (field.Kind == ReportValueKind.Distance) parts.Add("metre");
        if (field.Kind == ReportValueKind.Duration) parts.Add("saniye");

        return parts.Count == 0 ? "" : " — " + string.Join("; ", parts);
    }
}
