using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Packing;

namespace Rota.Infrastructure.Services;

/// <inheritdoc cref="ICargoSheetService"/>
public sealed partial class CargoSheetService : ICargoSheetService
{
    /// <summary>Serbest planın kalem sınırı; fazlası zaten planlanamaz.</summary>
    private const int MaxRows = 300;

    /// <summary>Başlığın üstünde firma adı, tarih gibi satırlar olabilir.</summary>
    private const int HeaderSearchRows = 15;

    private const int MaxErrors = 50;

    private enum Field
    {
        Label, Sku, Length, Width, Height, Weight, TotalWeight, Quantity, Group, Stop, Stacking, Rotation, MaxOnTop, MaxTiers,
    }

    /// <summary>Sadeleştirilmiş başlık adları (küçük harf, aksansız, yalnız harf).</summary>
    private static readonly Dictionary<string, Field> Headers = new()
    {
        ["kalem"] = Field.Label, ["kalemadi"] = Field.Label, ["urun"] = Field.Label, ["urunadi"] = Field.Label,
        ["ad"] = Field.Label, ["adi"] = Field.Label, ["aciklama"] = Field.Label, ["malzeme"] = Field.Label,
        ["label"] = Field.Label, ["name"] = Field.Label, ["item"] = Field.Label, ["description"] = Field.Label,
        ["sku"] = Field.Sku, ["kod"] = Field.Sku, ["urunkodu"] = Field.Sku, ["stokkodu"] = Field.Sku, ["code"] = Field.Sku,
        ["uzunluk"] = Field.Length, ["boy"] = Field.Length, ["length"] = Field.Length,
        ["genislik"] = Field.Width, ["en"] = Field.Width, ["width"] = Field.Width,
        ["yukseklik"] = Field.Height, ["height"] = Field.Height,
        ["agirlik"] = Field.Weight, ["birimagirlik"] = Field.Weight, ["kg"] = Field.Weight,
        ["brutagirlik"] = Field.Weight, ["weight"] = Field.Weight,
        ["toplamagirlik"] = Field.TotalWeight, ["totalweight"] = Field.TotalWeight,
        ["adet"] = Field.Quantity, ["miktar"] = Field.Quantity, ["quantity"] = Field.Quantity, ["qty"] = Field.Quantity,
        ["grup"] = Field.Group, ["siparis"] = Field.Group, ["siparisno"] = Field.Group, ["musteri"] = Field.Group,
        ["group"] = Field.Group, ["order"] = Field.Group, ["customer"] = Field.Group,
        ["durak"] = Field.Stop, ["duraksirasi"] = Field.Stop, ["teslimsirasi"] = Field.Stop, ["stop"] = Field.Stop,
        ["istifleme"] = Field.Stacking, ["istif"] = Field.Stacking, ["stacking"] = Field.Stacking,
        ["dondurme"] = Field.Rotation, ["rotation"] = Field.Rotation,
        ["ustuneenfazla"] = Field.MaxOnTop, ["maxontop"] = Field.MaxOnTop,
        ["enfazlakat"] = Field.MaxTiers, ["kat"] = Field.MaxTiers, ["maxtiers"] = Field.MaxTiers,
    };

    private static readonly Dictionary<string, StackingRule> StackingNames = new()
    {
        ["ustunekonabilir"] = StackingRule.Stackable, ["serbest"] = StackingRule.Stackable, ["evet"] = StackingRule.Stackable,
        ["stackable"] = StackingRule.Stackable,
        ["ustunekonamaz"] = StackingRule.NotStackable, ["hayir"] = StackingRule.NotStackable,
        ["notstackable"] = StackingRule.NotStackable,
        ["kirilabilir"] = StackingRule.FragileTopOnly, ["fragile"] = StackingRule.FragileTopOnly,
        ["fragiletoponly"] = StackingRule.FragileTopOnly,
        ["enustte"] = StackingRule.MustBeOnTop, ["enustteolmali"] = StackingRule.MustBeOnTop,
        ["mustbeontop"] = StackingRule.MustBeOnTop,
    };

    private static readonly Dictionary<string, AllowedRotations> RotationNames = new()
    {
        ["yatayda"] = AllowedRotations.RotateXY, ["yalnizyatayda"] = AllowedRotations.RotateXY,
        ["rotatexy"] = AllowedRotations.RotateXY,
        ["yanyatirilabilir"] = AllowedRotations.All, ["serbest"] = AllowedRotations.All, ["all"] = AllowedRotations.All,
        ["dondurulemez"] = AllowedRotations.None, ["hayir"] = AllowedRotations.None, ["none"] = AllowedRotations.None,
    };

    public byte[] CreateTemplate()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Yük listesi");
        string[] headers =
        [
            "Kalem", "Ürün kodu", "Uzunluk (cm)", "Genişlik (cm)", "Yükseklik (cm)", "Ağırlık (kg)", "Adet",
            "Grup", "Durak", "İstifleme", "Döndürme", "Üstüne en fazla (kg)", "En fazla kat",
        ];
        for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).Value = headers[c];

        XLCellValue[][] samples =
        [
            ["Europalet", "PLT-1", 120, 80, 140, 350, 10, "Sipariş A", 1, "Üstüne konamaz", "Yatayda", Blank.Value, Blank.Value],
            ["Koli", "KOL-7", 60, 40, 40, 12.5, 48, "Sipariş B", 2, "Üstüne konabilir", "Yan yatırılabilir", Blank.Value, 5],
        ];
        for (var r = 0; r < samples.Length; r++)
            for (var c = 0; c < samples[r].Length; c++)
                sheet.Cell(r + 2, c + 1).Value = samples[r][c];

        var header = sheet.Range(1, 1, 1, headers.Length);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.LightBlue;
        sheet.SheetView.FreezeRows(1);
        sheet.Range(2, 10, MaxRows + 1, 10).CreateDataValidation()
            .List("\"Üstüne konabilir,Üstüne konamaz,Kırılabilir,En üstte\"", true);
        sheet.Range(2, 11, MaxRows + 1, 11).CreateDataValidation()
            .List("\"Yatayda,Yan yatırılabilir,Döndürülemez\"", true);
        sheet.Columns(1, headers.Length).Width = 17;

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public CargoSheetResult Read(Stream content, string defaultUnit)
    {
        XLWorkbook workbook;
        try { workbook = new XLWorkbook(content); }
        // Bozuk ya da Excel olmayan dosyada kitaplık pek çok farklı türde hata atar.
        catch (Exception) { return new([], ["Dosya açılamadı — geçerli bir .xlsx dosyası yükleyin."]); }

        using (workbook)
        {
            if (workbook.Worksheets.FirstOrDefault() is not { } sheet) return new([], ["Dosyada sayfa yok."]);

            var rows = sheet.RowsUsed().ToList();
            Dictionary<Field, (int Column, string? Unit)>? columns = null;
            var headerIndex = -1;
            for (var i = 0; i < Math.Min(rows.Count, HeaderSearchRows); i++)
            {
                var found = ReadHeader(rows[i]);
                if (!found.ContainsKey(Field.Length) || !found.ContainsKey(Field.Width) || !found.ContainsKey(Field.Height))
                    continue;
                (columns, headerIndex) = (found, i);
                break;
            }

            if (columns is null)
                return new([], ["Başlık satırı bulunamadı: Uzunluk, Genişlik ve Yükseklik sütunları olmalı. Örnek için şablonu indirin."]);

            var items = new List<ManualCargoInput>();
            var errors = new List<string>();
            foreach (var row in rows.Skip(headerIndex + 1))
            {
                if (columns.Values.All(c => row.Cell(c.Column).IsEmpty())) continue;
                if (items.Count == MaxRows)
                {
                    errors.Add($"En fazla {MaxRows} kalem alınır; {row.RowNumber()}. satırdan sonrası okunmadı.");
                    break;
                }

                var (item, error) = ReadRow(row, columns, defaultUnit);
                if (item is not null) items.Add(item);
                else if (errors.Count < MaxErrors) errors.Add($"{row.RowNumber()}. satır: {error}");
            }

            if (items.Count == 0 && errors.Count == 0) errors.Add("Başlığın altında dolu satır yok.");
            return new(items, errors);
        }
    }

    private static Dictionary<Field, (int Column, string? Unit)> ReadHeader(IXLRow row)
    {
        var found = new Dictionary<Field, (int, string?)>();
        foreach (var cell in row.CellsUsed())
        {
            var text = Text(cell);
            var unit = UnitPattern().Match(text) is { Success: true } match ? match.Groups[1].Value.ToLowerInvariant() : null;
            var name = Simplify(ParenthesesPattern().Replace(text, " "));
            if (Headers.TryGetValue(name, out var field)) found.TryAdd(field, (cell.Address.ColumnNumber, unit));
        }

        return found;
    }

    private static (ManualCargoInput? Item, string? Error) ReadRow(
        IXLRow row, Dictionary<Field, (int Column, string? Unit)> columns, string defaultUnit)
    {
        string? Value(Field field) => columns.TryGetValue(field, out var c) && Text(row.Cell(c.Column)) is { Length: > 0 } text
            ? text : null;
        bool Number(Field field, out double? value)
        {
            value = null;
            if (!columns.TryGetValue(field, out var c) || row.Cell(c.Column).IsEmpty()) return true;
            value = ToNumber(row.Cell(c.Column));
            return value is not null;
        }

        int? Millimetres(Field field)
        {
            if (!Number(field, out var value) || value is not > 0) return null;
            var factor = (columns[field].Unit ?? defaultUnit) switch { "m" => 1_000, "cm" => 10, _ => 1 };
            var mm = Math.Round(value.Value * factor);
            return mm is >= 1 and <= 100_000 ? (int)mm : null;
        }

        if (Millimetres(Field.Length) is not { } length || Millimetres(Field.Width) is not { } width
            || Millimetres(Field.Height) is not { } height)
            return (null, "uzunluk, genişlik ya da yükseklik eksik veya geçersiz.");

        if (!Number(Field.Quantity, out var quantity) || quantity is < 1 or > 500 || quantity % 1 is not (null or 0))
            return (null, "adet 1 ile 500 arasında tam sayı olmalı.");
        var count = (int)(quantity ?? 1);

        if (!Number(Field.Weight, out var weight) || !Number(Field.TotalWeight, out var totalWeight)
            || weight is < 0 || totalWeight is < 0)
            return (null, "ağırlık geçersiz.");

        if (!Number(Field.Stop, out var stop) || stop is < 1 or > 99 || stop % 1 is not (null or 0))
            return (null, "durak 1 ile 99 arasında tam sayı olmalı.");
        if (!Number(Field.MaxTiers, out var tiers) || tiers is < 1 or > 50 || tiers % 1 is not (null or 0))
            return (null, "en fazla kat 1 ile 50 arasında tam sayı olmalı.");
        if (!Number(Field.MaxOnTop, out var onTop) || onTop is < 0) return (null, "üstüne en fazla ağırlık geçersiz.");

        var stacking = StackingRule.Stackable;
        if (Value(Field.Stacking) is { } rule && !StackingNames.TryGetValue(Simplify(rule), out stacking))
            return (null, $"istifleme değeri tanınmadı: {rule}");
        var rotation = AllowedRotations.RotateXY;
        if (Value(Field.Rotation) is { } turn && !RotationNames.TryGetValue(Simplify(turn), out rotation))
            return (null, $"döndürme değeri tanınmadı: {turn}");

        static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
        var label = Value(Field.Label) ?? Value(Field.Sku) ?? $"Kalem {row.RowNumber()}";

        return (new ManualCargoInput(
            Cut(label, 256), length, width, height,
            Math.Round(weight ?? (totalWeight ?? 0) / count, 3), count,
            Value(Field.Sku) is { } sku ? Cut(sku, 64) : null, stacking, rotation,
            stacking == StackingRule.FragileTopOnly ? onTop : null,
            stacking is StackingRule.Stackable or StackingRule.FragileTopOnly ? (int?)tiers : null,
            Value(Field.Group) is { } group ? Cut(group, 64) : null, (int?)stop), null);
    }

    // Formüllü hücrede son hesaplanan değer okunur: formülü burada yeniden çalıştırmak, desteklenmeyen
    // bir işlevde bütün dosyayı düşürürdü.
    private static XLCellValue ValueOf(IXLCell cell) => cell.HasFormula ? cell.CachedValue : cell.Value;

    private static string Text(IXLCell cell) => ValueOf(cell).ToString(CultureInfo.InvariantCulture).Trim();

    private static double? ToNumber(IXLCell cell)
    {
        var value = ValueOf(cell);
        if (value.IsNumber) return value.GetNumber();

        // Metin hücre: "1.200", "1.200,5", "12,5" ve "12.5" biçimleri kabul edilir.
        var text = value.ToString(CultureInfo.InvariantCulture).Replace(" ", "");
        text = ThousandsPattern().IsMatch(text) || text.LastIndexOf(',') > text.LastIndexOf('.')
            ? text.Replace(".", "").Replace(',', '.')
            : text.Replace(",", "");
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
               && double.IsFinite(number) ? number : null;
    }

    /// <summary>Karşılaştırma için sadeleştirir: küçük harf, Türkçe harfler aksansız, yalnız harfler.</summary>
    private static string Simplify(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.Replace('ı', 'i').Replace('İ', 'i').ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (c is >= 'a' and <= 'z') builder.Append(c);
        return builder.ToString();
    }

    [GeneratedRegex(@"[\(\[]\s*(mm|cm|m)\s*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex UnitPattern();

    [GeneratedRegex(@"[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex ParenthesesPattern();

    [GeneratedRegex(@"^\d{1,3}(\.\d{3})+$")]
    private static partial Regex ThousandsPattern();
}
