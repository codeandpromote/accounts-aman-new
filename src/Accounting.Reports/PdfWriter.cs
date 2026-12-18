using System.Globalization;
using System.Text;

namespace Accounting.Reports;

/// <summary>
/// A small PDF writer for paginated tabular reports (section 21).
///
/// Written by hand rather than taken from a library for one reason: it uses only
/// the base-14 fonts, which every PDF reader is required to provide. Nothing has
/// to be embedded, there is no font resolver to configure, and the output is the
/// same on a bare Windows machine as on a developer's. For printed accounting
/// reports that is all that is needed.
///
/// Note the currency: Helvetica in WinAnsi encoding has no rupee glyph, so amounts
/// print as "Rs." rather than a sign that would come out as a black box. That is
/// also how most Indian accounting stationery prints it.
/// </summary>
public sealed class PdfWriter
{
    private const double A4Width = 595.28;
    private const double A4Height = 841.89;

    private readonly List<string> _pages = new();
    private readonly StringBuilder _current = new();
    private readonly bool _landscape;
    private readonly double _pageWidth;
    private readonly double _pageHeight;

    private double _y;
    private int _pageNumber;

    public double MarginLeft { get; init; } = 36;
    public double MarginRight { get; init; } = 36;
    public double MarginTop { get; init; } = 40;
    public double MarginBottom { get; init; } = 46;

    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string CompanyName { get; init; } = "";

    public PdfWriter(bool landscape = false)
    {
        _landscape = landscape;
        _pageWidth = landscape ? A4Height : A4Width;
        _pageHeight = landscape ? A4Width : A4Height;
        _y = _pageHeight - MarginTop;
    }

    public double ContentWidth => _pageWidth - MarginLeft - MarginRight;
    public double CurrentY => _y;

    // =====================================================================
    // Page handling
    // =====================================================================
    private void StartPage()
    {
        _pageNumber++;
        _current.Clear();
        _y = _pageHeight - MarginTop;
        WriteHeader();
    }

    private void EndPage()
    {
        WriteFooter();
        _pages.Add(_current.ToString());
        _current.Clear();
    }

    /// <summary>Makes room for the next rows, starting a page if they will not fit.</summary>
    public void EnsureSpace(double needed)
    {
        if (_pageNumber == 0) { StartPage(); return; }
        if (_y - needed >= MarginBottom) return;
        EndPage();
        StartPage();
    }

    private void WriteHeader()
    {
        if (!string.IsNullOrEmpty(CompanyName))
        {
            DrawText(CompanyName, MarginLeft, _y, 13, bold: true);
            _y -= 16;
        }
        if (!string.IsNullOrEmpty(Title))
        {
            DrawText(Title, MarginLeft, _y, 11, bold: true);
            _y -= 13;
        }
        if (!string.IsNullOrEmpty(Subtitle))
        {
            DrawText(Subtitle, MarginLeft, _y, 8.5);
            _y -= 12;
        }

        DrawText("Generated " + DateTime.Now.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture),
                 _pageWidth - MarginRight, _pageHeight - MarginTop, 8, align: TextAlign.Right);

        _y -= 4;
        DrawLine(MarginLeft, _y, _pageWidth - MarginRight, _y, 1.0);
        _y -= 14;
    }

    private void WriteFooter()
    {
        var y = MarginBottom - 16;
        DrawLine(MarginLeft, y + 12, _pageWidth - MarginRight, y + 12, 0.5);
        DrawText($"Page {_pageNumber}", _pageWidth / 2, y, 8, align: TextAlign.Center);
    }

    // =====================================================================
    // Drawing
    // =====================================================================
    public enum TextAlign { Left, Center, Right }

    public void DrawText(string text, double x, double y, double size,
                         bool bold = false, TextAlign align = TextAlign.Left)
    {
        if (string.IsNullOrEmpty(text)) return;

        var width = MeasureText(text, size, bold);
        var drawX = align switch
        {
            TextAlign.Right => x - width,
            TextAlign.Center => x - width / 2,
            _ => x
        };

        _current.Append("BT /")
                .Append(bold ? "F2" : "F1").Append(' ')
                .Append(Num(size)).Append(" Tf ")
                .Append(Num(drawX)).Append(' ').Append(Num(y)).Append(" Td (")
                .Append(Escape(text)).Append(") Tj ET\n");
    }

    public void DrawLine(double x1, double y1, double x2, double y2, double thickness = 0.5)
    {
        _current.Append(Num(thickness)).Append(" w ")
                .Append(Num(x1)).Append(' ').Append(Num(y1)).Append(" m ")
                .Append(Num(x2)).Append(' ').Append(Num(y2)).Append(" l S\n");
    }

    public void FillRect(double x, double y, double width, double height, double grey)
    {
        _current.Append(Num(grey)).Append(" g ")
                .Append(Num(x)).Append(' ').Append(Num(y)).Append(' ')
                .Append(Num(width)).Append(' ').Append(Num(height)).Append(" re f 0 g\n");
    }

    public void MoveDown(double points) => _y -= points;

    // =====================================================================
    // Tables
    // =====================================================================
    public sealed class Column
    {
        public string Header { get; init; } = "";
        public double Width { get; init; }
        public TextAlign Align { get; init; } = TextAlign.Left;
    }

    private IReadOnlyList<Column>? _columns;
    private const double RowHeight = 13;

    public void BeginTable(IReadOnlyList<Column> columns)
    {
        _columns = columns;
        EnsureSpace(RowHeight * 3);
        DrawTableHeader();
    }

    private void DrawTableHeader()
    {
        if (_columns is null) return;

        FillRect(MarginLeft, _y - 3, ContentWidth, RowHeight, 0.90);
        var x = MarginLeft;
        foreach (var column in _columns)
        {
            var textX = column.Align switch
            {
                TextAlign.Right => x + column.Width - 3,
                TextAlign.Center => x + column.Width / 2,
                _ => x + 3
            };
            DrawText(column.Header, textX, _y, 8, bold: true, align: column.Align);
            x += column.Width;
        }
        _y -= RowHeight;
        DrawLine(MarginLeft, _y + 2, MarginLeft + ContentWidth, _y + 2, 0.7);
        _y -= 2;
    }

    /// <summary>Writes one row, breaking to a new page with repeated headers if needed.</summary>
    public void WriteRow(IReadOnlyList<string> cells, bool bold = false, bool shaded = false)
    {
        if (_columns is null) throw new InvalidOperationException("Call BeginTable first.");

        if (_y - RowHeight < MarginBottom)
        {
            EndPage();
            StartPage();
            DrawTableHeader();
        }

        if (shaded) FillRect(MarginLeft, _y - 3, ContentWidth, RowHeight, 0.96);

        var x = MarginLeft;
        for (var i = 0; i < _columns.Count; i++)
        {
            var column = _columns[i];
            var text = i < cells.Count ? cells[i] : "";
            text = Truncate(text, column.Width - 6, 8, bold);

            var textX = column.Align switch
            {
                TextAlign.Right => x + column.Width - 3,
                TextAlign.Center => x + column.Width / 2,
                _ => x + 3
            };
            DrawText(text, textX, _y, 8, bold, column.Align);
            x += column.Width;
        }
        _y -= RowHeight;
    }

    public void WriteTotalRow(IReadOnlyList<string> cells)
    {
        DrawLine(MarginLeft, _y + 9, MarginLeft + ContentWidth, _y + 9, 0.7);
        WriteRow(cells, bold: true, shaded: true);
        DrawLine(MarginLeft, _y + 9, MarginLeft + ContentWidth, _y + 9, 1.0);
        _y -= 4;
    }

    public void EndTable()
    {
        _columns = null;
        _y -= 8;
    }

    /// <summary>A labelled figure, for the summary blocks above a report's table.</summary>
    public void WriteSummaryLine(string label, string value, bool bold = false)
    {
        EnsureSpace(RowHeight);
        DrawText(label, MarginLeft, _y, 9, bold);
        DrawText(value, _pageWidth - MarginRight, _y, 9, bold, TextAlign.Right);
        _y -= RowHeight;
    }

    public void WriteHeading(string text)
    {
        EnsureSpace(RowHeight * 2);
        _y -= 4;
        DrawText(text, MarginLeft, _y, 10, bold: true);
        _y -= RowHeight;
    }

    // =====================================================================
    // Output
    // =====================================================================
    public void Save(string path)
    {
        if (_pageNumber == 0) StartPage();
        EndPage();

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, Build());
    }

    public byte[] ToBytes()
    {
        if (_pageNumber == 0) StartPage();
        if (_current.Length > 0) EndPage();
        return Build();
    }

    private byte[] Build()
    {
        // Object numbering:
        //   1 catalog, 2 pages, 3 font regular, 4 font bold,
        //   then for each page: a page object and a content stream.
        var objects = new List<string>();
        var pageObjectNumbers = new List<int>();
        var firstPageObject = 5;

        for (var i = 0; i < _pages.Count; i++)
            pageObjectNumbers.Add(firstPageObject + i * 2);

        objects.Add($"<< /Type /Catalog /Pages 2 0 R >>");
        objects.Add($"<< /Type /Pages /Kids [{string.Join(" ", pageObjectNumbers.Select(n => $"{n} 0 R"))}] /Count {_pages.Count} >>");
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");

        for (var i = 0; i < _pages.Count; i++)
        {
            var contentNumber = firstPageObject + i * 2 + 1;
            objects.Add(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Num(_pageWidth)} {Num(_pageHeight)}] " +
                $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentNumber} 0 R >>");

            var content = _pages[i];
            var contentBytes = Encoding.Latin1.GetByteCount(content);
            objects.Add($"<< /Length {contentBytes} >>\nstream\n{content}endstream");
        }

        // Latin1 is built into .NET; code page 1252 is NOT registered by default on
        // .NET 8 and asking for it throws. Everything written here is escaped to
        // ASCII first, so Latin1 is a faithful byte-for-byte encoder.
        var encoding = Encoding.Latin1;
        using var buffer = new MemoryStream();

        void Write(string text)
        {
            var bytes = encoding.GetBytes(text);
            buffer.Write(bytes, 0, bytes.Length);
        }

        Write("%PDF-1.4\n");
        // A binary comment marks the file as binary for transfer tools.
        buffer.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);

        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(buffer.Position);
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xrefPosition = buffer.Position;
        Write($"xref\n0 {objects.Count + 1}\n");
        Write("0000000000 65535 f \n");
        foreach (var offset in offsets)
            Write(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");

        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPosition}\n%%EOF\n");
        return buffer.ToArray();
    }

    // =====================================================================
    // Text measurement and escaping
    // =====================================================================
    // Helvetica advance widths, in 1/1000 em, for the printable ASCII range.
    // Taken from the Adobe Core 14 AFM metrics so column fitting is accurate.
    private static readonly int[] HelveticaWidths =
    {
        278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,
        556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,
        1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,
        667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,
        333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,
        556,556,333,500,278,556,500,722,500,500,500,334,260,334,584
    };

    private static readonly int[] HelveticaBoldWidths =
    {
        278,333,474,556,556,889,722,238,333,333,389,584,278,333,278,278,
        556,556,556,556,556,556,556,556,556,556,333,333,584,584,584,611,
        975,722,722,722,722,667,611,778,722,278,556,722,611,833,722,778,
        667,778,722,667,611,722,667,944,667,667,611,333,278,333,584,556,
        333,556,611,556,611,556,333,611,611,278,278,556,278,889,611,611,
        611,611,389,556,333,611,556,778,556,556,500,389,280,389,584
    };

    public static double MeasureText(string text, double size, bool bold)
    {
        var widths = bold ? HelveticaBoldWidths : HelveticaWidths;
        double total = 0;
        foreach (var c in text)
        {
            var index = c - 32;
            total += index >= 0 && index < widths.Length ? widths[index] : 556;
        }
        return total * size / 1000.0;
    }

    private static string Truncate(string text, double maxWidth, double size, bool bold)
    {
        if (string.IsNullOrEmpty(text) || MeasureText(text, size, bold) <= maxWidth) return text;

        var ellipsisWidth = MeasureText("...", size, bold);
        var builder = new StringBuilder();
        double width = 0;
        foreach (var c in text)
        {
            var charWidth = MeasureText(c.ToString(), size, bold);
            if (width + charWidth + ellipsisWidth > maxWidth) break;
            builder.Append(c);
            width += charWidth;
        }
        return builder.ToString().TrimEnd() + "...";
    }

    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\': builder.Append("\\\\"); break;
                case '(': builder.Append("\\("); break;
                case ')': builder.Append("\\)"); break;
                case '\r': case '\n': builder.Append(' '); break;
                default:
                    if (c < 32) { builder.Append(' '); }
                    else if (c < 127) { builder.Append(c); }
                    else if (c < 256)
                    {
                        // Latin1 and WinAnsi agree across 160-255, which covers the
                        // accented characters a party name might carry.
                        builder.Append('\\').Append(Convert.ToString(c, 8).PadLeft(3, '0'));
                    }
                    else
                    {
                        // Outside WinAnsi altogether. The rupee sign lands here:
                        // Helvetica has no glyph for it, so amounts print as "Rs.".
                        builder.Append('?');
                    }
                    break;
            }
        }
        return builder.ToString();
    }

    private static string Num(double value) =>
        Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
}
