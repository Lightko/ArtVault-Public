namespace ArtVault.Desktop.Storage;

using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using ArtVault.Application.Abstractions;
using ArtVault.Application.Localization;
using ArtVault.Application.Paths;
using ArtVault.Application.Settings;
using ArtVault.Domain;
using ArtVault.Infrastructure.Legacy;

/// <summary>Find / validate / copy-migrate legacy ArtVault storage (Classic / 16+ / 18+).</summary>
public sealed class LegacyStorageWizard : Window
{
    public bool Migrated { get; private set; }

    private static readonly Color Gold = Color.FromRgb(0xC8, 0xA9, 0x6E);
    private static readonly Color Bg = Color.FromRgb(0x09, 0x0A, 0x0C);
    private static readonly Color Surface = Color.FromRgb(0x12, 0x13, 0x18);
    private static readonly Color BorderMuted = Color.FromRgb(0x29, 0x2B, 0x33);
    private static readonly Color Ivory = Color.FromRgb(0xE6, 0xE0, 0xD4);
    private static readonly Color TextMuted = Color.FromRgb(0x8A, 0x8A, 0x96);
    private static readonly Color TextBody = Color.FromRgb(0xC4, 0xC4, 0xCC);

    private readonly IAppDataRootProvider _roots;
    private readonly string _lang;
    private readonly LegacyStorageScout _scout = new();
    private readonly LegacyCopyMigrator _migrator = new();
    private readonly ObservableCollection<CandidateRow> _rows = new();
    private readonly ListBox _list;
    private readonly TextBlock _status;
    private readonly TextBlock _detail;
    private readonly ComboBox _destCombo;
    private readonly ProgressBar _progress;
    private readonly Button _cancelScanBtn;
    private CancellationTokenSource? _scanCts;
    private bool _busy;

    public LegacyStorageWizard(IAppDataRootProvider roots, string? language = null)
    {
        _roots = roots;
        _lang = GlobalAppSettings.NormalizeLanguage(
            language ?? GlobalAppSettingsStore.LoadOrCreate(AppKind.ArtVault).Language);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.CanResize;
        Width = 820;
        Height = 640;
        MinWidth = 720;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Title = T("legacy.title");
        ShowInTaskbar = true;

        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); }
        catch { /* optional */ }

        _list = new ListBox
        {
            ItemsSource = _rows,
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x11, 0x14)),
            BorderBrush = new SolidColorBrush(BorderMuted),
            Foreground = new SolidColorBrush(Ivory),
            Margin = new Thickness(0, 0, 0, 10),
            DisplayMemberPath = nameof(CandidateRow.Summary)
        };
        _list.SelectionChanged += (_, _) => RefreshDetail();

        _detail = new TextBlock
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            FontSize = 12,
            Foreground = new SolidColorBrush(TextBody),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };

        _destCombo = new ComboBox { Width = 140, Margin = new Thickness(0, 0, 8, 0) };
        _destCombo.Items.Add(new ComboItem(ProfileIds.Classic, "Classic"));
        _destCombo.Items.Add(new ComboItem(ProfileIds.Mode16, "16+"));
        _destCombo.Items.Add(new ComboItem(ProfileIds.Mode18, "18+"));
        _destCombo.SelectedIndex = 0;
        _destCombo.DisplayMemberPath = nameof(ComboItem.Label);

        _progress = new ProgressBar
        {
            Height = 6,
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = Visibility.Collapsed,
            IsIndeterminate = true,
            Foreground = new SolidColorBrush(Gold)
        };

        _status = new TextBlock
        {
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Gold),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };

        _cancelScanBtn = MkBtn(T("legacy.cancelScan"), OnCancelScan, primary: false);
        _cancelScanBtn.Visibility = Visibility.Collapsed;

        Content = BuildChrome();
        Loaded += async (_, _) => await RunQuickSearchAsync().ConfigureAwait(true);
    }

    private string T(string key) => NativeUiStrings.T(key, _lang);

    private Border BuildChrome()
    {
        var outer = new Border
        {
            Background = new SolidColorBrush(Bg),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xB8, Gold.R, Gold.G, Gold.B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.55, Color = Colors.Black },
            Margin = new Thickness(10)
        };

        var root = new DockPanel();
        var titleBar = BuildTitleBar();
        DockPanel.SetDock(titleBar, Dock.Top);
        root.Children.Add(titleBar);

        var body = new DockPanel { Margin = new Thickness(24, 16, 24, 20) };

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(new TextBlock
        {
            Text = T("legacy.heading"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Ivory)
        });
        header.Children.Add(new TextBlock
        {
            Text = T("legacy.subheading"),
            FontSize = 13,
            Foreground = new SolidColorBrush(TextMuted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        });
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);

        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        actions.Children.Add(MkBtn(T("legacy.quickSearch"), async () => await RunQuickSearchAsync(), primary: true));
        actions.Children.Add(MkBtn(T("legacy.chooseFolder"), OnChooseFolder, primary: false));
        actions.Children.Add(MkBtn(T("legacy.chooseDb"), OnChooseDb, primary: false));
        actions.Children.Add(MkBtn(T("legacy.fullScan"), OnFullScan, primary: false));
        actions.Children.Add(_cancelScanBtn);
        DockPanel.SetDock(actions, Dock.Top);
        body.Children.Add(actions);

        DockPanel.SetDock(_progress, Dock.Top);
        body.Children.Add(_progress);

        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var migrateRow = new StackPanel { Orientation = Orientation.Horizontal };
        migrateRow.Children.Add(new TextBlock
        {
            Text = T("legacy.destination"),
            Foreground = new SolidColorBrush(TextMuted),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        migrateRow.Children.Add(_destCombo);
        migrateRow.Children.Add(MkBtn(T("legacy.copyMigrate"), OnMigrate, primary: true));
        migrateRow.Children.Add(MkBtn(T("legacy.close"), () => Close(), primary: false));
        footer.Children.Add(migrateRow);
        footer.Children.Add(new TextBlock
        {
            Text = T("legacy.copyModeHint"),
            FontSize = 12,
            Foreground = new SolidColorBrush(TextMuted),
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });
        footer.Children.Add(_status);
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);

        DockPanel.SetDock(_detail, Dock.Bottom);
        body.Children.Add(_detail);

        body.Children.Add(_list);
        root.Children.Add(body);
        outer.Child = root;
        return outer;
    }

    private FrameworkElement BuildTitleBar()
    {
        var bar = new Border
        {
            Height = 44,
            Background = new SolidColorBrush(Surface),
            BorderBrush = new SolidColorBrush(BorderMuted),
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(12, 12, 0, 0)
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 1) DragMove();
        };
        grid.Children.Add(new TextBlock
        {
            Text = T("legacy.title"),
            Foreground = new SolidColorBrush(Ivory),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 0, 0)
        });
        var close = new Button
        {
            Content = "✕",
            Width = 40,
            Height = 32,
            Margin = new Thickness(0, 0, 6, 0),
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(TextMuted),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 1);
        grid.Children.Add(close);
        bar.Child = grid;
        return bar;
    }

    private Button MkBtn(string text, Func<Task> action, bool primary) =>
        MkBtn(text, () => { _ = action(); }, primary);

    private Button MkBtn(string text, Action action, bool primary)
    {
        var b = new Button
        {
            Content = text,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(14, 8, 14, 8),
            Cursor = Cursors.Hand,
            FontSize = 13,
            Foreground = primary ? new SolidColorBrush(Color.FromRgb(0x1A, 0x14, 0x0A)) : new SolidColorBrush(Ivory),
            Background = primary
                ? new SolidColorBrush(Gold)
                : new SolidColorBrush(Color.FromRgb(0x1A, 0x1B, 0x20)),
            BorderBrush = new SolidColorBrush(BorderMuted),
            BorderThickness = new Thickness(primary ? 0 : 1)
        };
        b.Click += (_, _) =>
        {
            if (_busy && !ReferenceEquals(b, _cancelScanBtn)) return;
            action();
        };
        return b;
    }

    private LegacyScoutOptions BuildOptions()
    {
        var boot = BootstrapStore.TryLoad(AppKind.ArtVault) ?? new BootstrapConfig();
        var activeDbs = new List<string>();
        var activeRoots = new List<string>();
        foreach (var id in ProfileIds.ArtVaultProfiles)
        {
            var p = ProfilePaths.For(_roots, id);
            activeDbs.Add(p.DatabasePath);
            activeRoots.Add(p.ProfileRoot);
        }
        if (!string.IsNullOrWhiteSpace(boot.DataRoot))
            activeRoots.Add(boot.DataRoot);

        return new LegacyScoutOptions
        {
            ActiveDatabasePaths = activeDbs,
            ActiveDataRoots = activeRoots,
            BootstrapDataRoot = boot.DataRoot,
            BootstrapLastKnownValidRoot = boot.LastKnownValidRoot,
            InstallPath = boot.InstallPath ?? InstallerPathHints.DefaultInstallPath(AppKind.ArtVault)
        };
    }

    private async Task RunQuickSearchAsync()
    {
        if (_busy) return;
        _busy = true;
        _status.Text = T("legacy.searching");
        _progress.Visibility = Visibility.Visible;
        try
        {
            var reports = await _scout.QuickSearchAsync(BuildOptions()).ConfigureAwait(true);
            ApplyReports(reports);
            _status.Text = string.Format(CultureInfo.InvariantCulture, T("legacy.found"), _rows.Count);
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _progress.Visibility = Visibility.Collapsed;
            _busy = false;
        }
    }

    private async void OnChooseFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = T("legacy.chooseFolder") };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FolderName)) return;
        _busy = true;
        try
        {
            var report = await _scout.ProbeFolderAsync(dlg.FolderName, BuildOptions()).ConfigureAwait(true);
            if (report is null)
            {
                _status.Text = T("legacy.notFound");
                return;
            }
            Upsert(report);
            _status.Text = T("legacy.manualOk");
        }
        catch (Exception ex) { _status.Text = ex.Message; }
        finally { _busy = false; }
    }

    private async void OnChooseDb()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = T("legacy.chooseDb"),
            Filter = "SQLite (*.db)|*.db|All|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        _busy = true;
        try
        {
            var report = await _scout.ProbeDatabaseFileAsync(dlg.FileName, BuildOptions()).ConfigureAwait(true);
            if (report is null)
            {
                _status.Text = T("legacy.notFound");
                return;
            }
            Upsert(report);
            _status.Text = T("legacy.manualOk");
        }
        catch (Exception ex) { _status.Text = ex.Message; }
        finally { _busy = false; }
    }

    private async void OnFullScan()
    {
        var drives = DriveInfo.GetDrives()
            .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
            .Select(d => d.RootDirectory.FullName)
            .ToList();
        if (drives.Count == 0)
        {
            _status.Text = T("legacy.noDrives");
            return;
        }

        var pick = string.Join("\n", drives);
        var confirm = MessageBox.Show(
            this,
            T("legacy.fullScanConfirm") + "\n\n" + pick,
            T("legacy.title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        _busy = true;
        _cancelScanBtn.Visibility = Visibility.Visible;
        _progress.Visibility = Visibility.Visible;
        _status.Text = T("legacy.scanning");
        try
        {
            var progress = new Progress<LegacyScanProgress>(p =>
            {
                _status.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    T("legacy.scanProgress"),
                    p.DirectoriesVisited,
                    p.CandidatesFound);
            });
            var reports = await _scout.FullDiskScanAsync(
                new LegacyDiskScanOptions
                {
                    Scout = BuildOptions(),
                    DriveRoots = drives,
                    IncludeNetwork = false,
                    IncludeRemovable = false,
                    MaxDepth = 8
                },
                progress,
                _scanCts.Token).ConfigureAwait(true);
            ApplyReports(reports);
            _status.Text = string.Format(CultureInfo.InvariantCulture, T("legacy.found"), _rows.Count);
        }
        catch (OperationCanceledException)
        {
            _status.Text = T("legacy.scanCancelled");
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _cancelScanBtn.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Collapsed;
            _busy = false;
        }
    }

    private void OnCancelScan()
    {
        try { _scanCts?.Cancel(); } catch { /* ignore */ }
    }

    private async void OnMigrate()
    {
        if (_list.SelectedItem is not CandidateRow row)
        {
            _status.Text = T("legacy.selectFirst");
            return;
        }

        if (row.Report.IsUnsupportedLegacyLayout ||
            row.Report.SchemaCompatibility == LegacySchemaCompatibility.Unsupported)
        {
            _status.Text = T("legacy.unsupported");
            return;
        }

        if (row.Report.SchemaCompatibility is LegacySchemaCompatibility.Corrupted
            or LegacySchemaCompatibility.Incompatible
            or LegacySchemaCompatibility.Active
            or LegacySchemaCompatibility.Missing)
        {
            _status.Text = T("legacy.notImportable") + " (" + row.Report.SchemaCompatibility + ")";
            return;
        }

        if (_destCombo.SelectedItem is not ComboItem dest)
        {
            _status.Text = T("legacy.selectFirst");
            return;
        }

        var confirm = MessageBox.Show(
            this,
            T("legacy.copyModeHint") + "\n\n" + row.Report.RootPath + " → " + dest.Label,
            T("legacy.title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);
        if (confirm != MessageBoxResult.Yes) return;

        _busy = true;
        _progress.Visibility = Visibility.Visible;
        _status.Text = T("legacy.migrating");
        try
        {
            // Close DB handles on destination profile before import — caller should prepare.
            var result = await _migrator.CopyMigrateAsync(new LegacyCopyMigrationRequest
            {
                SourceRoot = row.Report.RootPath,
                SourceDatabasePath = row.Report.DatabasePath,
                DestinationProfileId = dest.Id,
                DestinationRoots = _roots,
                Progress = new Progress<string>(s => _status.Text = s)
            }).ConfigureAwait(true);

            if (result.Ok)
            {
                Migrated = true;
                var stats = result.UsedMerge
                    ? string.Format(CultureInfo.InvariantCulture, T("legacy.mergeStats"),
                        result.Imported, result.Skipped, result.Conflicts, result.Errors)
                    : string.Format(CultureInfo.InvariantCulture, T("legacy.importStats"), result.Imported);
                _status.Text = T("legacy.donePreserved") + "\n" + stats;
                MessageBox.Show(this, T("legacy.donePreserved"), T("legacy.title"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                _status.Text = result.Error ?? T("legacy.failed");
            }
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _progress.Visibility = Visibility.Collapsed;
            _busy = false;
        }
    }

    private void ApplyReports(IReadOnlyList<LegacyVaultReport> reports)
    {
        _rows.Clear();
        foreach (var r in reports)
            _rows.Add(new CandidateRow(r, _lang));
        if (_rows.Count > 0) _list.SelectedIndex = 0;
    }

    private void Upsert(LegacyVaultReport report)
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            if (string.Equals(_rows[i].Report.DatabasePath, report.DatabasePath, StringComparison.OrdinalIgnoreCase))
            {
                _rows[i] = new CandidateRow(report, _lang);
                _list.SelectedIndex = i;
                SelectDest(report.SuggestedDestinationProfileId);
                return;
            }
        }
        _rows.Insert(0, new CandidateRow(report, _lang));
        _list.SelectedIndex = 0;
        SelectDest(report.SuggestedDestinationProfileId);
    }

    private void SelectDest(string profileId)
    {
        for (var i = 0; i < _destCombo.Items.Count; i++)
        {
            if (_destCombo.Items[i] is ComboItem c && c.Id == profileId)
            {
                _destCombo.SelectedIndex = i;
                return;
            }
        }
    }

    private void RefreshDetail()
    {
        if (_list.SelectedItem is not CandidateRow row)
        {
            _detail.Text = "";
            return;
        }
        var r = row.Report;
        SelectDest(r.SuggestedDestinationProfileId);
        _detail.Text =
            $"{T("legacy.path")}: {r.RootPath}\n" +
            $"{T("legacy.layout")}: {r.LayoutType}\n" +
            $"{T("legacy.profiles")}: {string.Join(", ", r.ProfilesFound)}\n" +
            $"{T("legacy.counts")}: arts={r.ArtCount} games={r.GameCount} chars={r.CharacterCount}\n" +
            $"{T("legacy.modified")}: {r.LastModifiedUtc:u}\n" +
            $"{T("legacy.integrity")}: {r.Integrity}\n" +
            $"{T("legacy.size")}: db={FormatBytes(r.DatabaseBytes)} media={FormatBytes(r.MediaBytes)}\n" +
            $"{T("legacy.schema")}: {r.SchemaCompatibility}\n" +
            $"{r.Notes}";
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
        return (bytes / (1024.0 * 1024 * 1024)).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
    }

    private sealed record ComboItem(string Id, string Label);

    private sealed class CandidateRow
    {
        public CandidateRow(LegacyVaultReport report, string lang)
        {
            Report = report;
            var arts = report.ArtCount?.ToString(CultureInfo.InvariantCulture) ?? "?";
            var flag = report.IsUnsupportedLegacyLayout
                ? NativeUiStrings.T("legacy.unsupportedShort", lang)
                : report.SchemaCompatibility;
            Summary = $"{report.SuggestedDestinationProfileId} · {arts} arts · {flag} · {report.RootPath}";
        }

        public LegacyVaultReport Report { get; }
        public string Summary { get; }
    }
}
