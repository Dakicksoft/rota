namespace Rota.Domain.Ledger;

/// <summary>Eşleşme adayı — açık bir fatura, hakediş ya da çek.</summary>
/// <param name="TargetType">"invoice" | "settlement" | "instrument"</param>
public sealed record MatchCandidate(
    Guid TargetId, string TargetType, string DocumentNo, string PartyName,
    long OutstandingAmount, DateOnly? DueDate);

/// <summary>Eşleşme önerisi ve neden önerildiği.</summary>
public sealed record MatchSuggestion(MatchCandidate Candidate, int Score, string Reason)
{
    /// <summary>Kullanıcı onayı olmadan muhasebeleşebilecek kadar kesin mi?</summary>
    public bool IsConfident => Score >= BankStatementMatcher.AutoMatchScore;
}

/// <summary>Ekstre satırının eşleştirmeye giren alanları.</summary>
public sealed record BankLine(DateOnly Date, string Description, long Amount, string? Reference);

/// <summary>
/// Banka ekstresi eşleştirme motoru — saf, yan-etkisiz.
///
/// <para><b>Neden puanlama:</b> banka açıklaması standart değildir. Kimi havalede fatura
/// numarası yazar, kimi yalnızca gönderenin adını. Tek bir kurala bağlamak (ör. yalnızca
/// tutar) yanlış eşleşme üretir; tutar aynı olan iki fatura sık rastlanır. Bu yüzden
/// birden çok işaret puanlanır ve yalnızca <b>açık ara önde</b> olan aday otomatik
/// eşleşir.</para>
/// </summary>
public static class BankStatementMatcher
{
    /// <summary>Bu puanın altındaki öneri kullanıcı onayı ister.</summary>
    public const int AutoMatchScore = 70;

    /// <summary>
    /// En iyi aday ikinciyi bu kadar geçmiyorsa otomatik eşleşme yapılmaz — iki fatura
    /// aynı tutardaysa hangisinin kapandığını tahmin etmek yanlış muhasebe üretir.
    /// </summary>
    public const int AmbiguityMargin = 15;

    private const int DocumentNumberScore = 55;
    private const int ExactAmountScore = 30;
    private const int PartyNameScore = 20;
    private const int CloseAmountScore = 10;
    private const int DueDateProximityScore = 5;

    /// <summary>
    /// Adayları puanlar ve en iyisini döndürür; hiçbiri eşik üstünde değilse null.
    /// </summary>
    /// <param name="line">Ekstre satırı.</param>
    /// <param name="candidates">Açık belgeler.</param>
    public static MatchSuggestion? Suggest(BankLine line, IReadOnlyList<MatchCandidate> candidates)
    {
        var scored = Rank(line, candidates);
        if (scored.Count == 0) return null;

        var best = scored[0];
        if (best.Score <= 0) return null;

        // Belirsizlik: ikinci aday çok yakınsa öneri "kesin" sayılmaz, kullanıcı seçsin.
        if (scored.Count > 1 && best.Score - scored[1].Score < AmbiguityMargin && best.IsConfident)
            return best with
            {
                Score = AutoMatchScore - 1,
                Reason = best.Reason + " · benzer tutarlı başka belge var, onay gerekir",
            };

        return best;
    }

    /// <summary>Tüm adayları puana göre sıralar — ekranda seçenek listesi için.</summary>
    public static IReadOnlyList<MatchSuggestion> Rank(
        BankLine line, IReadOnlyList<MatchCandidate> candidates)
    {
        var amount = Math.Abs(line.Amount);
        var haystack = Normalize(line.Description + " " + (line.Reference ?? ""));

        return candidates
            .Select(candidate => Evaluate(candidate, amount, haystack, line.Date))
            .Where(s => s.Score > 0)
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Candidate.DueDate ?? DateOnly.MaxValue)
            .ToList();
    }

    private static MatchSuggestion Evaluate(
        MatchCandidate candidate, long amount, string haystack, DateOnly lineDate)
    {
        var score = 0;
        var reasons = new List<string>();

        var documentKey = Normalize(candidate.DocumentNo);
        if (documentKey.Length >= 4 && haystack.Contains(documentKey, StringComparison.Ordinal))
        {
            score += DocumentNumberScore;
            reasons.Add("belge no açıklamada");
        }

        if (candidate.OutstandingAmount == amount)
        {
            score += ExactAmountScore;
            reasons.Add("tutar birebir");
        }
        else if (IsClose(candidate.OutstandingAmount, amount))
        {
            score += CloseAmountScore;
            reasons.Add("tutar yakın");
        }

        if (ContainsPartyName(haystack, candidate.PartyName))
        {
            score += PartyNameScore;
            reasons.Add("cari adı açıklamada");
        }

        // Vadesi ekstre tarihine yakın belge daha olası; tek başına eşleştirmez.
        if (score > 0 && candidate.DueDate is { } due
            && Math.Abs(due.DayNumber - lineDate.DayNumber) <= 7)
        {
            score += DueDateProximityScore;
            reasons.Add("vade yakın");
        }

        return new MatchSuggestion(candidate, score, string.Join(", ", reasons));
    }

    /// <summary>Kuruş farkları ve yuvarlama için %1 tolerans.</summary>
    private static bool IsClose(long expected, long actual)
    {
        if (expected <= 0) return false;

        var difference = Math.Abs(expected - actual);
        return difference * 100 <= expected;
    }

    /// <summary>
    /// Cari adının anlamlı bir parçası açıklamada geçiyor mu? Ünvan ekleri ("A.Ş.",
    /// "LTD", "ŞTİ") her firmada olduğu için eşleştirmede sayılmaz.
    /// </summary>
    private static bool ContainsPartyName(string haystack, string partyName)
    {
        var tokens = Normalize(partyName, keepSpaces: true)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 4 && !Suffixes.Contains(t))
            .ToList();

        return tokens.Count > 0 && tokens.Any(t => haystack.Contains(t, StringComparison.Ordinal));
    }

    private static readonly HashSet<string> Suffixes =
        new(StringComparer.Ordinal) { "LIMITED", "SIRKETI", "TICARET", "SANAYI", "LOJISTIK", "NAKLIYAT" };

    /// <summary>
    /// Karşılaştırma anahtarı: büyük harf, Türkçe harfler sadeleştirilmiş, noktalama atılmış.
    /// Banka açıklamaları Türkçe karakteri kimi zaman düz harfle yazar.
    /// </summary>
    private static string Normalize(string? value, bool keepSpaces = false)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var upper = value.ToUpperInvariant();
        var chars = upper.Select(c => c switch
        {
            'İ' or 'I' => 'I',
            'Ş' => 'S',
            'Ğ' => 'G',
            'Ü' => 'U',
            'Ö' => 'O',
            'Ç' => 'C',
            _ => c,
        });

        return new string(chars
            .Where(c => char.IsLetterOrDigit(c) || (keepSpaces && c == ' '))
            .ToArray());
    }
}
