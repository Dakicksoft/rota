using Rota.Domain.Packing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;

namespace Rota.Infrastructure.Reports;

/// <summary>
/// Belge biçimli PDF'ler (QuestPDF): bordro zarfı, sözleşme, mutabakat mektubu.
///
/// <para>Üçü de aynı iskeleti paylaşıyor — firma başlığı, gövde, basım tarihli alt bilgi —
/// çünkü kurumsal evrakta tutarlılık okunabilirlikten önce gelir: aynı yerden çıkmış
/// belgeler aynı görünmeli.</para>
/// </summary>
public sealed class QuestPdfDocumentService(IDateTime dateTime, ICompanyClock clock) : IDocumentPdfService
{
    public byte[] RenderPayslip(PayslipDocument document) =>
        Compose($"{document.Year}/{document.Month:00} Ücret Pusulası", document.Issuer, content =>
            content.Column(column =>
            {
                column.Spacing(10);

                column.Item().Element(c => Fields(c,
                [
                    new DocumentField("Personel", document.EmployeeName),
                    new DocumentField("Sicil no", document.EmployeeNumber ?? "—"),
                    new DocumentField("T.C. kimlik no", document.NationalId ?? "—"),
                    new DocumentField("Dönem", $"{document.Month:00}/{document.Year}"),
                ]));

                column.Item().Element(c => AmountBlock(c, "Kazançlar", document.Earnings));
                column.Item().Element(c => AmountBlock(c, "Kesintiler", document.Deductions));

                column.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Medium);

                column.Item().Row(row =>
                {
                    row.RelativeItem().Text("NET ÖDENEN").SemiBold().FontSize(11);
                    row.ConstantItem(120).AlignRight()
                        .Text(Money(document.NetPay)).SemiBold().FontSize(11);
                });

                // İşverene maliyet zarfta bilgi olarak durur: personelin brütü ile şirketin
                // ödediği aynı sayı değildir ve bu fark en sık sorulan sorudur.
                column.Item().Row(row =>
                {
                    row.RelativeItem().Text("İşverene toplam maliyet")
                        .FontSize(8).FontColor(Colors.Grey.Darken1);
                    row.ConstantItem(120).AlignRight()
                        .Text(Money(document.EmployerCost)).FontSize(8).FontColor(Colors.Grey.Darken1);
                });

                column.Item().PaddingTop(24).Row(row =>
                {
                    row.RelativeItem().Column(signature =>
                    {
                        signature.Item().Text("Teslim alan").FontSize(8);
                        signature.Item().PaddingTop(22).LineHorizontal(0.7f);
                    });

                    row.ConstantItem(40);

                    row.RelativeItem().Column(signature =>
                    {
                        signature.Item().Text("İşveren / vekili").FontSize(8);
                        signature.Item().PaddingTop(22).LineHorizontal(0.7f);
                    });
                });
            }));

    public byte[] RenderContract(ContractDocument document) =>
        Compose(document.Title, document.Issuer, content =>
            content.Column(column =>
            {
                column.Spacing(10);

                column.Item().Element(c => Fields(c,
                [
                    new DocumentField("Sözleşme no", document.Number),
                    new DocumentField("Tür", document.Kind),
                    new DocumentField("Karşı taraf", document.PartyName),
                    new DocumentField("Yürürlük",
                        $"{document.StartsOn:dd.MM.yyyy} – "
                        + (document.EndsOn is { } end ? end.ToString("dd.MM.yyyy") : "süresiz")),
                    new DocumentField("Para birimi", document.Currency),
                    .. document.Summary,
                ]));

                if (document.Terms.Count > 0)
                {
                    column.Item().PaddingTop(6).Text("Maddeler").SemiBold().FontSize(10);

                    foreach (var (term, index) in document.Terms.Select((t, i) => (t, i)))
                    {
                        column.Item().Text(text =>
                        {
                            text.Span($"{index + 1}. {term.Label} — ").SemiBold();
                            text.Span(term.Value);
                        });
                    }
                }

                if (!string.IsNullOrWhiteSpace(document.Notes))
                    column.Item().PaddingTop(6).Text(document.Notes).FontSize(9);

                column.Item().PaddingTop(28).Row(row =>
                {
                    row.RelativeItem().Column(signature =>
                    {
                        signature.Item().Text(document.Issuer.Title).FontSize(8).SemiBold();
                        signature.Item().PaddingTop(22).LineHorizontal(0.7f);
                    });

                    row.ConstantItem(40);

                    row.RelativeItem().Column(signature =>
                    {
                        signature.Item().Text(document.PartyName).FontSize(8).SemiBold();
                        signature.Item().PaddingTop(22).LineHorizontal(0.7f);
                    });
                });
            }));

    public byte[] RenderReconciliationLetter(ReconciliationLetter letter) =>
        Compose("Mutabakat Mektubu", letter.Issuer, content =>
            content.Column(column =>
            {
                column.Spacing(10);

                column.Item().AlignRight().Text($"{letter.IssuedOn:dd.MM.yyyy}").FontSize(9);
                column.Item().Text($"Sayın {letter.PartyName},").SemiBold();

                column.Item().Text(
                    $"{letter.Year}/{letter.Month:00} dönemi için {letter.Kind.ToLowerInvariant()} "
                    + "mutabakatı talebimizdir. Kayıtlarımızda görünen tutar aşağıdadır.");

                column.Item().PaddingVertical(6).Background(Colors.Grey.Lighten4).Padding(10).Row(row =>
                {
                    row.RelativeItem().Text("Kayıtlarımızdaki bakiye").SemiBold();
                    row.ConstantItem(140).AlignRight()
                        .Text($"{Money(letter.OurAmount)} {letter.Currency}").SemiBold().FontSize(12);
                });

                column.Item().Text(
                    "Tutarın kayıtlarınızla uyumlu olup olmadığını bildirmenizi rica ederiz. "
                    + "Uyumsuzluk hâlinde farkın kaynağını belirtmeniz süreci hızlandırır.");

                if (!string.IsNullOrWhiteSpace(letter.ResponseUrl))
                    column.Item().Text(text =>
                    {
                        text.Span("Yanıtınızı çevrimiçi iletebilirsiniz: ").FontSize(9);
                        text.Span(letter.ResponseUrl).FontSize(9).SemiBold();
                    });

                column.Item().PaddingTop(6).Text($"Mutabakat no: {letter.Number}")
                    .FontSize(8).FontColor(Colors.Grey.Darken1);

                column.Item().PaddingTop(24).Text("Saygılarımızla,");
                column.Item().Text(letter.Issuer.Title).SemiBold();
            }));

    public byte[] RenderInvoice(InvoiceDocument document) =>
        Compose($"Fatura — {document.Number}", document.Issuer, content =>
            content.Column(column =>
            {
                column.Spacing(10);

                // ── Taraflar ve tarihler ──────────────────────────────────
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(left =>
                    {
                        left.Item().Text("SAYIN").FontSize(8).FontColor(Colors.Grey.Darken1);
                        left.Item().Text(document.CustomerName).SemiBold();

                        if (!string.IsNullOrWhiteSpace(document.CustomerVkn))
                            left.Item().Text($"VKN: {document.CustomerVkn}").FontSize(9);
                    });

                    row.ConstantItem(190).Column(right =>
                    {
                        right.Item().AlignRight().Text($"Fatura no: {document.Number}").SemiBold();
                        right.Item().AlignRight()
                            .Text($"Düzenleme: {document.IssueDate:dd.MM.yyyy}").FontSize(9);

                        if (document.DueDate is { } due)
                            right.Item().AlignRight().Text($"Vade: {due:dd.MM.yyyy}").FontSize(9);

                        right.Item().AlignRight().Text(document.StatusLabel)
                            .FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                });

                // ── Kalemler ──────────────────────────────────────────────
                column.Item().PaddingTop(6).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(4);   // açıklama
                        columns.ConstantColumn(60);  // miktar
                        columns.ConstantColumn(75);  // birim fiyat
                        columns.ConstantColumn(45);  // KDV
                        columns.ConstantColumn(80);  // tutar
                    });

                    table.Header(header =>
                    {
                        HeaderCell(header, "Açıklama");
                        HeaderCell(header, "Miktar", right: true);
                        HeaderCell(header, "Birim fiyat", right: true);
                        HeaderCell(header, "KDV", right: true);
                        HeaderCell(header, "Tutar", right: true);
                    });

                    foreach (var line in document.Lines)
                    {
                        BodyCell(table, line.Description, Colors.Black);
                        BodyCell(table, $"{line.Quantity:0.##} {line.Unit}".Trim(), Colors.Black, right: true);
                        BodyCell(table, Money(line.UnitPrice), Colors.Black, right: true);
                        BodyCell(table, $"%{line.TaxRate:0.##}", Colors.Black, right: true);
                        BodyCell(table, Money(line.LineTotal), Colors.Black, right: true);
                    }
                });

                // ── Toplamlar ─────────────────────────────────────────────
                column.Item().PaddingTop(4).AlignRight().Column(totals =>
                {
                    TotalRow(totals, "Ara toplam", document.Subtotal, document.Currency);
                    TotalRow(totals, "KDV", document.TaxTotal, document.Currency);

                    // Tevkifat yalnızca varsa gösteriliyor: sıfır satır, tevkifatsız
                    // faturada "bu ne" sorusu doğuruyor.
                    if (document.WithheldVat != 0)
                        TotalRow(totals, "Tevkif edilen KDV", -document.WithheldVat, document.Currency);

                    totals.Item().PaddingTop(4).BorderTop(1).BorderColor(Colors.Grey.Medium)
                        .PaddingTop(4).Row(row =>
                        {
                            row.ConstantItem(150).Text("GENEL TOPLAM").SemiBold();
                            row.ConstantItem(110).AlignRight()
                                .Text($"{Money(document.Total)} {document.Currency}").SemiBold().FontSize(12);
                        });

                    if (document.AmountPaid != 0)
                    {
                        TotalRow(totals, "Tahsil edilen", document.AmountPaid, document.Currency);
                        TotalRow(totals, "Kalan bakiye", document.Balance, document.Currency, bold: true);
                    }
                });

                if (!string.IsNullOrWhiteSpace(document.Notes))
                {
                    column.Item().PaddingTop(8).Text("Not").FontSize(8).FontColor(Colors.Grey.Darken1);
                    column.Item().Text(document.Notes).FontSize(9);
                }

                // Bu ibare bilerek var: resmî belge GİB'e giden UBL-TR XML'i, bu PDF onun
                // insan-okur karşılığı. İkisini karıştırmak, mükellefin elinde geçersiz bir
                // belgeyi resmî sanması demek olurdu.
                column.Item().PaddingTop(14).Text(
                        "Bu çıktı bilgi amaçlıdır. Resmî e-Fatura/e-Arşiv belgesi elektronik "
                        + "ortamda iletilmektedir.")
                    .FontSize(7).FontColor(Colors.Grey.Darken1);
            }));

    private static void TotalRow(ColumnDescriptor column, string label, long amount, string currency, bool bold = false)
    {
        column.Item().Row(row =>
        {
            var l = row.ConstantItem(150).Text(label).FontSize(9);
            var v = row.ConstantItem(110).AlignRight().Text($"{Money(amount)} {currency}").FontSize(9);

            if (bold) { l.SemiBold(); v.SemiBold(); }
        });
    }

    public byte[] RenderLoadPlan(LoadPlanDocument document) =>
        Compose($"Yükleme Planı — {document.PlanName}", document.Issuer, content =>
            content.Column(column =>
            {
                column.Spacing(10);

                column.Item().Element(c => Fields(c,
                [
                    new DocumentField("Plan no", document.PlanNumber),
                    new DocumentField("Araç", document.VehicleLabel),
                    .. document.SourceLabel is { } source
                        ? new[] { new DocumentField("Kaynak", source) }
                        : [],
                    new DocumentField("Kasa (U×G×Y)",
                        $"{document.BayLengthMm:N0} × {document.BayWidthMm:N0} × {document.BayHeightMm:N0} mm"),
                    new DocumentField("Hazırlanma",
                        clock.Format(document.CreatedAt, "dd.MM.yyyy HH:mm") ?? "—"),
                    .. WorkOrderFields(document.WorkOrder),
                ]));

                // ── Özet şerit ────────────────────────────────────────────
                column.Item().PaddingTop(4).Row(row =>
                {
                    Metric(row, "Hacim doluluğu", $"{document.VolumeUtilizationPercent:0.0}%");
                    Metric(row, "Ağırlık doluluğu",
                        $"{document.WeightUtilizationPercent:0.0}%");
                    Metric(row, "Toplam ağırlık",
                        $"{document.TotalWeightKg:N0} / {document.MaxPayloadKg:N0} kg");
                    Metric(row, "Aks dengesi",
                        document.IsAxleBalanceValid ? "Uygun" : "LİMİT DIŞI",
                        document.IsAxleBalanceValid ? Colors.Grey.Darken3 : Colors.Red.Darken2);
                });

                if (document.Floor is { } floor)
                {
                    column.Item().Row(row =>
                    {
                        Metric(row, "Yük boyu",
                            $"{floor.LoadLengthMm / 1_000.0:0.00} / {document.BayLengthMm / 1_000.0:0.00} m");
                        Metric(row, "Yük metresi (LDM)", $"{floor.LoadingMetres:0.00}");
                        Metric(row, "Euro palet yeri", $"{floor.PalletPlacesUsed} / {floor.PalletPlacesTotal}");
                        Metric(row, "Kapıda boş kalan", $"{floor.DoorGapMm / 1_000.0:0.00} m");
                        Metric(row, "Ağırlık ön / arka yarı",
                            $"%{floor.FrontHalfWeightPercent:0} / %{100 - floor.FrontHalfWeightPercent:0}");
                    });

                    if (floor.DeckHeightMm is { } deck)
                    {
                        column.Item().Row(row =>
                        {
                            Metric(row, "Yük yüksekliği",
                                $"{floor.LoadTopMm / 1_000.0:0.00} / {document.BayHeightMm / 1_000.0:0.00} m");
                            Metric(row, "Taban yüksekliği", $"{deck / 1_000.0:0.00} m");
                            Metric(row, "Yükün yerden yüksekliği",
                                $"{(floor.LoadTopAboveGroundMm ?? 0) / 1_000.0:0.00} m",
                                floor.ExceedsRoadHeight ? Colors.Red.Darken2 : Colors.Grey.Darken3);
                            Metric(row, "Ağırlık merkezi yerden",
                                $"{(floor.CentreOfGravityAboveGroundMm ?? 0) / 1_000.0:0.00} m");
                        });
                    }
                }

                column.Item().Text(
                        $"Ön aks {document.FrontAxleLoadKg:N0} kg · Arka aks {document.RearAxleLoadKg:N0} kg"
                        + (document.LateralOffsetPercent is { } lateral
                            ? $" · Yanal kaçıklık %{lateral:0.0}" : "")
                        + (document.LongitudinalPositionPercent is { } longitudinal
                            ? $" · Boyuna konum %{longitudinal:0.0}" : ""))
                    .FontSize(8).FontColor(Colors.Grey.Darken1);

                if (document.Axles is { } axles) column.Item().PaddingTop(2).Element(c => AxleTable(c, axles));

                if (!document.IsAxleBalanceValid || document.UnplacedCount > 0)
                {
                    column.Item().PaddingTop(2).Background(Colors.Red.Lighten5)
                        .Border(0.7f).BorderColor(Colors.Red.Medium).Padding(8)
                        .Column(warn =>
                        {
                            warn.Item().Text("Dikkat").SemiBold().FontColor(Colors.Red.Darken2).FontSize(9);

                            if (!document.IsAxleBalanceValid)
                                warn.Item().Text(
                                        "Aks yükü limit dışında — yükleme sırasını değiştirmeden yola çıkmayın.")
                                    .FontSize(9);

                            if (document.UnplacedCount > 0)
                                warn.Item().Text(
                                        $"{document.UnplacedCount} kalem kasaya sığmadı"
                                        + (string.IsNullOrWhiteSpace(document.UnplacedItems)
                                            ? "." : $": {document.UnplacedItems}"))
                                    .FontSize(9);
                        });
                }

                // ── Görseller ─────────────────────────────────────────────
                if (document.Views.Count > 0)
                {
                    column.Item().PaddingTop(6).Text("Yerleşim görünümleri").SemiBold().FontSize(10);

                    // İkişerli satırlar: A4'te görüntüler tek sayfaya ancak böyle sığar
                    // ve her biri kutuların okunabildiği büyüklükte kalır.
                    foreach (var pair in document.Views.Chunk(2))
                    {
                        column.Item().Row(row =>
                        {
                            foreach (var view in pair)
                            {
                                row.RelativeItem().Padding(3).Column(cell =>
                                {
                                    cell.Item().Border(0.7f).BorderColor(Colors.Grey.Medium)
                                        .Image(view.Image).FitWidth();
                                    cell.Item().PaddingTop(2).AlignCenter()
                                        .Text(view.Label).FontSize(8).FontColor(Colors.Grey.Darken1);
                                });
                            }

                            // Tek görüntü kalırsa satırı dengele; yoksa görsel iki kat genişler.
                            if (pair.Length == 1) row.RelativeItem();
                        });
                    }
                }

                // ── Yükleme listesi ───────────────────────────────────────
                column.Item().PaddingTop(8).Text("Yükleme sırası").SemiBold().FontSize(10);
                column.Item().Text(
                        "Kalemler yerleştirme sırasıyla listelenmiştir; kasaya bu sırayla yükleyin.")
                    .FontSize(8).FontColor(Colors.Grey.Darken1);

                column.Item().PaddingTop(4).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(26);   // sıra
                        columns.RelativeColumn(3);    // kalem
                        columns.RelativeColumn(2);    // sipariş
                        columns.ConstantColumn(96);   // ölçü
                        columns.ConstantColumn(56);   // ağırlık
                    });

                    table.Header(header =>
                    {
                        HeaderCell(header, "#");
                        HeaderCell(header, "Kalem");
                        HeaderCell(header, "Sipariş");
                        HeaderCell(header, "U×G×Y (mm)");
                        HeaderCell(header, "kg", right: true);
                    });

                    foreach (var row in document.Rows)
                    {
                        var faded = row.Placed ? Colors.Black : Colors.Red.Darken2;

                        BodyCell(table, row.Sequence.ToString(), faded);
                        BodyCell(table, row.Label + (row.Placed ? "" : "  (sığmadı)"), faded);
                        BodyCell(table, row.OrderReference ?? row.Sku ?? "—", faded);

                        // Sığmayan kalemin ölçüsü saklanmıyor; sıfır yazmak "hacimsiz"
                        // izlenimi verirdi.
                        BodyCell(table, row.Placed
                            ? $"{row.LengthMm}×{row.WidthMm}×{row.HeightMm}" : "—", faded);
                        BodyCell(table, row.Placed ? row.WeightKg.ToString("N1") : "—", faded, right: true);
                    }
                });

                if (document.WorkOrder is { } order
                    && (!string.IsNullOrWhiteSpace(order.Materials) || !string.IsNullOrWhiteSpace(order.Notes)))
                {
                    column.Item().PaddingTop(8).Border(0.7f).BorderColor(Colors.Grey.Lighten1).Padding(8)
                        .Column(box =>
                        {
                            if (!string.IsNullOrWhiteSpace(order.Materials))
                            {
                                box.Item().Text("Kullanılan malzeme").SemiBold().FontSize(9);
                                box.Item().Text(order.Materials).FontSize(9);
                            }

                            if (!string.IsNullOrWhiteSpace(order.Notes))
                            {
                                box.Item().PaddingTop(4).Text("Notlar").SemiBold().FontSize(9);
                                box.Item().Text(order.Notes).FontSize(9);
                            }
                        });
                }

                // İş emri varsa imzalar depo ve ihracat sorumlusuyla, adları basılı; yoksa
                // eski iki kutu (yükleyen, sürücü).
                (string Role, string? Name)[] signatures = document.WorkOrder is { IsEmpty: false } wo
                    ? [("Depo sorumlusu", wo.WarehouseResponsible), ("İhracat sorumlusu", wo.ExportResponsible), ("Sürücü", wo.DriverName)]
                    : [("Yükleyen", null), ("Sürücü", null)];

                column.Item().PaddingTop(20).ShowEntire().Row(row =>
                {
                    for (var i = 0; i < signatures.Length; i++)
                    {
                        if (i > 0) row.ConstantItem(30);

                        var (role, name) = signatures[i];
                        row.RelativeItem().Column(signature =>
                        {
                            signature.Item().Text(role).FontSize(8);
                            signature.Item().Text(string.IsNullOrWhiteSpace(name) ? " " : name).FontSize(9).SemiBold();
                            signature.Item().PaddingTop(20).LineHorizontal(0.7f);
                            signature.Item().Text("İmza / tarih").FontSize(7).FontColor(Colors.Grey.Darken1);
                        });
                    }
                });

                // ── Adım sayfaları ────────────────────────────────────────
                if (document.Steps is { Count: > 0 } steps)
                {
                    column.Item().PageBreak();
                    column.Item().Text("Yükleme adımları").SemiBold().FontSize(12);
                    column.Item().Text(
                            "Her görüntü o adımın sonunda kasanın durumunu gösterir; adımın kalemleri vurgulu, "
                            + "öncekiler soluktur. Numaralar kutu etiketleriyle aynıdır.")
                        .FontSize(8).FontColor(Colors.Grey.Darken1);

                    // İkişerli satırlar: A4'te sayfa başına altı adım okunur büyüklükte kalır.
                    foreach (var pair in steps.Chunk(2))
                    {
                        column.Item().ShowEntire().Row(row =>
                        {
                            foreach (var page in pair)
                                row.RelativeItem().Padding(3).Element(cell => StepCard(cell, page));

                            if (pair.Length == 1) row.RelativeItem();
                        });
                    }
                }

                // ── Palet föyleri ve etiketleri ───────────────────────────
                if (document.Pallets is { Count: > 0 } pallets)
                {
                    column.Item().PageBreak();
                    column.Item().Text("Palet föyleri").SemiBold().FontSize(12);
                    column.Item().Text(
                            "Kat planları üstten görünüştür; koyu çerçeve paletin kenarıdır. Aynı olan katlar tek çizimle gösterilir.")
                        .FontSize(8).FontColor(Colors.Grey.Darken1);

                    foreach (var sheet in pallets)
                        column.Item().ShowEntire().Element(cell => PalletSheet(cell, sheet, pallets.Count));

                    // Sayfada iki etiket: ortadan kesilince A5, standart palet etiketi boyu.
                    foreach (var pair in pallets.Chunk(2))
                    {
                        column.Item().PageBreak();
                        foreach (var sheet in pair)
                            column.Item().Element(cell => PalletLabel(cell, document, sheet, pallets.Count));
                    }
                }
            }));

    private static void PalletSheet(IContainer container, LoadPlanPalletSheet sheet, int total)
    {
        var pallet = sheet.Pallet;
        container.Border(0.7f).BorderColor(Colors.Grey.Lighten1).Padding(6).Column(cell =>
        {
            cell.Spacing(3);
            cell.Item().Row(row =>
            {
                row.RelativeItem().Text(text =>
                {
                    text.Span($"Palet {pallet.Number} / {total}  ").SemiBold().FontSize(10);
                    text.Span($"{pallet.Code} · {pallet.Type.Name}").FontSize(9);
                });
                row.ConstantItem(170).AlignRight().Text(sheet.Sequence is { } n ? $"Yükleme sırası #{n}" : "ARACA SIĞMADI")
                    .FontSize(9).SemiBold().FontColor(sheet.Sequence is null ? Colors.Red.Darken2 : Colors.Grey.Darken3);
            });
            cell.Item().Text(
                    $"{pallet.LengthMm}×{pallet.WidthMm}×{pallet.HeightMm} mm · yük {pallet.LoadKg:N1} kg · "
                    + $"brüt {pallet.GrossKg:N1} kg · doluluk %{pallet.FillPercent:0.0}"
                    + (sheet.OrderNumber is { } order ? $" · sipariş {order}" : "")
                    + (pallet.DeliverySequence is { } stop ? $" · {stop}. durak" : ""))
                .FontSize(8).FontColor(Colors.Grey.Darken1);

            cell.Item().Row(row =>
            {
                row.RelativeItem(3).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(34);
                        c.RelativeColumn(3);
                        c.RelativeColumn(2);
                        c.ConstantColumn(48);
                    });
                    foreach (var group in pallet.Items.GroupBy(i => (i.Label, i.Sku, Size: SizeOf(i))))
                    {
                        Cell(table, $"{group.Count()} ×");
                        Cell(table, group.Key.Sku is { } sku ? $"{group.Key.Label} ({sku})" : group.Key.Label);
                        Cell(table, group.Key.Size);
                        Cell(table, $"{group.Sum(i => i.WeightKg):N1} kg", right: true);
                    }
                });
                row.ConstantItem(8);
                row.RelativeItem(4).Row(layers =>
                {
                    layers.Spacing(4);
                    var distinct = PalletLayers(pallet);
                    foreach (var layer in distinct.Take(4))
                        layers.RelativeItem().Column(c =>
                        {
                            c.Item().Height(70).Svg(LayerSvg(pallet, layer.Items)).FitArea();
                            c.Item().Text(layer.Name).FontSize(7).FontColor(Colors.Grey.Darken1);
                        });
                    if (distinct.Count > 4)
                        layers.ConstantItem(34).AlignMiddle().Text($"+{distinct.Count - 4} kat").FontSize(7);
                });
            });
        });

        static void Cell(TableDescriptor table, string text, bool right = false)
        {
            var cell = table.Cell().BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(1.5f);
            (right ? cell.AlignRight() : cell).Text(text).FontSize(8);
        }
    }

    /// <summary>Ölçü, kolinin yönünden bağımsız: çevrilmiş aynı koli listede iki satır olmasın.</summary>
    private static string SizeOf(Rota.Domain.Packing.PalletItem i) =>
        $"{Math.Max(i.LengthMm, i.WidthMm)}×{Math.Min(i.LengthMm, i.WidthMm)}×{i.HeightMm}";

    /// <summary>Katlar (aynı yükseklikte başlayan koliler); art arda aynı dizilenler birleştirilir.</summary>
    private static List<(string Name, List<Rota.Domain.Packing.PalletItem> Items)> PalletLayers(
        Rota.Domain.Packing.PalletLoad pallet)
    {
        var layers = new List<(int First, int Last, string Key, List<Rota.Domain.Packing.PalletItem> Items)>();
        foreach (var (group, index) in pallet.Items.GroupBy(i => i.Z).OrderBy(g => g.Key).Select((g, n) => (g, n + 1)))
        {
            var items = group.OrderBy(i => i.X).ThenBy(i => i.Y).ToList();
            var key = string.Join(";", items.Select(i => $"{i.X},{i.Y},{i.LengthMm},{i.WidthMm},{i.Label}"));
            if (layers.Count > 0 && layers[^1].Key == key) layers[^1] = layers[^1] with { Last = index };
            else layers.Add((index, index, key, items));
        }

        return layers.Select(l => (l.First == l.Last ? $"{l.First}. kat" : $"{l.First}–{l.Last}. kat", l.Items)).ToList();
    }

    private static string LayerSvg(Rota.Domain.Packing.PalletLoad pallet, List<Rota.Domain.Packing.PalletItem> items)
    {
        string[] fills = ["#cfe3f7", "#ffe1c2", "#d3efd9", "#f5d3dc", "#e3d9f6", "#fdf0b8"];
        var colours = pallet.Items.Select(i => i.Label).Distinct()
            .Select((label, n) => (label, n)).ToDictionary(x => x.label, x => fills[x.n % fills.Length]);

        int baseX = (pallet.LengthMm - pallet.Type.LengthMm) / 2, baseY = (pallet.WidthMm - pallet.Type.WidthMm) / 2;
        var svg = new System.Text.StringBuilder(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"-10 -10 {pallet.LengthMm + 20} {pallet.WidthMm + 20}\">");
        foreach (var i in items)
            svg.Append($"<rect x=\"{i.X}\" y=\"{i.Y}\" width=\"{i.LengthMm}\" height=\"{i.WidthMm}\" "
                       + $"fill=\"{colours[i.Label]}\" stroke=\"#5b6670\" stroke-width=\"6\"/>");
        svg.Append($"<rect x=\"{baseX}\" y=\"{baseY}\" width=\"{pallet.Type.LengthMm}\" height=\"{pallet.Type.WidthMm}\" "
                   + "fill=\"none\" stroke=\"#1f2933\" stroke-width=\"14\"/></svg>");
        return svg.ToString();
    }

    private static void PalletLabel(
        IContainer container, LoadPlanDocument document, LoadPlanPalletSheet sheet, int total)
    {
        var pallet = sheet.Pallet;
        container.Height(315).Border(1.5f).Padding(14).Column(cell =>
        {
            cell.Spacing(6);
            cell.Item().Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(document.Issuer.Title).FontSize(11).SemiBold();
                    c.Item().Text($"{document.PlanName} · {document.PlanNumber}").FontSize(8).FontColor(Colors.Grey.Darken1);
                });
                row.ConstantItem(150).AlignRight().Text(pallet.Code).FontSize(22).Bold();
            });
            cell.Item().LineHorizontal(1);
            cell.Item().Row(row =>
            {
                Big(row, "Palet", $"{pallet.Number} / {total}");
                Big(row, "Durak", pallet.DeliverySequence?.ToString() ?? "—");
                Big(row, "Yükleme sırası", sheet.Sequence is { } n ? $"#{n}" : "—");
            });
            cell.Item().Row(row =>
            {
                Big(row, "Brüt", $"{pallet.GrossKg:N0} kg");
                Big(row, "Yükseklik", $"{pallet.HeightMm / 1_000.0:0.00} m");
                Big(row, "Koli", $"{pallet.Items.Count}");
            });
            cell.Item().LineHorizontal(1);
            cell.Item().Text($"Araç: {document.VehicleLabel}"
                             + (sheet.OrderNumber is { } order ? $"   Sipariş: {order}" : "")).FontSize(10);
            var contents = pallet.Items.GroupBy(i => i.Label).Select(g => $"{g.Count()} × {g.Key}").ToList();
            cell.Item().Text(string.Join(", ", contents.Take(6)) + (contents.Count > 6 ? $" ve {contents.Count - 6} kalem daha" : ""))
                .FontSize(9).ClampLines(3);
            if (!pallet.CanCarryPallet)
                cell.Item().Text("ÜSTÜNE PALET KOYMAYIN").FontSize(14).Bold().FontColor(Colors.Red.Darken2);
        });

        static void Big(RowDescriptor row, string label, string value) => row.RelativeItem().Column(c =>
        {
            c.Item().Text(label).FontSize(8).FontColor(Colors.Grey.Darken1);
            c.Item().Text(value).FontSize(22).Bold();
        });
    }

    private static void StepCard(IContainer container, LoadPlanStepPage page)
    {
        var step = page.Step;
        container.Border(0.7f).BorderColor(Colors.Grey.Lighten1).Padding(4).Column(cell =>
        {
            cell.Spacing(2);

            if (page.Image is { Length: > 0 } image)
                cell.Item().Height(150).AlignCenter().Image(image).FitArea();

            cell.Item().Text(text =>
            {
                text.Span($"Adım {step.Number}  ").SemiBold().FontSize(9);
                text.Span($"{step.Count} × {step.Label}").FontSize(9);
            });

            var range = step.FirstSequence == step.LastSequence
                ? $"#{step.FirstSequence}" : $"#{step.FirstSequence}–{step.LastSequence}";
            var stop = step.DeliverySequence is { } d ? $" · {d}. durak" : "";
            cell.Item().Text($"{range} · {step.Location}{stop}").FontSize(8).FontColor(Colors.Grey.Darken1);
        });
    }

    private static DocumentField[] WorkOrderFields(LoadPlanWorkOrder? order)
    {
        if (order is null) return [];

        var fields = new List<DocumentField>();
        if (!string.IsNullOrWhiteSpace(order.Reference)) fields.Add(new("İş emri no", order.Reference));
        if (order.LoadingDate is { } date) fields.Add(new("Yükleme tarihi", date.ToString("dd.MM.yyyy")));
        if (!string.IsNullOrWhiteSpace(order.Plate))
            fields.Add(new("Plaka", string.IsNullOrWhiteSpace(order.TrailerPlate)
                ? order.Plate : $"{order.Plate} / {order.TrailerPlate}"));
        else if (!string.IsNullOrWhiteSpace(order.TrailerPlate)) fields.Add(new("Dorse plakası", order.TrailerPlate));
        if (!string.IsNullOrWhiteSpace(order.DriverName)) fields.Add(new("Sürücü", order.DriverName));
        if (Route(order.LoadingPlace, order.LoadingCountry) is { } from) fields.Add(new("Yükleme yeri", from));
        if (Route(order.DeliveryPlace, order.DeliveryCountry) is { } to) fields.Add(new("Teslim yeri", to));
        if (!string.IsNullOrWhiteSpace(order.ContainerNumber)) fields.Add(new("Konteyner no", order.ContainerNumber));
        if (!string.IsNullOrWhiteSpace(order.SealNumber)) fields.Add(new("Mühür no", order.SealNumber));
        return [.. fields];

        static string? Route(string? place, string? country) =>
            string.Join(" · ", new[] { place, country }.Where(t => !string.IsNullOrWhiteSpace(t))) is { Length: > 0 } text
                ? text : null;
    }

    public byte[] RenderProofOfDelivery(ProofOfDeliveryDocument document) =>
        Compose($"Teslim Kanıtı — {document.OrderNumber}", document.Issuer, content =>
            content.Column(column =>
            {
                column.Spacing(10);

                column.Item().Element(c => Fields(c, document.Summary));

                if (document.Items.Count == 0)
                {
                    column.Item().PaddingTop(8).Text("Bu sipariş için yüklenmiş teslim kanıtı yok.")
                        .Italic().FontColor(Colors.Grey.Darken1);

                    return;
                }

                foreach (var item in document.Items)
                {
                    // Kanıt kâğıt ortasında bölünmemeli: imzanın yarısı bir sayfada, kalanı
                    // ötekinde olan bir belge, itiraz edildiğinde tam olarak tartışılacak şey.
                    column.Item().PaddingTop(6).Column(cell =>
                    {
                        cell.Item().Row(row =>
                        {
                            row.RelativeItem().Text(item.Label).SemiBold().FontSize(10);

                            if (item.At is { } at)
                                row.ConstantItem(140).AlignRight()
                                    .Text(clock.Format(at, "dd.MM.yyyy HH:mm"))
                                    .FontSize(8).FontColor(Colors.Grey.Darken1);
                        });

                        if (item.Image is { } image)
                        {
                            // Yükseklik sınırlı: imza da fotoğraf da telefonun tamamı kadar
                            // büyük geliyor ve sınırsız bırakıldığında tek kanıt bütün sayfayı
                            // yiyor, sipariş künyesi başka sayfaya düşüyordu.
                            //
                            // Çerçeve görüntüye yapışıyor (ShrinkHorizontal): dikey çekilmiş
                            // bir fotoğrafın etrafındaki sayfa genişliğinde boş kutu, belgeyi
                            // yarım basılmış gösteriyordu.
                            cell.Item().PaddingTop(3).MaxHeight(260).ShrinkHorizontal()
                                .Border(0.7f).BorderColor(Colors.Grey.Medium).Padding(3)
                                .Image(image).FitArea();
                        }
                        else
                        {
                            cell.Item().PaddingTop(3)
                                .Text("Görüntü yok — bu kanıt yalnızca not olarak kaydedilmiş.")
                                .FontSize(8).Italic().FontColor(Colors.Grey.Darken1);
                        }

                        if (!string.IsNullOrWhiteSpace(item.Remarks))
                            cell.Item().PaddingTop(3).Text($"Açıklama: {item.Remarks}").FontSize(9);
                    });
                }
            }));

    /// <summary>Aks noktaları ve dingil bölgeleri; aşılan satır kırmızı basılır.</summary>
    private static void AxleTable(IContainer container, Application.Common.Packing.AxleReport report) =>
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.RelativeColumn(3);
                c.RelativeColumn(2);
                c.RelativeColumn(2);
                c.RelativeColumn(4);
            });

            void Row(string label, double load, double? gross, string max, bool over)
            {
                var color = over ? Colors.Red.Darken2 : Colors.Grey.Darken3;
                foreach (var text in new[]
                         {
                             label, $"{load:N0} kg", gross is { } g ? $"{g:N0} kg" : "—",
                             max,
                         })
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2)
                        .Text(text).FontSize(8).FontColor(color);
            }

            foreach (var title in new[] { "Yük noktası", "Yük", "Dara dahil", "Sınır" })
                table.Cell().BorderBottom(0.7f).BorderColor(Colors.Grey.Medium).PaddingVertical(2)
                    .Text(title).FontSize(8).SemiBold();

            var hasTractor = report.Points.Any(p => p.Key == "tractorRear");
            foreach (var p in report.Points)
                Row(p.Key switch
                {
                    "front" => hasTractor ? "Kingpin" : "Ön aks",
                    "rear" => hasTractor ? "Dorse aksları" : "Arka aks",
                    "tractorFront" => "Çekici ön aks",
                    "tractorRear" => "Çekici çekiş aksı",
                    _ => "Toplam",
                }, p.LoadKg, p.GrossKg, string.Join(" · ", new[]
                {
                    p.MaxLoadKg is { } load ? $"yük {load:N0} kg" : null,
                    p.MaxGrossKg is { } gross ? $"dara dahil {gross:N0} kg" : null,
                }.OfType<string>().DefaultIfEmpty("—")), p.IsOver);

            foreach (var z in report.Zones)
                Row($"Bölge {z.FromMm / 1_000.0:0.00}–{z.ToMm / 1_000.0:0.00} m", z.LoadKg, null, $"yük {z.MaxLoadKg:N0} kg", z.IsOver);
        });

    private static void Metric(RowDescriptor row, string label, string value, string? color = null) =>
        row.RelativeItem().Border(0.7f).BorderColor(Colors.Grey.Lighten1).Padding(7).Column(cell =>
        {
            cell.Item().Text(value).SemiBold().FontSize(12)
                .FontColor(color ?? Colors.Black);
            cell.Item().Text(label).FontSize(7.5f).FontColor(Colors.Grey.Darken1);
        });

    private static void HeaderCell(TableCellDescriptor header, string text, bool right = false)
    {
        var cell = header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Medium).PaddingBottom(3);
        var container = right ? cell.AlignRight() : cell;
        container.Text(text).FontSize(8).SemiBold().FontColor(Colors.Grey.Darken2);
    }

    private static void BodyCell(TableDescriptor table, string text, string color, bool right = false)
    {
        var cell = table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2.5f);
        var container = right ? cell.AlignRight() : cell;
        container.Text(text).FontSize(8.5f).FontColor(color);
    }

    // ── Ortak iskelet ───────────────────────────────────────────────────────

    private byte[] Compose(string title, DocumentIssuer issuer, Action<IContainer> body) =>
        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(32);
                page.DefaultTextStyle(x => x.FontSize(9).FontFamily(PdfFonts.Body));

                page.Header().Element(header => ComposeHeader(header, title, issuer));
                page.Content().PaddingVertical(14).Element(body);
                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();

    private static void ComposeHeader(IContainer container, string title, DocumentIssuer issuer) =>
        container.Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(issuer.Title).FontSize(13).SemiBold();

                    if (!string.IsNullOrWhiteSpace(issuer.Address))
                        left.Item().Text(issuer.Address).FontSize(8).FontColor(Colors.Grey.Darken1);

                    if (!string.IsNullOrWhiteSpace(issuer.Vkn))
                        left.Item().Text($"VKN {issuer.Vkn}"
                                + (string.IsNullOrWhiteSpace(issuer.TaxOffice) ? "" : $" · {issuer.TaxOffice} V.D."))
                            .FontSize(8).FontColor(Colors.Grey.Darken1);
                });

                row.ConstantItem(200).AlignRight().Text(title).FontSize(12).SemiBold();
            });

            column.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Medium);
        });

    private void ComposeFooter(IContainer container) =>
        container.Row(row =>
        {
            // Saat şirketin dilimine çevrilir. Eskiden .ToLocalTime() ile sunucunun
            // dilimine çevriliyordu; konteynerde TZ ayarlı olmadığı için üretimde bu
            // hiçbir şey çevirmiyor ve belge üç saat geride basılmış görünüyordu.
            row.RelativeItem().Text($"Basım: {clock.Format(dateTime.Now, "dd.MM.yyyy HH:mm")}")
                .FontSize(7).FontColor(Colors.Grey.Darken1);

            row.ConstantItem(80).AlignRight().Text(text =>
            {
                text.DefaultTextStyle(x => x.FontSize(7).FontColor(Colors.Grey.Darken1));
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        });

    private static void Fields(IContainer container, IReadOnlyList<DocumentField> fields) =>
        container.Column(column =>
        {
            foreach (var field in fields)
            {
                column.Item().Row(row =>
                {
                    row.ConstantItem(140).Text(field.Label).FontColor(Colors.Grey.Darken2);
                    row.RelativeItem().Text(field.Value);
                });
            }
        });

    private static void AmountBlock(IContainer container, string heading, IReadOnlyList<PayslipLine> lines)
    {
        if (lines.Count == 0) return;

        container.Column(column =>
        {
            column.Item().PaddingTop(4).Text(heading).SemiBold().FontSize(10);

            foreach (var line in lines)
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Text(line.Label);
                    row.ConstantItem(120).AlignRight()
                        .Text((line.IsDeduction ? "-" : "") + Money(line.Amount));
                });
            }

            column.Item().Row(row =>
            {
                row.RelativeItem().Text("Toplam").FontSize(8).FontColor(Colors.Grey.Darken2);
                row.ConstantItem(120).AlignRight()
                    .Text(Money(lines.Sum(l => l.Amount))).FontSize(8).FontColor(Colors.Grey.Darken2);
            });
        });
    }

    /// <summary>Tutarlar kuruş tutuluyor; belgede lira olarak yazılır.</summary>
    private static string Money(long kurus) => (kurus / 100m).ToString("N2");
}
