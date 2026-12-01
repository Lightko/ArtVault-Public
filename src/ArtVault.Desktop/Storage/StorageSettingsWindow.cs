namespace ArtVault.Desktop.Storage;

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Data;
using Microsoft.Data.Sqlite;

/// <summary>Storage settings — ArtVault Classic/16+/18+ paths.</summary>
public sealed class StorageSettingsWindow : Window
{
    private readonly Func<Task>? _prepareForRelocation;
    private readonly TextBox _pathBox = new() { IsReadOnly = true };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Color _accent;
    private DataLocationResolver.Resolution _resolution;
    private readonly AppKind _appKind;

    public StorageSettingsWindow(
        DataLocationResolver.Resolution resolution,
        AppKind appKind,
        Func<Task>? prepareForRelocation = null,
        string? themeHint = null)
    {
        _resolution = resolution;
        _appKind = appKind;
        _prepareForRelocation = prepareForRelocation;
        _accent = AccentFor(appKind, themeHint);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Width = 720;
        Height = 560;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        Title = "Хранилище ArtVault";

        var outer = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x10)),
            BorderBrush = new SolidColorBrush(_accent),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(8),
            Tag = "storage-modal"
        };

        var root = new DockPanel { Margin = new Thickness(20) };
        var title = new TextBlock
        {
            Text = "Хранилище",
            FontFamily = UiFonts.Display,
            FontSize = 24,
            Foreground = Brushes.WhiteSmoke,
            Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(title, Dock.Top);
        root.Children.Add(title);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        buttons.Children.Add(MkBtn("Изменить расположение…", OnChangeLocation, primary: true));
        buttons.Children.Add(MkBtn("Открыть папку", OnOpenFolder, primary: false));
        buttons.Children.Add(MkBtn("Проверить целостность", OnIntegrity, primary: false));
        buttons.Children.Add(MkBtn("Закрыть", (_, _) => Close(), primary: false));
        root.Children.Add(buttons);

        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = "Корень коллекции:",
            FontFamily = UiFonts.Ui,
            Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xBE)),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _pathBox.FontFamily = UiFonts.Ui;
        _pathBox.Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x19));
        _pathBox.Foreground = Brushes.WhiteSmoke;
        _pathBox.BorderBrush = new SolidColorBrush(_accent);
        body.Children.Add(_pathBox);
        _info.FontFamily = UiFonts.Ui;
        _info.Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xCE));
        body.Children.Add(_info);
        _status.FontFamily = UiFonts.Ui;
        _status.Foreground = new SolidColorBrush(_accent);
        body.Children.Add(_status);
        root.Children.Add(body);
        outer.Child = root;
        Content = outer;
        RefreshInfo();
    }

    /// <summary>Accent used by chrome (tests assert theme tokens, not hardcoded gold).</summary>
    public Color AccentColor => _accent;

    public static Color AccentFor(AppKind appKind, string? themeHint)
    {
        _ = appKind;
        if (string.Equals(themeHint, "mode16", StringComparison.OrdinalIgnoreCase))
            return Color.FromRgb(0xD1, 0x84, 0x5B); // --accent 16+
        if (string.Equals(themeHint, "mode18", StringComparison.OrdinalIgnoreCase))
            return Color.FromRgb(0xC8, 0x62, 0x7A); // --accent 18+
        return Color.FromRgb(0xC8, 0xA9, 0x6E); // --accent Classic
    }

    private Button MkBtn(string text, RoutedEventHandler handler, bool primary)
    {
        var b = new Button
        {
            Content = text,
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(12, 8, 12, 8),
            FontFamily = UiFonts.Ui,
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = primary ? new SolidColorBrush(_accent) : Brushes.Transparent,
            Foreground = primary
                ? new SolidColorBrush(Color.FromRgb(0x12, 0x10, 0x0C))
                : new SolidColorBrush(_accent),
            BorderBrush = new SolidColorBrush(_accent),
            BorderThickness = primary ? new Thickness(0) : new Thickness(1)
        };
        b.Click += handler;
        return b;
    }

    private void RefreshInfo()
    {
        var snap = DataLocationInfo.Capture(_resolution.Provider, _resolution.Mode, _resolution.DataRoot);
        _pathBox.Text = snap.DisplayPath;
        var lines = new List<string>
        {
            $"Приложение: ArtVault",
            $"Режим: {snap.Mode}",
            $"Размер: {FormatBytes(snap.ProfileBytes)}",
            $"Свободно: {FormatBytes(snap.FreeBytes)}",
            $"Диск: {snap.DriveType}, ФС: {snap.FileSystem}",
            ""
        };
        foreach (var p in snap.ProfilePaths)
        {
            lines.Add($"{p.Label}:");
            lines.Add($"  DB: {p.DatabasePath}");
            lines.Add($"  Медиа: {p.MediaRoot}");
        }
        lines.Add($"Backups: {snap.BackupHintPath}");
        _info.Text = string.Join("\n", lines);
    }

    private async void OnChangeLocation(object sender, RoutedEventArgs e)
    {
        var wizard = new CollectionLocationWizard(_appKind, _resolution.Provider);
        if (_prepareForRelocation is not null)
        {
            try { await _prepareForRelocation().ConfigureAwait(true); }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Хранилище");
                return;
            }
        }

        wizard.Owner = this;
        wizard.ShowDialog();
        if (wizard.Result is CollectionLocationWizard.WizardResult.Relocated
            or CollectionLocationWizard.WizardResult.LeaveHere)
        {
            DialogResult = true;
            Close();
        }
        else
        {
            _resolution = DataLocationResolver.Resolve(_appKind);
            RefreshInfo();
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var path = _pathBox.Text;
        if (string.IsNullOrWhiteSpace(path)) return;
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
    }

    private async void OnIntegrity(object sender, RoutedEventArgs e)
    {
        try
        {
            _status.Text = "Проверка…";
            var lines = new List<string>();
            foreach (var id in ProfilesForApp())
            {
                var db = ProfilePaths.For(_resolution.Provider, id).DatabasePath;
                if (!File.Exists(db))
                {
                    lines.Add($"{DisplayName(id)}: DB отсутствует");
                    continue;
                }
                await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = db, Mode = SqliteOpenMode.ReadOnly, Pooling = false
                }.ToString());
                await conn.OpenAsync().ConfigureAwait(true);
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA integrity_check;";
                    var integrity = (await cmd.ExecuteScalarAsync().ConfigureAwait(true))?.ToString();
                    lines.Add($"{DisplayName(id)}: integrity={integrity}");
                }
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA foreign_key_check;";
                    await using var r = await cmd.ExecuteReaderAsync().ConfigureAwait(true);
                    lines.Add(await r.ReadAsync().ConfigureAwait(true)
                        ? $"{DisplayName(id)}: foreign_keys=FAIL"
                        : $"{DisplayName(id)}: foreign_keys=ok");
                }
            }
            _status.Text = string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    private IEnumerable<string> ProfilesForApp() =>
        new[] { ProfileIds.Classic, ProfileIds.Mode16, ProfileIds.Mode18 };

    private static string DisplayName(string id) => ProfileIds.DisplayName(id);

    private static string FormatBytes(long n)
    {
        if (n < 1024) return $"{n} B";
        if (n < 1024 * 1024) return $"{n / 1024.0:0.#} KB";
        if (n < 1024L * 1024 * 1024) return $"{n / (1024.0 * 1024):0.#} MB";
        return $"{n / (1024.0 * 1024 * 1024):0.##} GB";
    }
}
