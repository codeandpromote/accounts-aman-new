using System.Windows;
using System.Windows.Controls;

namespace Accounting.Desktop.Views;

/// <summary>
/// A small text prompt, built in code so the application carries no dependency on
/// Microsoft.VisualBasic just to ask a question. Used wherever an action needs a
/// written reason for the audit trail.
/// </summary>
public static class PromptDialog
{
    /// <summary>Returns the text entered, or null if the user cancelled.</summary>
    public static string? Ask(Window? owner, string title, string question,
                              string initialValue = "", bool required = true)
    {
        var window = new Window
        {
            Title = title,
            Width = 480,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = owner is null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner,
            Owner = owner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };

        if (Application.Current?.Resources["Paper"] is System.Windows.Media.Brush paper)
            window.Background = paper;

        var panel = new StackPanel { Margin = new Thickness(20) };

        panel.Children.Add(new TextBlock
        {
            Text = question,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var input = new TextBox
        {
            Text = initialValue,
            AcceptsReturn = false,
            MinHeight = 32
        };
        panel.Children.Add(input);

        var warning = new TextBlock
        {
            Text = "Please enter a reason.",
            Margin = new Thickness(0, 6, 0, 0),
            Visibility = Visibility.Collapsed
        };
        if (Application.Current?.Resources["Negative"] is System.Windows.Media.Brush negative)
            warning.Foreground = negative;
        panel.Children.Add(warning);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };

        var cancel = new Button
        {
            Content = "Cancel",
            Width = 100,
            IsCancel = true,
            Margin = new Thickness(0, 0, 8, 0)
        };
        var ok = new Button { Content = "OK", Width = 110, IsDefault = true };

        if (Application.Current?.Resources["SecondaryButton"] is Style secondary)
            cancel.Style = secondary;
        if (Application.Current?.Resources["PrimaryButton"] is Style primary)
            ok.Style = primary;

        string? result = null;
        ok.Click += (_, _) =>
        {
            if (required && string.IsNullOrWhiteSpace(input.Text))
            {
                warning.Visibility = Visibility.Visible;
                input.Focus();
                return;
            }
            result = input.Text.Trim();
            window.DialogResult = true;
        };

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);

        window.Content = panel;
        window.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };

        return window.ShowDialog() == true ? result : null;
    }

    /// <summary>
    /// A confirmation that makes the user type a specific word. Used only for
    /// irreversible actions, where a Yes/No box is too easy to click through.
    /// </summary>
    public static bool ConfirmByTyping(Window? owner, string title, string warning, string wordToType)
    {
        var typed = Ask(owner, title,
            warning + $"\n\nTo continue, type {wordToType} below.", "", required: true);

        return string.Equals(typed?.Trim(), wordToType, StringComparison.OrdinalIgnoreCase);
    }
}
