using System.Globalization;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Ledger;

namespace Rota.Application.Features.Ledger.CurrentAccount;

public enum StatementFormat
{
    Pdf = 0,
    Excel = 1,
}

public sealed record StatementFile(byte[] Content, string FileName, string ContentType);

/// <summary>
/// Ekstreyi belge hâline getirir.
///
/// <para>Cari ekstre Türkiye'de müşteriye postalanan bir belgedir; ekranda görmek yetmez.
/// Ekran ve belge aynı hesaptan üretilir, yoksa müşteriye giden kâğıtla paneldeki bakiye
/// birbirini tutmaz.</para>
/// </summary>
public sealed record ExportStatementQuery(
    Guid PartyId, PartyKind Kind, StatementFormat Format,
    DateOnly? From = null, DateOnly? To = null) : IRequest<StatementFile?>;

internal sealed class ExportStatementHandler(
    ISender sender, IExcelService excel, IPdfReportService pdf)
    : IRequestHandler<ExportStatementQuery, StatementFile?>
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public async ValueTask<StatementFile?> Handle(
        ExportStatementQuery request, CancellationToken cancellationToken)
    {
        var statement = await sender.Send(
            new GetCurrentAccountStatementQuery(request.PartyId, request.Kind, request.From, request.To),
            cancellationToken);

        if (statement is null) return null;

        var stem = $"cari-ekstre_{Slug(statement.PartyName)}_{statement.From:yyyyMMdd}_{statement.To:yyyyMMdd}";

        var columns = new[] { "Tarih", "Belge No", "Açıklama", "Borç", "Alacak", "Bakiye" };

        // Açılış bakiyesi ilk satır olarak yazılır: ekstre onsuz okunduğunda bakiye
        // havada kalır.
        var rows = new List<object?[]>();
        rows.Add([statement.From, "—", "Devir (açılış bakiyesi)", null, null, Money(statement.OpeningBalance)]);

        rows.AddRange(statement.Lines.Select(l => new object?[]
        {
            l.Date, l.DocumentNo, $"{l.KindLabel} — {l.Description}",
            l.Debit == 0 ? null : Money(l.Debit),
            l.Credit == 0 ? null : Money(l.Credit),
            Money(l.RunningBalance),
        }));

        rows.Add([statement.To, "—", "TOPLAM",
            Money(statement.TotalDebit), Money(statement.TotalCredit), Money(statement.ClosingBalance)]);

        if (request.Format == StatementFormat.Excel)
        {
            var mappers = columns
                .Select((column, index) => (column, index))
                .ToDictionary(x => x.column, x => new Func<object?[], object?>(row => row[x.index]));

            var content = await excel.ExportAsync(rows, mappers, "Cari Ekstre");
            return new StatementFile(content, $"{stem}.xlsx",
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        }

        var subtitle =
            $"{statement.From:dd.MM.yyyy} – {statement.To:dd.MM.yyyy} · "
            + $"Bakiye: {Money(statement.BalanceAmount).ToString("N2", Turkish)} {statement.Currency} "
            + $"({statement.BalanceLabel})";

        var table = new PdfTable(
            $"Cari Hesap Ekstresi — {statement.PartyName}", subtitle, columns,
            rows.Select(r => (IReadOnlyList<string?>)r.Select(Format).ToList()).ToList(),
            Alignments: [false, false, false, true, true, true]);

        return new StatementFile(pdf.Render(table), $"{stem}.pdf", "application/pdf");
    }

    private static decimal Money(long kurus) => kurus / 100m;

    private static string? Format(object? value) => value switch
    {
        null => null,
        decimal d => d.ToString("N2", Turkish),
        DateOnly date => date.ToString("dd.MM.yyyy", Turkish),
        _ => value.ToString(),
    };

    /// <summary>Dosya adına giren ad: Türkçe harfler sadeleştirilir, boşluk tireye döner.</summary>
    private static string Slug(string name)
    {
        var upper = name.Trim().ToUpperInvariant();
        var chars = upper.Select(c => c switch
        {
            'İ' or 'I' => 'I', 'Ş' => 'S', 'Ğ' => 'G', 'Ü' => 'U', 'Ö' => 'O', 'Ç' => 'C',
            _ => char.IsLetterOrDigit(c) ? c : '-',
        });

        return string.Join('-', new string(chars.ToArray())
            .Split('-', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
    }
}
