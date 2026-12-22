using ClosedXML.Excel;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;
using Rota.Infrastructure.Services;

namespace Rota.Tests.Packing;

/// <summary>Excel yük listesi: şablon, başlık tanıma, birimler ve hatalı satırlar.</summary>
[TestFixture]
public sealed class CargoSheetTests
{
    private readonly CargoSheetService _service = new();

    private CargoSheetResult Read(string unit, params XLCellValue[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Liste");
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                sheet.Cell(r + 1, c + 1).Value = rows[r][c];
        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return _service.Read(stream, unit);
    }

    [Test]
    public void Template_can_be_read_back()
    {
        var result = _service.Read(new MemoryStream(_service.CreateTemplate()), "mm");

        Assert.Multiple(() =>
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Items, Has.Count.EqualTo(2));
            Assert.That(result.Items[0].LengthMm, Is.EqualTo(1_200), "başlıktaki cm birimi kullanılır");
            Assert.That(result.Items[0].StackingRule, Is.EqualTo(StackingRule.NotStackable));
            Assert.That(result.Items[1].AllowedRotations, Is.EqualTo(AllowedRotations.All));
            Assert.That(result.Items[1].MaxStackCount, Is.EqualTo(5));
            Assert.That(result.Items[1].DeliverySequence, Is.EqualTo(2));
        });
    }

    [Test]
    public void Headers_are_found_in_any_order_below_a_title()
    {
        var result = Read("cm",
            ["ACME A.Ş. yük listesi"],
            ["ADET", "Yükseklik", "EN", "Boy", "Toplam Ağırlık", "Müşteri"],
            [4, "40,5", 30, "1.200", 50, "Yılmaz"]);

        var item = result.Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That((item.LengthMm, item.WidthMm, item.HeightMm), Is.EqualTo((12_000, 300, 405)));
            Assert.That(item.Quantity, Is.EqualTo(4));
            Assert.That(item.WeightKg, Is.EqualTo(12.5), "toplam ağırlık adede bölünür");
            Assert.That(item.Group, Is.EqualTo("Yılmaz"));
        });
    }

    [Test]
    public void Broken_rows_are_reported_and_the_rest_is_kept()
    {
        var result = Read("mm",
            ["Kalem", "Uzunluk", "Genişlik", "Yükseklik", "Adet", "İstifleme"],
            ["A", 600, 400, 300, 1, "Kırılabilir"],
            ["B", 600, "yok", 300, 1, ""],
            ["C", 600, 400, 300, 1.5, ""],
            ["D", 600, 400, 300, 1, "belki"],
            ["E", 600, 400, 300, Blank.Value, Blank.Value]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Items.Select(i => i.Label), Is.EqualTo(new[] { "A", "E" }));
            Assert.That(result.Errors, Has.Count.EqualTo(3));
            Assert.That(result.Errors[0], Does.StartWith("3. satır"));
        });
    }

    [Test]
    public void A_file_that_is_not_a_load_list_explains_itself()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_service.Read(new MemoryStream([1, 2, 3]), "mm").Errors.Single(), Does.Contain(".xlsx"));
            Assert.That(Read("mm", ["Fatura", "Tutar"], ["1", 100]).Errors.Single(), Does.Contain("Başlık"));
        });
    }
}
