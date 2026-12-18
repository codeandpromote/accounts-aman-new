using System.IO;
using System.Windows;
using System.Windows.Threading;
using Accounting.Data;
using Accounting.Desktop.Views;

namespace Accounting.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // An unhandled exception must never take the application down silently
        // while someone is mid-entry. Log it, tell the operator in plain words,
        // and keep running where it is safe to.
        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteCrashLog(args.ExceptionObject as Exception);

        var login = new LoginWindow();
        if (login.ShowDialog() == true && AppSession.IsOpen)
        {
            var main = new MainWindow();
            MainWindow = main;
            main.Show();
        }
        else
        {
            Shutdown();
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception);

        MessageBox.Show(
            "Something went wrong and the action was stopped.\n\n" +
            e.Exception.Message +
            "\n\nYour saved data has not been affected. The details have been written to the " +
            "Logs folder on the pendrive. If this keeps happening, send that file to support.",
            "Accounting Software", MessageBoxButton.OK, MessageBoxImage.Warning);

        e.Handled = true;
    }

    private static void WriteCrashLog(Exception? exception)
    {
        if (exception is null) return;
        try
        {
            var layout = AppSession.IsOpen
                ? AppSession.Current.Layout
                : PendriveLayout.ForRunningApplication();

            Directory.CreateDirectory(layout.LogsFolder);
            var path = Path.Combine(layout.LogsFolder, $"error_{DateTime.Now:yyyy-MM-dd}.log");

            File.AppendAllText(path,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {exception.GetType().Name}{Environment.NewLine}" +
                $"{exception.Message}{Environment.NewLine}{exception.StackTrace}{Environment.NewLine}" +
                new string('-', 78) + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The drive is gone, which is very likely why we are here at all.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppSession.Close();
        base.OnExit(e);
    }
}
