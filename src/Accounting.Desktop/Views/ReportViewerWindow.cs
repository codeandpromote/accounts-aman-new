using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>
/// Shows a built report on screen before it is exported, so the operator can
/// check the figures without first producing a file. Built in code because the
/// column set is decided by the report, not fixed in markup.
/// </summary>
public sealed class ReportViewerWindow : Window
{
    public ReportViewerWindow(ReportTable table)
    {
        Title = table.Title;
        Width = table.Landscape ? 1280 : 940;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        if (Application.Current?.Resources["Paper"] is System.Windows.Media.Brush paper)
            Background = paper;

        var root = new DockPanel { Margin = new Thickness(16) };

        // Header
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(Styled(new TextBlock { Text = table.CompanyName }, "Heading1"));
        header.Children.Add(Styled(new TextBlock { Text = table.Title }, "Heading2"));
        if (!string.IsNullOrEmpty(table.Subtitle))
            header.Children.Add(Styled(new TextBlock { Text = table.Subtitle }, "Caption"));
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        // Summary strip
        if (table.Summary.Count > 0)
        {
            var summary = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var (label, value) in table.Summary)
            {
                var panel = new StackPanel { Margin = new Thickness(0, 0, 26, 6) };
                panel.Children.Add(Styled(new TextBlock { Text = label.ToUpperInvariant() }, "FieldLabel"));
                panel.Children.Add(new TextBlock
                {
                    Text = value,
                    FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                    FontSize = 14,
                    FontWeight = FontWeights.Bold
                });
                summary.Children.Add(panel);
            }

            var card = new Border { Child = summary };
            if (Application.Current?.Resources["Card"] is Style cardStyle) card.Style = cardStyle;
            DockPanel.SetDock(card, Dock.Top);
            root.Children.Add(card);
        }

        // Buttons
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var excel = MakeButton("Save as Excel", "SecondaryButton");
        excel.Click += (_, _) => Save(table, pdf: false);
        var pdf = MakeButton("Save as PDF", "SecondaryButton");
        pdf.Click += (_, _) => Save(table, pdf: true);
        var close = MakeButton("Close", "PrimaryButton");
        close.IsCancel = true;
        close.Click += (_, _) => Close();

        buttons.Children.Add(excel);
        buttons.Children.Add(pdf);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        // The grid, built from the report's own columns
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true };
        for (var i = 0; i < table.Columns.Count; i++)
        {
            var column = table.Columns[i];
            var textColumn = new DataGridTextColumn
            {
                Header = column.Header,
                Binding = new Binding($"[{i}]"),
                Width = new DataGridLength(column.Width, DataGridLengthUnitType.Star)
            };

            if (column.Align == ReportAlign.Right &&
                Application.Current?.Resources["NumericCell"] is Style numeric)
                textColumn.ElementStyle = numeric;

            grid.Columns.Add(textColumn);
        }

        // Rows are presented as string arrays, padded so a short row cannot
        // throw an index error when the grid asks for a later column.
        grid.ItemsSource = table.Rows.Select(row =>
        {
            var cells = new string[table.Columns.Count];
            for (var i = 0; i < cells.Length; i++)
                cells[i] = i < row.Cells.Count ? row.Cells[i] : "";
            return cells;
        }).ToList();

        root.Children.Add(grid);
        Content = root;
    }

    private static Button MakeButton(string text, string styleKey)
    {
        var button = new Button { Content = text, Width = 140, Margin = new Thickness(8, 0, 0, 0) };
        if (Application.Current?.Resources[styleKey] is Style style) button.Style = style;
        return button;
    }

    private static TextBlock Styled(TextBlock block, string styleKey)
    {
        if (Application.Current?.Resources[styleKey] is Style style) block.Style = style;
        return block;
    }

    private void Save(ReportTable table, bool pdf)
    {
        var session = AppSession.Current;
        var folder = pdf ? session.Layout.PdfReports : session.Layout.ExcelReports;
        Directory.CreateDirectory(folder);

        var path = Path.Combine(folder,
            $"{table.FileStem()}_{DateTime.Now:yyyy-MM-dd_HHmmss}{(pdf ? ".pdf" : ".xlsx")}");

        try
        {
            if (pdf) ReportExporter.SavePdf(table, path);
            else ReportExporter.SaveExcel(table, path);

            if (MessageBox.Show($"Saved to\n\n{path}\n\nOpen it now?", "Export",
                    MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                ExportHelper.OpenFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("The report could not be saved.\n\n" + ex.Message,
                "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
