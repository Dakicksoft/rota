using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Banka ekstresi içe aktarma, eşleştirme ve muhasebeleştirme.
/// </summary>
public sealed class BankStatementService(
    IApplicationDbContext db, ILedgerService ledger, IDateTime dateTime) : IBankStatementService
{
    private const string SourceType = "bank-transaction";

    public async Task<StatementImportResult> ImportCsvAsync(
        Guid bankAccountId, string csv, bool autoMatch = true, CancellationToken ct = default)
    {
        var account = await db.BankAccounts.FirstOrDefaultAsync(a => a.Id == bankAccountId, ct);
        if (account is null) return StatementImportResult.Empty with { Errors = ["Banka hesabı bulunamadı."] };

        var parsed = ParseCsv(csv);
        if (parsed.Rows.Count == 0)
            return StatementImportResult.Empty with { Errors = parsed.Errors };

        // Mükerrer koruması içeri girmeden yapılır: aynı ekstre iki kez yüklenirse
        // bakiye iki katına çıkardı.
        var fingerprints = parsed.Rows
            .Select(r => BankTransaction.BuildFingerprint(bankAccountId, r.Date, r.Amount, r.Description))
            .ToList();

        var existing = await db.BankTransactions.AsNoTracking()
            .Where(t => t.BankAccountId == bankAccountId && fingerprints.Contains(t.Fingerprint))
            .Select(t => t.Fingerprint)
            .ToListAsync(ct);

        var seen = existing.ToHashSet();
        var imported = new List<BankTransaction>();
        var duplicates = 0;

        foreach (var row in parsed.Rows)
        {
            var fingerprint = BankTransaction.BuildFingerprint(
                bankAccountId, row.Date, row.Amount, row.Description);

            // Aynı dosyanın içindeki tekrarlar da atlanır.
            if (!seen.Add(fingerprint)) { duplicates++; continue; }

            var transaction = BankTransaction.Create(
                bankAccountId, row.Date, row.Description, row.Amount, row.Reference, row.BalanceAfter);

            transaction.CompanyId = account.CompanyId;
            imported.Add(transaction);
        }

        if (imported.Count == 0)
            return new StatementImportResult(0, duplicates, 0, parsed.Errors);

        // İçe aktarım ile eşleştirme tek işlem sınırında. Ayrı commit'lerdeyken
        // eşleştirme yarıda kalırsa hareketler kalıcı, eşleşmeler kayıp oluyordu;
        // kullanıcı ekstreyi yeniden yüklediğinde parmak izi koruması tüm satırları
        // mükerrer sayıp hiçbirini geri getirmiyor, elde tek tek eşleme kalıyordu.
        await using var scope = await db.BeginTransactionAsync(ct);

        db.BankTransactions.AddRange(imported);

        account.ApplyStatement(imported.Sum(t => t.Amount), imported.Max(t => t.TransactionDate));
        await db.SaveChangesAsync(ct);

        var errors = parsed.Errors.ToList();
        var autoMatched = autoMatch ? await AutoMatchAsync(account, imported, errors, ct) : 0;

        await scope.CommitAsync(ct);

        return new StatementImportResult(imported.Count, duplicates, autoMatched, errors);
    }

    public async Task<IReadOnlyList<MatchSuggestion>> SuggestAsync(
        Guid transactionId, CancellationToken ct = default)
    {
        var transaction = await db.BankTransactions.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == transactionId, ct);

        if (transaction is null) return [];

        var candidates = await CandidatesAsync(transaction, ct);

        return BankStatementMatcher.Rank(
            new BankLine(transaction.TransactionDate, transaction.Description,
                transaction.Amount, transaction.Reference),
            candidates);
    }

    public async Task<MatchResult> MatchAsync(
        Guid transactionId, Guid targetId, string targetType, CancellationToken ct = default)
    {
        var transaction = await db.BankTransactions.FirstOrDefaultAsync(t => t.Id == transactionId, ct);
        if (transaction is null) return MatchResult.Fail("Hareket bulunamadı.");

        if (transaction.MatchStatus == BankMatchStatus.Matched)
            return MatchResult.Fail("Hareket zaten eşleştirilmiş.");

        var account = await db.BankAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == transaction.BankAccountId, ct);

        if (account is null) return MatchResult.Fail("Banka hesabı bulunamadı.");

        transaction.Match(targetId, targetType, dateTime.Now);

        await PostAsync(transaction, account, ct);
        await ApplyToDocumentAsync(transaction, ct);
        await db.SaveChangesAsync(ct);

        return MatchResult.Ok;
    }

    public async Task<MatchResult> UnmatchAsync(Guid transactionId, CancellationToken ct = default)
    {
        var transaction = await db.BankTransactions.FirstOrDefaultAsync(t => t.Id == transactionId, ct);
        if (transaction is null) return MatchResult.Fail("Hareket bulunamadı.");

        var account = await db.BankAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == transaction.BankAccountId, ct);

        // Muhasebeleşmiş eşleşme silinmez, ters kayıtla kapatılır: defterden kayıt
        // çıkarmak denetim izini bozar.
        if (transaction.MatchStatus == BankMatchStatus.Matched && account is not null)
        {
            await PostAsync(transaction, account, ct, reverse: true);
            await ApplyToDocumentAsync(transaction, ct, reverse: true);
        }

        transaction.Unmatch();
        await db.SaveChangesAsync(ct);

        return MatchResult.Ok;
    }

    public async Task<MatchResult> IgnoreAsync(
        Guid transactionId, string reason, CancellationToken ct = default)
    {
        var transaction = await db.BankTransactions.FirstOrDefaultAsync(t => t.Id == transactionId, ct);
        if (transaction is null) return MatchResult.Fail("Hareket bulunamadı.");

        if (transaction.MatchStatus == BankMatchStatus.Matched)
            return MatchResult.Fail("Eşleşmiş hareket yok sayılamaz; önce eşleşmeyi geri alın.");

        var account = await db.BankAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == transaction.BankAccountId, ct);

        if (account is null) return MatchResult.Fail("Banka hesabı bulunamadı.");

        transaction.Ignore(reason);

        // Banka masrafı ve faiz de muhasebeye girmeli; yoksa banka bakiyesi defterle tutmaz.
        var expenseOrIncome = transaction.IsIncoming
            ? (Debit: account.LedgerAccountCode, Credit: ChartOfAccounts.DomesticSales)
            : (Debit: ChartOfAccounts.AdminExpenses, Credit: account.LedgerAccountCode);

        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            expenseOrIncome.Debit, expenseOrIncome.Credit, Math.Abs(transaction.Amount),
            $"Banka hareketi — {reason}", JournalEntryType.General,
            transaction.TransactionDate, account.Currency, transaction.Reference,
            transaction.Id, SourceType), ct);

        await db.SaveChangesAsync(ct);
        return MatchResult.Ok;
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    private async Task<int> AutoMatchAsync(
        BankAccount account, IReadOnlyList<BankTransaction> transactions,
        List<string> errors, CancellationToken ct)
    {
        var matched = 0;

        foreach (var transaction in transactions)
        {
            var candidates = await CandidatesAsync(transaction, ct);
            if (candidates.Count == 0) continue;

            var suggestion = BankStatementMatcher.Suggest(
                new BankLine(transaction.TransactionDate, transaction.Description,
                    transaction.Amount, transaction.Reference),
                candidates);

            if (suggestion is null) continue;

            if (suggestion.IsConfident)
            {
                // Muhasebeleştirme önce denenir, eşleşme sonra işaretlenir: sıra tersine
                // olsaydı kur eksikliğinde hareket "eşleşti" görünür ama yevmiyesi
                // olmazdı — banka bakiyesi defterle tutmaz.
                if (!await TryPostAsync(transaction, account, suggestion, errors, ct)) continue;

                transaction.Match(
                    suggestion.Candidate.TargetId, suggestion.Candidate.TargetType,
                    dateTime.Now, $"Otomatik: {suggestion.Reason}");

                // Elle eşleştirmeyle aynı: belgenin ödeme durumu da güncellenmeli,
                // yoksa fatura açık kalır ve yeniden eşleştirilebilir.
                await ApplyToDocumentAsync(transaction, ct);

                matched++;
            }
            else
            {
                // Emin olunmayan eşleşme kullanıcıya bırakılır; muhasebeye yazılmaz.
                transaction.Suggest(
                    suggestion.Candidate.TargetId, suggestion.Candidate.TargetType, suggestion.Reason);
            }
        }

        await db.SaveChangesAsync(ct);
        return matched;
    }

    /// <summary>
    /// Muhasebeleştirmeyi dener; kur eksikliği ya da kapalı dönem gibi <b>o satıra özgü</b>
    /// bir engelde satırı öneriye düşürür ve nedeni rapora yazar.
    ///
    /// <para>Neden tüm içe aktarımı düşürmüyoruz: beş yüz satırlık bir ekstrede tek bir
    /// dövizli hareketin kuru eksik diye hiçbir satırın aktarılmaması kullanıcıyı
    /// çıkmaza sokar. Neden sessizce geçmiyoruz: eşleşmeyen satır kullanıcıya
    /// görünmezse banka bakiyesi defterle sessizce ayrışır.</para>
    /// </summary>
    private async Task<bool> TryPostAsync(
        BankTransaction transaction, BankAccount account, MatchSuggestion suggestion,
        List<string> errors, CancellationToken ct)
    {
        try
        {
            await PostAsync(transaction, account, ct);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            // Eşleşme adayı korunuyor: kullanıcı kuru girip tek tıkla onaylayabilsin.
            transaction.Suggest(
                suggestion.Candidate.TargetId, suggestion.Candidate.TargetType, suggestion.Reason);

            errors.Add(
                $"{transaction.TransactionDate:dd.MM.yyyy} {transaction.Description}: "
                + $"otomatik eşleşme muhasebeleştirilemedi, öneriye alındı — {ex.Message}");

            return false;
        }
    }

    /// <summary>
    /// Adaylar hareketin yönüne göre değişir: gelen para açık faturayı kapatır, giden
    /// para hakedişi.
    /// </summary>
    private async Task<IReadOnlyList<MatchCandidate>> CandidatesAsync(
        BankTransaction transaction, CancellationToken ct)
    {
        if (transaction.IsIncoming)
        {
            var invoices = await db.LedgerInvoices.AsNoTracking()
                .Where(i => i.Balance > 0
                            && i.Status != InvoiceStatus.Draft
                            && i.Status != InvoiceStatus.Canceled
                            && i.Status != InvoiceStatus.Refunded)
                .Select(i => new { i.Id, i.Number, i.CustomerId, i.Balance, i.DueDate })
                .ToListAsync(ct);

            var customerIds = invoices.Where(i => i.CustomerId != null)
                .Select(i => i.CustomerId!.Value).Distinct().ToList();

            var customers = await db.Contacts.AsNoTracking()
                .Where(c => customerIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

            return invoices
                .Select(i => new MatchCandidate(
                    i.Id, "invoice", i.Number,
                    i.CustomerId is { } id ? customers.GetValueOrDefault(id, "") : "",
                    i.Balance, i.DueDate))
                .ToList();
        }

        var settlements = await db.CarrierSettlements.AsNoTracking()
            .Where(s => s.Status == SettlementStatus.Approved)
            .Select(s => new { s.Id, s.Number, s.VendorId, s.Total, s.AmountPaid, s.DueDate })
            .ToListAsync(ct);

        var vendorIds = settlements.Select(s => s.VendorId).Distinct().ToList();
        var vendors = await db.Vendors.AsNoTracking()
            .Where(v => vendorIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Name, ct);

        return settlements
            .Where(s => s.Total - s.AmountPaid > 0)
            .Select(s => new MatchCandidate(
                s.Id, "settlement", s.Number, vendors.GetValueOrDefault(s.VendorId, ""),
                s.Total - s.AmountPaid, s.DueDate))
            .ToList();
    }

    /// <summary>
    /// Eşleşmeyi belgenin kendisine de işler: gelen para faturayı, giden para hakedişi kapatır.
    ///
    /// <para><b>Neden şart:</b> eşleşme yalnızca yevmiye yazıyor ve hareketi işaretliyordu;
    /// faturaya hiç dokunulmuyordu. Sonuç: para tahsil edilmiş, 120 alacaklandırılmış ama
    /// fatura açık kalıyor, müşteri cari hesabında hâlâ borçlu görünüyor ve aynı fatura
    /// başka bir hareketle yeniden eşleştirilebiliyordu (aday süzgeci <c>Balance &gt; 0</c>).</para>
    ///
    /// <para>Yevmiye <see cref="PostAsync"/> tarafından zaten yazıldığı için burada
    /// yalnızca belgenin ödeme durumu güncelleniyor; <c>InvoiceService.RecordPaymentAsync</c>
    /// çağrılsaydı ikinci bir yevmiye üretilir ve tutar çift işlenirdi.</para>
    /// </summary>
    private async Task ApplyToDocumentAsync(
        BankTransaction transaction, CancellationToken ct, bool reverse = false)
    {
        if (transaction.MatchedId is not { } targetId) return;

        var amount = Math.Abs(transaction.Amount);

        if (transaction.MatchedType == "invoice")
        {
            var invoice = await db.LedgerInvoices.FirstOrDefaultAsync(i => i.Id == targetId, ct);
            if (invoice is null) return;

            if (reverse) invoice.ReversePayment(amount);
            else invoice.RecordPayment(amount, dateTime.Now);

            return;
        }

        if (transaction.MatchedType == "settlement")
        {
            var settlement = await db.CarrierSettlements.FirstOrDefaultAsync(s => s.Id == targetId, ct);
            if (settlement is null) return;

            if (reverse) settlement.ReversePayment(amount);
            else settlement.RecordPayment(amount, dateTime.Now, transaction.Reference);
        }
    }

    /// <summary>
    /// Eşleşmenin muhasebe kaydı: gelen tahsilat banka hesabını borçlandırır ve müşteri
    /// alacağını kapatır; giden ödeme tedarikçi borcunu kapatır.
    /// </summary>
    private async Task PostAsync(
        BankTransaction transaction, BankAccount account, CancellationToken ct, bool reverse = false)
    {
        var (debit, credit) = transaction.IsIncoming
            ? (account.LedgerAccountCode, ChartOfAccounts.AccountsReceivable)
            : (ChartOfAccounts.AccountsPayable, account.LedgerAccountCode);

        if (reverse) (debit, credit) = (credit, debit);

        var description = reverse
            ? $"Banka eşleşmesi geri alındı — {transaction.Description}"
            : $"Banka eşleşmesi — {transaction.Description}";

        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, Math.Abs(transaction.Amount), description,
            transaction.IsIncoming ? JournalEntryType.InvoicePayment : JournalEntryType.General,
            transaction.TransactionDate, account.Currency, transaction.Reference,
            transaction.Id, SourceType), ct);
    }

    // ── CSV ─────────────────────────────────────────────────────────────────────

    private sealed record CsvRow(DateOnly Date, string Description, long Amount, string? Reference, long? BalanceAfter);
    private sealed record CsvParse(IReadOnlyList<CsvRow> Rows, IReadOnlyList<string> Errors);

    /// <summary>
    /// <c>tarih;açıklama;tutar;referans;bakiye</c> — noktalı virgül ayraçlı, ilk satır
    /// başlık olabilir. Hatalı satır tüm dosyayı düşürmez, atlanır ve raporlanır:
    /// otuz satırlık ekstrede bir bozuk satır yüzünden hiçbir şey aktarılmaması
    /// kullanıcıyı çıkmaza sokar.
    /// </summary>
    private static CsvParse ParseCsv(string csv)
    {
        var rows = new List<CsvRow>();
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(csv)) return new CsvParse(rows, ["Dosya boş."]);

        var lines = csv.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim();
            if (line.Length == 0) continue;

            var parts = line.Split(';');

            // Başlık satırı: ilk hücre tarihe çevrilemiyorsa atla.
            if (parts.Length < 3 || !TryParseDate(parts[0], out var date))
            {
                if (index > 0) errors.Add($"{index + 1}. satır okunamadı.");
                continue;
            }

            if (!TryParseAmount(parts[2], out var amount) || amount == 0)
            {
                errors.Add($"{index + 1}. satırda tutar okunamadı.");
                continue;
            }

            var description = parts[1].Trim();
            if (description.Length == 0) description = "Açıklamasız hareket";

            long? balance = parts.Length > 4 && TryParseAmount(parts[4], out var parsedBalance)
                ? parsedBalance
                : null;

            rows.Add(new CsvRow(date, description, amount,
                parts.Length > 3 && parts[3].Trim().Length > 0 ? parts[3].Trim() : null, balance));
        }

        return new CsvParse(rows, errors);
    }

    private static bool TryParseDate(string value, out DateOnly date)
    {
        var trimmed = value.Trim().Trim('"');

        // Türk bankaları gg.aa.yyyy yazar; ISO biçimi de kabul edilir.
        string[] formats = ["dd.MM.yyyy", "dd/MM/yyyy", "yyyy-MM-dd", "dd.MM.yy"];

        return DateOnly.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture,
                   DateTimeStyles.None, out date)
               || DateOnly.TryParse(trimmed, CultureInfo.GetCultureInfo("tr-TR"), out date);
    }

    /// <summary>
    /// Tutarı kuruşa çevirir. Türkçe biçimde binlik ayracı nokta, ondalık virgüldür
    /// ("1.234,56"); İngilizce biçim de kabul edilir.
    /// </summary>
    private static bool TryParseAmount(string value, out long kurus)
    {
        kurus = 0;
        var trimmed = value.Trim().Trim('"').Replace(" ", "").Replace("TL", "", StringComparison.OrdinalIgnoreCase);
        if (trimmed.Length == 0) return false;

        var lastComma = trimmed.LastIndexOf(',');
        var lastDot = trimmed.LastIndexOf('.');

        // Hangisi sonda ise ondalık ayracıdır.
        var normalized = lastComma > lastDot
            ? trimmed.Replace(".", "").Replace(',', '.')
            : trimmed.Replace(",", "");

        if (!decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            return false;

        kurus = (long)Math.Round(amount * 100, MidpointRounding.AwayFromZero);
        return true;
    }
}
