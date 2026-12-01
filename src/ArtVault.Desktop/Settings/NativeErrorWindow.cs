namespace ArtVault.Desktop.Settings;

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ArtVault.Application.Localization;
using ArtVault.Desktop.Storage;

/// <summary>Dark localized error dialog — never shows a white MessageBox stack dump as the primary UI.</summary>
public sealed class NativeErrorWindow : Window
{
    public NativeErrorWindow(string title, string body, string? details, string? logsDir, string language)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Width = 520;
        MinWidth = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Title = title;
        ShowInTaskbar = false;

        var accent = Color.FromRgb(0xC8, 0xA9, 0x6E);
        var shell = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x10)),
            BorderBrush = new SolidColorBrush(accent),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(8),
            Padding = new Thickness(20)
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = new FontFamily("Georgia"),
            FontSize = 22,
            Foreground = Brushes.WhiteSmoke,
            Margin = new Thickness(0, 0, 0, 8)
        });
        stack.Children.Add(new TextBlock
        {
            Text = body,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xBE)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });

        TextBlock? detailBlock = null;
        if (!string.IsNullOrWhiteSpace(details))
        {
            var toggle = new Button
            {
                Content = NativeUiStrings.T("msg.showDetails", language),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8),
                Style = TryFindResource("SettingsButton") as Style
            };
            detailBlock = new TextBlock
            {
                Text = details,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA8)),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
                MaxHeight = 180,
                Margin = new Thickness(0, 0, 0, 12)
            };
            var scroll = new ScrollViewer
            {
                Content = detailBlock,
                MaxHeight = 180,
                Visibility = Visibility.Collapsed,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            toggle.Click += (_, _) =>
            {
                var show = scroll.Visibility != Visibility.Visible;
                scroll.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                toggle.Content = NativeUiStrings.T(show ? "msg.hideDetails" : "msg.showDetails", language);
            };
            stack.Children.Add(toggle);
            stack.Children.Add(scroll);
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (!string.IsNullOrWhiteSpace(logsDir))
        {
            var logs = new Button
            {
                Content = NativeUiStrings.T("settings.openLogs", language),
                Margin = new Thickness(0, 0, 8, 0),
                MinWidth = 108
            };
            logs.Click += (_, _) =>
            {
                try
                {
                    Directory.CreateDirectory(logsDir);
                    Process.Start(new ProcessStartInfo { FileName = logsDir, UseShellExecute = true });
                }
                catch { /* ignore */ }
            };
            row.Children.Add(logs);
        }
        var close = new Button
        {
            Content = NativeUiStrings.T("settings.close", language),
            MinWidth = 108,
            IsDefault = true
        };
        close.Click += (_, _) => Close();
        row.Children.Add(close);
        stack.Children.Add(row);
        shell.Child = stack;
        Content = shell;
    }

    public static void ShowSafe(Window? owner, string title, string body, Exception? ex, string? logsDir, string language)
    {
        var details = ex?.ToString();
        var dlg = new NativeErrorWindow(title, body, details, logsDir, language);
        if (owner is not null && owner.IsVisible) dlg.Owner = owner;
        dlg.ShowDialog();
    }
}
