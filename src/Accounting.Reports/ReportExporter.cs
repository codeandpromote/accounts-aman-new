using System.Globalization;
using ClosedXML.Excel;

namespace Accounting.Reports;

/// <summary>
/// Renders a <see cref="ReportTable"/> to Excel or PDF (section 21).
///
/// Excel output holds real numbers in real cells, not a picture of a table, so
/// the client can sort, filter and total it. Money columns are written as numeric
/// values with an Indian accounting format applied, which is why the exporter
/// needs to know which columns are money rather than guessing from the text.
/// </summary>
public static class ReportExporter
{
    /// <summary>Indian lakh/crore grouping, negatives in brackets, as accountants read it.</summary>
    private const string MoneyFormat = "[>=10000000]##\\,##\\,##\\,##0.00;[>=100000]##\\,##\\,##0.00;##,##0.00";

    // =====================================================================
    // Excel
    // =====================================================================
    public static void SaveExcel(ReportTable table, string path)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(SheetName(table.Title));
        WriteSheet(sheet, table);
        SaveTo(workbook, path);
    }

    /// <summary>Several reports in one workbook, one sheet each.</summary>
    public static void SaveExcelWorkbook(IEnumerable<ReportTable> tables, string path)
    {
        using var workbook = new XLWorkbook();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var table in tables)
        {
            var name = SheetName(table.Title);
            var candidate = name;
            var suffix = 2;
            while (!used.Add(candidate))
                candidate = SheetName(name, suffix++);

            WriteSheet(workbook.Worksheets.Add(candidate), table);
        }

        if (!workbook.Worksheets.Any())
            workbook.Worksheets.Add("Empty").Cell(1, 1).Value = "No data";

        SaveTo(workbook, path);
    }

    private static void WriteSheet(IXLWorksheet sheet, ReportTable table)
    {
        var row = 1;
        var columnCount = Math.Max(1, table.Columns.Count);

        if (!string.IsNullOrEmpty(table.CompanyName))
        {
            var cell = sheet.Cell(row, 1);
            cell.Value = table.CompanyName;
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontSize = 13;
            sheet.Range(row, 1, row, columnCount).Merge();
            row++;
        }

        var titleCell = sheet.Cell(row, 1);
        titleCell.Value = table.Title;
        titleCell.Style.Font.Bold = true;
        titleCell.Style.Font.FontSize = 11;
        sheet.Range(row, 1, row, columnCount).Merge();
        row++;

        if (!string.IsNullOrEmpty(table.Subtitle))
        {
            sheet.Cell(row, 1).Value = table.Subtitle;
            sheet.Range(row, 1, row, columnCount).Merge();
            row++;
        }

        sheet.Cell(row, 1).Value =
            "Generated " + DateTime.Now.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);
        sheet.Range(row, 1, row, columnCount).Merge();
        row += 2;

        foreach (var (label, value) in table.Summary)
        {
            sheet.Cell(row, 1).Value = label;
            sheet.Cell(row, 1).Style.Font.Bold = true;
            sheet.Cell(row, 2).Value = value;
            row++;
        }
        if (table.Summary.Count > 0) row++;

        var headerRow = row;
        for (var c = 0; c < table.Columns.Count; c++)
        {
            var cell = sheet.Cell(row, c + 1);
            cell.Value = table.Columns[c].Header;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EDF2");
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            cell.Style.Alignment.Horizontal = Align(table.Columns[c].Align);
        }
        row++;

        foreach (var reportRow in table.Rows)
        {
            if (reportRow.IsSection)
            {
                var cell = sheet.Cell(row, 1);
                cell.Value = reportRow.Cells.FirstOrDefault() ?? "";
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F4F6F8");
                sheet.Range(row, 1, row, columnCount).Merge();
                row++;
                continue;
            }

            for (var c = 0; c < table.Columns.Count && c < reportRow.Cells.Count; c++)
            {
                var cell = sheet.Cell(row, c + 1);
                var text = reportRow.Cells[c];

                // Money columns go in as numbers so the client can add them up.
                if (table.Columns[c].IsMoney && TryParseMoney(text, out var value))
                {
                    cell.Value = value;
                    cell.Style.NumberFormat.Format = MoneyFormat;
                }
                else
                {
                    cell.Value = text;
                }

                cell.Style.Alignment.Horizontal = Align(table.Columns[c].Align);
                if (reportRow.IsTotal)
                {
                    cell.Style.Font.Bold = true;
                    cell.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.BottomBorder = XLBorderStyleValues.Double;
                }
            }
            row++;
        }

        if (table.Rows.Count > 0 && table.Columns.Count > 0)
        {
            sheet.SheetView.FreezeRows(headerRow);
            sheet.Range(headerRow, 1, headerRow, table.Columns.Count).SetAutoFilter();
        }

        for (var c = 1; c <= columnCount; c++)
            sheet.Column(c).AdjustToContents(5.0, 48.0);

        sheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
        sheet.PageSetup.PageOrientation = table.Landscape
            ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        sheet.PageSetup.Margins.Top = 0.5;
        sheet.PageSetup.Margins.Bottom = 0.5;
    }

    private static void SaveTo(XLWorkbook workbook, string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        workbook.SaveAs(path);
    }

    private static XLAlignmentHorizontalValues Align(ReportAlign align) => align switch
    {
        ReportAlign.Right => XLAlignmentHorizontalValues.Right,
        ReportAlign.Center => XLAlignmentHorizontalValues.Center,
        _ => XLAlignmentHorizontalValues.Left
    };

    /// <summary>Excel sheet names cannot exceed 31 characters or contain : \ / ? * [ ]</summary>
    private static string SheetName(string title, int suffix = 0)
    {
        var cleaned = new string(title.Where(c => !":\\/?*[]".Contains(c)).ToArray()).Trim();
        if (cleaned.Length == 0) cleaned = "Report";
        var tail = suffix > 0 ? " " + suffix : "";
        var maxLength = 31 - tail.Length;
        if (cleaned.Length > maxLength) cleaned = cleaned[..maxLength];
        return cleaned + tail;
    }

    private static bool TryParseMoney(string text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text) || text == "-") return false;

        var cleaned = text.Replace(",", "").Replace("Rs.", "").Replace("\u20B9", "")
                          .Replace("Dr", "").Replace("Cr", "").Trim();
        var negative = cleaned.StartsWith('(') && cleaned.EndsWith(')');
        if (negative) cleaned = cleaned[1..^1];

        if (!double.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out value))
            return false;
        if (negative) value = -value;
        return true;
    }

    // =====================================================================
    // PDF
    // =====================================================================
    public static void SavePdf(ReportTable table, string path)
    {
        var writer = BuildPdf(table);
        writer.Save(path);
    }

    public static byte[] PdfBytes(ReportTable table) => BuildPdf(table).ToBytes();

    private static PdfWriter BuildPdf(ReportTable table)
    {
        var writer = new PdfWriter(table.Landscape)
        {
            Title = table.Title,
            Subtitle = table.Subtitle,
            CompanyName = table.CompanyName
        };

        foreach (var (label, value) in table.Summary)
            writer.WriteSummaryLine(label, value);
        if (table.Summary.Count > 0) writer.MoveDown(6);

        // Column widths in the table are relative; scale them to the page.
        var total = table.Columns.Sum(c => c.Width);
        var scale = total > 0 ? writer.ContentWidth / total : 1;

        writer.BeginTable(table.Columns.Select(c => new PdfWriter.Column
        {
            Header = c.Header,
            Width = c.Width * scale,
            Align = c.Align switch
            {
                ReportAlign.Right => PdfWriter.TextAlign.Right,
                ReportAlign.Center => PdfWriter.TextAlign.Center,
                _ => PdfWriter.TextAlign.Left
            }
        }).ToList());

        foreach (var row in table.Rows)
        {
            if (row.IsSection)
                writer.WriteRow(new[] { row.Cells.FirstOrDefault() ?? "" }, bold: true, shaded: true);
            else if (row.IsTotal)
                writer.WriteTotalRow(row.Cells);
            else
                writer.WriteRow(row.Cells);
        }

        writer.EndTable();
        return writer;
    }
}
