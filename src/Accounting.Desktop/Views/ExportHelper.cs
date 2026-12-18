using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>
/// Saving a report to the pendrive and offering to open it. Every screen exports
/// the same way, and every export lands in the Reports folder on the drive rather
/// than in the user's Documents (section 4.2).
/// </summary>
public static class ExportHelper
{
    public static void Excel(UserControl owner, Func<ReportTable> build) =>
        Export(owner, build, pdf: false, openAfter: true);

    public static void Pdf(UserControl owner, Func<ReportTable> build, bool openAfter = true) =>
        Export(owner, build, pdf: true, openAfter);

    private static void Export(UserControl owner, Func<ReportTable> build, bool pdf, bool openAfter)
    {
        try
        {
            var session = AppSession.Current;
            var table = build();

            var folder = pdf ? session.Layout.PdfReports : session.Layout.ExcelReports;
            Directory.CreateDirectory(folder);

            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
            var path = Path.Combine(folder, $"{table.FileStem()}_{stamp}{(pdf ? ".pdf" : ".xlsx")}");

            if (pdf) ReportExporter.SavePdf(table, path);
            else ReportExporter.SaveExcel(table, path);

            session.Store.WriteAudit(new AuditEntry
            {
                UserName = session.User.UserName,
                Action = AuditAction.Create,
                EntityType = "Report",
                EntityId = Path.GetFileName(path),
                Summary = $"Exported {table.Title} to {(pdf ? "PDF" : "Excel")}"
            });

            if (!openAfter)
            {
                MessageBox.Show($"Saved to\n\n{path}", "Export",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var open = MessageBox.Show(
                $"Saved to\n\n{path}\n\nOpen it now?",
                "Export", MessageBoxButton.YesNo, MessageBoxImage.Information);

            if (open == MessageBoxResult.Yes) OpenFile(path);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(ex.Message, "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(
                "The report could not be written to the pendrive.\n\n" + ex.Message,
                "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static void OpenFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            MessageBox.Show(
                "The file was saved but could not be opened automatically. " +
                $"Open it from:\n\n{path}",
                "Export", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>Writes several reports into one workbook, one sheet each.</summary>
    public static void ExcelWorkbook(IReadOnlyList<ReportTable> tables, string fileStem)
    {
        var session = AppSession.Current;
        Directory.CreateDirectory(session.Layout.ExcelReports);

        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
        var path = Path.Combine(session.Layout.ExcelReports, $"{fileStem}_{stamp}.xlsx");
        ReportExporter.SaveExcelWorkbook(tables, path);

        var open = MessageBox.Show(
            $"{tables.Count} reports saved to\n\n{path}\n\nOpen it now?",
            "Export", MessageBoxButton.YesNo, MessageBoxImage.Information);

        if (open == MessageBoxResult.Yes) OpenFile(path);
    }
}
