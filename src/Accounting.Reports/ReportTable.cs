using Accounting.Core.Engine;

namespace Accounting.Reports;

/// <summary>
/// A report, expressed once as a table and then rendered to Excel, PDF or the
/// screen. Building each report in one place means the printed copy, the
/// spreadsheet and the on-screen grid cannot drift apart.
/// </summary>
public sealed class ReportTable
{
    public string Title { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public bool Landscape { get; set; }

    public List<ReportColumn> Columns { get; } = new();
    public List<ReportRow> Rows { get; } = new();
    public List<(string Label, string Value)> Summary { get; } = new();

    public ReportTable Column(string header, double width,
                              ReportAlign align = ReportAlign.Left, bool money = false)
    {
        Columns.Add(new ReportColumn
        {
            Header = header, Width = width, Align = align, IsMoney = money
        });
        return this;
    }

    public ReportTable Row(params string[] cells)
    {
        Rows.Add(new ReportRow { Cells = cells.ToList() });
        return this;
    }

    public ReportTable SectionRow(string heading)
    {
        Rows.Add(new ReportRow { Cells = new List<string> { heading }, IsSection = true });
        return this;
    }

    public ReportTable TotalRow(params string[] cells)
    {
        Rows.Add(new ReportRow { Cells = cells.ToList(), IsTotal = true });
        return this;
    }

    public ReportTable AddSummary(string label, decimal value) =>
        AddSummary(label, Money.Format(value));

    public ReportTable AddSummary(string label, string value)
    {
        Summary.Add((label, value));
        return this;
    }

    /// <summary>A safe file name stem for this report.</summary>
    public string FileStem()
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = Title.Replace(' ', '_');
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}

public enum ReportAlign { Left, Center, Right }

public sealed class ReportColumn
{
    public string Header { get; init; } = "";
    public double Width { get; init; }
    public ReportAlign Align { get; init; }
    public bool IsMoney { get; init; }
}

public sealed class ReportRow
{
    public List<string> Cells { get; init; } = new();
    public bool IsTotal { get; init; }
    public bool IsSection { get; init; }
}
