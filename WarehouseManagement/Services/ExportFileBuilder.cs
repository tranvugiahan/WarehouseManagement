using System.Text;
using ClosedXML.Excel;
using ClosedXML.Graphics;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public sealed class ExportFileBuilder
{
    private static readonly string PdfFontFamily;

    static ExportFileBuilder()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        PdfFontFamily = ResolvePdfFontFamily();
    }

    public byte[] Build(ExportDocumentSpec spec, ExportFileFormat format) => format switch
    {
        ExportFileFormat.Excel => BuildExcel(spec),
        ExportFileFormat.Pdf => BuildPdf(spec),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Định dạng xuất tệp không được hỗ trợ.")
    };

    public byte[] BuildExcel(ExportDocumentSpec spec)
    {
        using var workbook = new XLWorkbook();
        workbook.Properties.Title = spec.Title;
        workbook.Properties.Author = spec.GeneratedBy;
        workbook.Properties.Subject = spec.Subtitle;

        var usedSheetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sheetSpec in spec.Sheets)
        {
            var safeSheetName = MakeUniqueSheetName(sheetSpec.SheetName, usedSheetNames);
            var ws = workbook.Worksheets.Add(safeSheetName);
            var colCount = Math.Max(1, sheetSpec.Columns.Count);
            var maxLengths = new int[colCount];
            for (var c = 0; c < sheetSpec.Columns.Count; c++)
                maxLengths[c] = sheetSpec.Columns[c].Header.Length;

            var row = 1;

            // Title banner
            var titleRange = ws.Range(row, 1, row, colCount);
            titleRange.Merge();
            ws.Cell(row, 1).Value = $"WMS CORE — {sheetSpec.Title}";
            titleRange.Style.Font.Bold = true;
            titleRange.Style.Font.FontSize = 13;
            titleRange.Style.Font.FontName = "Arial";
            titleRange.Style.Font.FontColor = XLColor.White;
            titleRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F172A");
            titleRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            titleRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            titleRange.Style.Alignment.WrapText = true;
            ws.Row(row).Height = 26;
            row++;

            // Subtitle & GMT+7 export metadata
            var subtitleRange = ws.Range(row, 1, row, colCount);
            subtitleRange.Merge();
            ws.Cell(row, 1).Value = $"{spec.Subtitle} | Xuất lúc: {spec.GeneratedAtGmt7:dd/MM/yyyy HH:mm:ss} (GMT+7) | Người xuất: {spec.GeneratedBy}";
            subtitleRange.Style.Font.Italic = true;
            subtitleRange.Style.Font.FontSize = 9.5;
            subtitleRange.Style.Font.FontName = "Arial";
            subtitleRange.Style.Font.FontColor = XLColor.FromHtml("#334155");
            subtitleRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");
            subtitleRange.Style.Alignment.WrapText = true;
            ws.Row(row).Height = 20;
            row++;

            // Filter metadata rows
            if (spec.Filters.Count > 0)
            {
                var filterText = string.Join("   |   ", spec.Filters.Select(item => $"{item.Label}: {item.Value}"));
                var filterRange = ws.Range(row, 1, row, colCount);
                filterRange.Merge();
                ws.Cell(row, 1).Value = $"Điều kiện lọc: {filterText}";
                filterRange.Style.Font.FontSize = 9.5;
                filterRange.Style.Font.FontName = "Arial";
                filterRange.Style.Font.FontColor = XLColor.FromHtml("#1E293B");
                filterRange.Style.Alignment.WrapText = true;
                ws.Row(row).Height = 20;
                row++;
            }

            // Summary strip
            if (spec.Summary.Count > 0)
            {
                var summaryText = string.Join("   |   ", spec.Summary.Select(item => $"{item.Label}: {item.Value}"));
                var summaryRange = ws.Range(row, 1, row, colCount);
                summaryRange.Merge();
                ws.Cell(row, 1).Value = $"Tổng hợp: {summaryText}";
                summaryRange.Style.Font.Bold = true;
                summaryRange.Style.Font.FontSize = 10;
                summaryRange.Style.Font.FontName = "Arial";
                summaryRange.Style.Font.FontColor = XLColor.FromHtml("#0F172A");
                summaryRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#EFF6FF");
                summaryRange.Style.Alignment.WrapText = true;
                ws.Row(row).Height = 21;
                row++;
            }

            row++; // Blank spacer row

            // Table header row
            var headerRowIndex = row;
            for (var c = 0; c < sheetSpec.Columns.Count; c++)
            {
                var col = sheetSpec.Columns[c];
                var cell = ws.Cell(row, c + 1);
                cell.Value = col.Header;
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontSize = 10;
                cell.Style.Font.FontName = "Arial";
                cell.Style.Font.FontColor = XLColor.FromHtml("#0F172A");
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
                cell.Style.Alignment.Horizontal = ToExcelAlignment(col.Alignment);
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Alignment.WrapText = true;
                ApplyThinBorder(cell.Style);
            }
            ws.Row(row).Height = 24;
            row++;

            // Data rows
            if (sheetSpec.Rows.Count == 0)
            {
                var emptyRange = ws.Range(row, 1, row, colCount);
                emptyRange.Merge();
                ws.Cell(row, 1).Value = sheetSpec.EmptyMessage;
                emptyRange.Style.Font.Italic = true;
                emptyRange.Style.Font.FontName = "Arial";
                emptyRange.Style.Font.FontSize = 10;
                emptyRange.Style.Font.FontColor = XLColor.FromHtml("#64748B");
                emptyRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                emptyRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                emptyRange.Style.Alignment.WrapText = true;
                ApplyThinBorder(emptyRange.Style);
                ws.Row(row).Height = 22;
                row++;
            }
            else
            {
                for (var r = 0; r < sheetSpec.Rows.Count; r++)
                {
                    var dataRow = sheetSpec.Rows[r];
                    var isStripe = r % 2 == 1;
                    for (var c = 0; c < sheetSpec.Columns.Count; c++)
                    {
                        var col = sheetSpec.Columns[c];
                        var val = c < dataRow.Count ? dataRow[c] : ExportCellValue.Blank();
                        var cell = ws.Cell(row, c + 1);
                        WriteExcelCell(cell, val, col);
                        cell.Style.Font.FontName = "Arial";
                        cell.Style.Font.FontSize = 10;
                        cell.Style.Alignment.Horizontal = ToExcelAlignment(col.Alignment);
                        cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                        cell.Style.Alignment.WrapText = true;
                        if (isStripe)
                            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
                        ApplyThinBorder(cell.Style);

                        if (val.DisplayText.Length > maxLengths[c])
                            maxLengths[c] = val.DisplayText.Length;
                    }
                    row++;
                }
            }

            // Total row
            if (sheetSpec.TotalRow is not null)
            {
                for (var c = 0; c < sheetSpec.Columns.Count; c++)
                {
                    var col = sheetSpec.Columns[c];
                    var val = c < sheetSpec.TotalRow.Count ? sheetSpec.TotalRow[c] : ExportCellValue.Blank();
                    var cell = ws.Cell(row, c + 1);
                    WriteExcelCell(cell, val, col);
                    cell.Style.Font.Bold = true;
                    cell.Style.Font.FontName = "Arial";
                    cell.Style.Font.FontSize = 10;
                    cell.Style.Font.FontColor = XLColor.FromHtml("#0F172A");
                    cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#DBEAFE");
                    cell.Style.Alignment.Horizontal = ToExcelAlignment(col.Alignment);
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    cell.Style.Alignment.WrapText = true;
                    ApplyThinBorder(cell.Style);
                    cell.Style.Border.TopBorder = XLBorderStyleValues.Medium;
                    cell.Style.Border.TopBorderColor = XLColor.FromHtml("#1E3A8A");

                    if (val.DisplayText.Length > maxLengths[c])
                        maxLengths[c] = val.DisplayText.Length;
                }
                ws.Row(row).Height = 22;
            }

            // Keep columns compact, then allow wrapped rows to grow within those widths.
            const double dpi = 96;
            IXLGraphicEngine graphics = DefaultGraphicEngine.Instance.Value;
            var digitWidth = graphics.GetMaxDigitWidth(workbook.Style.Font, dpi);
            var columnWidths = new double[colCount];
            for (var c = 0; c < colCount; c++)
            {
                var width = Math.Clamp(maxLengths[c] + 5, 13, 44);
                ws.Column(c + 1).Width = width;
                columnWidths[c] = width * digitWidth;
            }

            var sheetWidth = columnWidths.Sum();
            for (var r = 1; r < headerRowIndex - 1; r++)
            {
                var metadataRow = ws.Row(r);
                metadataRow.Height = Math.Max(metadataRow.Height, WrappedExcelHeight(metadataRow.Cell(1), sheetWidth, graphics, dpi));
            }

            var lastRow = sheetSpec.TotalRow is null ? row - 1 : row;
            for (var r = headerRowIndex; r <= lastRow; r++)
            {
                var tableRow = ws.Row(r);
                var height = tableRow.Height;
                if (sheetSpec.Rows.Count == 0 && r == headerRowIndex + 1)
                {
                    height = Math.Max(height, WrappedExcelHeight(tableRow.Cell(1), sheetWidth, graphics, dpi));
                }
                else
                {
                    for (var c = 0; c < sheetSpec.Columns.Count; c++)
                        height = Math.Max(height, WrappedExcelHeight(tableRow.Cell(c + 1), columnWidths[c], graphics, dpi));
                }
                if (height > tableRow.Height)
                    tableRow.Height = height;
            }

            ws.SheetView.FreezeRows(headerRowIndex);
            ws.PageSetup.PageOrientation = spec.Landscape ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
            ws.PageSetup.FitToPages(1, 0);
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static double WrappedExcelHeight(IXLCell cell, double width, IXLGraphicEngine graphics, double dpi)
    {
        if (cell.DataType != XLDataType.Text)
            return 0;

        var font = cell.Style.Font;
        // Leave space for cell padding and small width differences between Excel fonts.
        var availableWidth = Math.Max(1, width * 0.95 - 5);
        var lines = 0d;
        foreach (var paragraph in cell.GetString().Split('\n'))
        {
            lines++;
            var text = paragraph.TrimEnd('\r');
            if (graphics.GetTextWidth(text, font, dpi) <= availableWidth)
                continue;

            var spaceWidth = graphics.GetTextWidth(" ", font, dpi);
            var lineWidth = 0d;
            foreach (var word in text.Split(' '))
            {
                var wordWidth = graphics.GetTextWidth(word, font, dpi);
                if (lineWidth > 0)
                {
                    lineWidth += spaceWidth;
                    if (lineWidth + wordWidth > availableWidth)
                    {
                        lines++;
                        lineWidth = 0;
                    }
                }

                // Excel wraps a long word even when there is no space to break at.
                var extraLines = Math.Max(0, Math.Ceiling(wordWidth / availableWidth) - 1);
                lines += extraLines;
                lineWidth += wordWidth - extraLines * availableWidth;
            }
        }

        return lines <= 1 ? 0 : Math.Min(409, lines * font.FontSize * 1.4 + 5);
    }

    public byte[] BuildPdf(ExportDocumentSpec spec)
    {
        var pageSize = spec.Landscape ? PageSizes.A4.Landscape() : PageSizes.A4;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(pageSize);
                page.Margin(1.1f, QuestPDF.Infrastructure.Unit.Centimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(style => style
                    .FontFamily(PdfFontFamily)
                    .FontSize(9)
                    .FontColor("#1E293B"));

                page.Header().Column(header =>
                {
                    header.Spacing(4);
                    header.Item().Row(row =>
                    {
                        row.RelativeItem().Column(left =>
                        {
                            left.Item().Text("WMS CORE — HỆ THỐNG QUẢN LÝ KHO")
                                .FontSize(8.5f).SemiBold().FontColor("#475569");
                            left.Item().Text(spec.Title)
                                .FontSize(15).Bold().FontColor("#0F172A");
                            if (!string.IsNullOrWhiteSpace(spec.Subtitle))
                            {
                                left.Item().Text(spec.Subtitle)
                                    .FontSize(8.5f).FontColor("#475569");
                            }
                        });

                        row.ConstantItem(210).AlignRight().Column(right =>
                        {
                            right.Item().AlignRight().Text($"Ngày xuất: {spec.GeneratedAtGmt7:dd/MM/yyyy HH:mm:ss} (GMT+7)")
                                .FontSize(8.5f).SemiBold().FontColor("#334155");
                            right.Item().AlignRight().Text($"Người xuất: {spec.GeneratedBy}")
                                .FontSize(8.5f).FontColor("#475569");
                        });
                    });

                    header.Item().PaddingTop(2).LineHorizontal(1).LineColor("#CBD5E1");
                });

                page.Content().PaddingVertical(8).Column(content =>
                {
                    content.Spacing(10);

                    if (spec.Filters.Count > 0 || spec.Summary.Count > 0)
                    {
                        content.Item().Border(0.75f).BorderColor("#CBD5E1").Background("#F8FAFC").Padding(8).Column(box =>
                        {
                            box.Spacing(4);
                            if (spec.Filters.Count > 0)
                            {
                                box.Item().Text(text =>
                                {
                                    text.Span("Điều kiện lọc: ").SemiBold().FontColor("#0F172A");
                                    text.Span(string.Join("  ·  ", spec.Filters.Select(f => $"{f.Label}: {f.Value}")));
                                });
                            }
                            if (spec.Summary.Count > 0)
                            {
                                box.Item().Text(text =>
                                {
                                    text.Span("Tổng hợp: ").SemiBold().FontColor("#1D4ED8");
                                    text.Span(string.Join("  ·  ", spec.Summary.Select(s => $"{s.Label}: {s.Value}")))
                                        .SemiBold().FontColor("#0F172A");
                                });
                            }
                        });
                    }

                    foreach (var sheet in spec.Sheets)
                    {
                        content.Item().Column(section =>
                        {
                            section.Spacing(4);
                            if (spec.Sheets.Count > 1)
                            {
                                section.Item().Text(sheet.Title)
                                    .FontSize(11).Bold().FontColor("#0F172A");
                            }

                            section.Item().Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    foreach (var col in sheet.Columns)
                                        columns.RelativeColumn(Math.Max(0.4f, col.RelativeWidth));
                                });

                                table.Header(tableHeader =>
                                {
                                    foreach (var col in sheet.Columns)
                                    {
                                        var cell = tableHeader.Cell()
                                            .Background("#0F172A")
                                            .Border(0.5f).BorderColor("#334155")
                                            .PaddingVertical(5).PaddingHorizontal(4);
                                        ApplyPdfAlignment(cell, col.Alignment)
                                            .Text(col.Header)
                                            .FontSize(8.5f).Bold().FontColor(Colors.White);
                                    }
                                });

                                if (sheet.Rows.Count == 0)
                                {
                                    table.Cell()
                                        .ColumnSpan((uint)Math.Max(1, sheet.Columns.Count))
                                        .Border(0.5f).BorderColor("#CBD5E1")
                                        .Padding(10)
                                        .AlignCenter()
                                        .Text(sheet.EmptyMessage)
                                        .Italic().FontColor("#64748B");
                                }
                                else
                                {
                                    for (var r = 0; r < sheet.Rows.Count; r++)
                                    {
                                        var rowData = sheet.Rows[r];
                                        var bg = r % 2 == 1 ? "#F8FAFC" : "#FFFFFF";
                                        for (var c = 0; c < sheet.Columns.Count; c++)
                                        {
                                            var col = sheet.Columns[c];
                                            var val = c < rowData.Count ? rowData[c] : ExportCellValue.Blank();
                                            var cell = table.Cell()
                                                .Background(bg)
                                                .Border(0.5f).BorderColor("#E2E8F0")
                                                .PaddingVertical(4).PaddingHorizontal(4);
                                            ApplyPdfAlignment(cell, col.Alignment)
                                                .Text(val.DisplayText)
                                                .FontSize(8.5f);
                                        }
                                    }
                                }

                                if (sheet.TotalRow is not null)
                                {
                                    for (var c = 0; c < sheet.Columns.Count; c++)
                                    {
                                        var col = sheet.Columns[c];
                                        var val = c < sheet.TotalRow.Count ? sheet.TotalRow[c] : ExportCellValue.Blank();
                                        var cell = table.Cell()
                                            .Background("#DBEAFE")
                                            .BorderTop(1f).BorderColor("#1E3A8A")
                                            .BorderBottom(0.5f).BorderLeft(0.5f).BorderRight(0.5f)
                                            .PaddingVertical(5).PaddingHorizontal(4);
                                        ApplyPdfAlignment(cell, col.Alignment)
                                            .Text(val.DisplayText)
                                            .FontSize(8.5f).Bold().FontColor("#0F172A");
                                    }
                                }
                            });
                        });
                    }
                });

                page.Footer().PaddingTop(4).Row(footer =>
                {
                    footer.RelativeItem().Text("WarehouseManagement · Dữ liệu thời gian theo múi giờ GMT+7")
                        .FontSize(8).FontColor("#64748B");
                    footer.ConstantItem(120).AlignRight().Text(text =>
                    {
                        text.Span("Trang ").FontSize(8).FontColor("#64748B");
                        text.CurrentPageNumber().FontSize(8).SemiBold().FontColor("#334155");
                        text.Span(" / ").FontSize(8).FontColor("#64748B");
                        text.TotalPages().FontSize(8).SemiBold().FontColor("#334155");
                    });
                });
            });
        });

        return document.GeneratePdf();
    }

    private static void WriteExcelCell(IXLCell cell, ExportCellValue value, ExportColumn column)
    {
        var effectiveKind = value.Kind != ExportCellKind.Text ? value.Kind : column.Kind;
        if (value.NumericValue.HasValue && effectiveKind is ExportCellKind.Integer or ExportCellKind.SignedInteger or ExportCellKind.Currency)
        {
            cell.Value = value.NumericValue.Value;
            cell.Style.NumberFormat.Format = effectiveKind switch
            {
                ExportCellKind.SignedInteger => "+#,##0;-#,##0;0",
                ExportCellKind.Currency => "#,##0",
                _ => "#,##0"
            };
            return;
        }

        cell.Value = value.DisplayText;
    }

    private static XLAlignmentHorizontalValues ToExcelAlignment(ExportColumnAlignment alignment) => alignment switch
    {
        ExportColumnAlignment.Center => XLAlignmentHorizontalValues.Center,
        ExportColumnAlignment.Right => XLAlignmentHorizontalValues.Right,
        _ => XLAlignmentHorizontalValues.Left
    };

    private static IContainer ApplyPdfAlignment(IContainer container, ExportColumnAlignment alignment) => alignment switch
    {
        ExportColumnAlignment.Center => container.AlignCenter(),
        ExportColumnAlignment.Right => container.AlignRight(),
        _ => container.AlignLeft()
    };

    private static void ApplyThinBorder(IXLStyle style)
    {
        style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");
    }

    private static string MakeUniqueSheetName(string rawName, HashSet<string> usedNames)
    {
        var sb = new StringBuilder(31);
        foreach (var ch in rawName ?? string.Empty)
        {
            if (ch is ':' or '\\' or '/' or '?' or '*' or '[' or ']')
                continue;
            sb.Append(ch);
            if (sb.Length == 31)
                break;
        }

        var baseName = sb.ToString().Trim();
        if (string.IsNullOrEmpty(baseName))
            baseName = "Sheet";

        var candidate = baseName;
        var suffix = 2;
        while (!usedNames.Add(candidate))
        {
            var suffixText = $"_{suffix++}";
            var maxBaseLen = Math.Max(1, 31 - suffixText.Length);
            candidate = baseName[..Math.Min(baseName.Length, maxBaseLen)] + suffixText;
        }
        return candidate;
    }

    private static string ResolvePdfFontFamily()
    {
        if (OperatingSystem.IsWindows())
        {
            var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (TryRegisterFontFiles(fontsDir, "arial.ttf", "arialbd.ttf", "ariali.ttf", "arialbi.ttf"))
                return "Arial";
            if (TryRegisterFontFiles(fontsDir, "segoeui.ttf", "segoeuib.ttf", "segoeuii.ttf", "segoeuiz.ttf"))
                return "Segoe UI";
            if (TryRegisterFontFiles(fontsDir, "tahoma.ttf", "tahomabd.ttf"))
                return "Tahoma";
        }
        else
        {
            if (TryRegisterFontFiles("/usr/share/fonts/truetype/dejavu", "DejaVuSans.ttf", "DejaVuSans-Bold.ttf", "DejaVuSans-Oblique.ttf"))
                return "DejaVu Sans";
            if (TryRegisterFontFiles("/usr/share/fonts/truetype/liberation", "LiberationSans-Regular.ttf", "LiberationSans-Bold.ttf", "LiberationSans-Italic.ttf"))
                return "Liberation Sans";
        }

        return "Lato";
    }

    private static bool TryRegisterFontFiles(string directory, params string[] fileNames)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return false;

        var registered = 0;
        foreach (var fileName in fileNames)
        {
            var fullPath = Path.Combine(directory, fileName);
            if (!File.Exists(fullPath))
                continue;
            using var stream = File.OpenRead(fullPath);
            FontManager.RegisterFontFromStream(stream);
            registered++;
        }

        return registered > 0;
    }
}
