namespace ArtVault.Desktop.Settings;

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using ArtVault.Application.Localization;
using ArtVault.Application.Paths;
using ArtVault.Application.Settings;
using ArtVault.Desktop.Storage;
using ArtVault.Domain;
using Microsoft.Data.Sqlite;


/// <summary>Unified Settings window: General, Storage, Safety, About.</summary>
public sealed class AppSettingsWindow : Window
{
    public const string DeveloperGitHubUrl = NativeUiStrings.DeveloperGitHubUrl;

    internal Func<Task<GitHubUpdateChecker.Result>>? CheckForUpdates { get; init; }
    internal GitHubUpdateChecker.Result? InitialUpdateStatus { get; init; }

    private readonly AppKind _appKind;
    private readonly Func<Task>? _prepareForRelocation;
    private readonly Action<GlobalAppSettings>? _onSettingsSaved;
    private readonly string? _logsDir;
    private readonly Color _accent;
    private DataLocationResolver.Resolution _resolution;
    private GlobalAppSettings _settings;
    private string _lang;

    private Border _shell = null!;
    private StackPanel _nav = null!;
    private ContentControl _contentHost = null!;
    private Border _errorBanner = null!;
    private TextBlock _errorText = null!;
    private TextBlock _titleBlock = null!;
    private string _section = "general";
    private Action? _errorRetry;

    // Form state (data only — never shared Visuals across sections)
    private string _draftLang = "ru";
    private string _draftColorTheme = "profile";
    private string _draftStartup = "last";
    private bool _draftReducedMotion;
    private bool _draftConfirmDelete = true;
    private bool _draftConfirmMove = true;

    public AppSettingsWindow(
        DataLocationResolver.Resolution resolution,
        AppKind appKind,
        Func<Task>? prepareForRelocation = null,
        Action<GlobalAppSettings>? onSettingsSaved = null,
        string? themeHint = null,
        string? logsDir = null)
    {
        _resolution = resolution;
        _appKind = appKind;
        _prepareForRelocation = prepareForRelocation;
        _onSettingsSaved = onSettingsSaved;
        _logsDir = logsDir;
        _settings = GlobalAppSettingsStore.LoadOrCreate(appKind);
        _lang = GlobalAppSettings.NormalizeLanguage(_settings.Language);
        _accent = StorageSettingsWindow.AccentFor(appKind, themeHint);
        SyncDraftFromSettings();

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Width = 900;
        Height = 620;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        Title = T("settings.title");

        try
        {
            var dict = new ResourceDictionary
            {
                Source = new Uri("/Settings/SettingsTheme.xaml", UriKind.Relative)
            };
            Resources.MergedDictionaries.Add(dict);
        }
        catch
        {
            // Styles still degrade gracefully if dictionary fails to load.
        }

        BuildChrome();
        ShowSection("general");
    }

    public bool Relocated { get; private set; }

    private string T(string key) => NativeUiStrings.T(key, _lang);

    private void SyncDraftFromSettings()
    {
        _draftLang = GlobalAppSettings.NormalizeLanguage(_settings.Language);
        _draftColorTheme = _settings.ColorTheme;
        _draftStartup = string.IsNullOrWhiteSpace(_settings.StartupProfile) ? "last" : _settings.StartupProfile;
        _draftReducedMotion = _settings.ReducedMotion;
        _draftConfirmDelete = _settings.ConfirmDelete;
        _draftConfirmMove = _settings.ConfirmCrossProfileMove;
    }

    private void BuildChrome()
    {
        _shell = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x10)),
            BorderBrush = new SolidColorBrush(_accent),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(8)
        };

        var root = new Grid { Margin = new Thickness(20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _titleBlock = new TextBlock
        {
            Text = T("settings.title"),
            FontFamily = (FontFamily?)TryFindResource("SettingsDisplayFont") ?? new FontFamily("Georgia"),
            FontSize = 28,
            Foreground = Brushes.WhiteSmoke,
            Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(_titleBlock, 0);
        root.Children.Add(_titleBlock);

        _errorBanner = new Border
        {
            Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x12, 0x12)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC4, 0x7A, 0x7A)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var errStack = new StackPanel();
        _errorText = new TextBlock
        {
            FontFamily = UiSans(),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xC0, 0xC0)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        errStack.Children.Add(_errorText);
        var errBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var retry = MkBtn(T("settings.retry"), (_, _) =>
        {
            ClearError();
            _errorRetry?.Invoke();
        }, primary: false);
        var openLogs = MkBtn(T("settings.openLogs"), (_, _) => OpenLogsFolder(), primary: false);
        errBtns.Children.Add(retry);
        errBtns.Children.Add(openLogs);
        errStack.Children.Add(errBtns);
        _errorBanner.Child = errStack;
        Grid.SetRow(_errorBanner, 1);
        root.Children.Add(_errorBanner);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _nav = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        RebuildNav();
        Grid.SetColumn(_nav, 0);
        body.Children.Add(_nav);

        _contentHost = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _contentHost,
            Padding = new Thickness(0, 0, 4, 0)
        };
        Grid.SetColumn(scroll, 1);
        body.Children.Add(scroll);
        Grid.SetRow(body, 2);
        root.Children.Add(body);

        var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var footerBtns = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        DockPanel.SetDock(footerBtns, Dock.Right);
        footerBtns.Children.Add(MkBtn(T("settings.apply"), OnApplyCurrent, primary: true));
        footerBtns.Children.Add(MkBtn(T("settings.close"), (_, _) => Close(), primary: false));
        footer.Children.Add(footerBtns);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        _shell.Child = root;
        Content = _shell;
    }

    private void RebuildNav()
    {
        _nav.Children.Clear();
        foreach (var (id, key) in new[]
                 {
                     ("general", "settings.nav.general"),
                     ("storage", "settings.nav.storage"),
                     ("safety", "settings.nav.safety"),
                     ("about", "settings.nav.about")
                 })
        {
            var b = new ToggleButton
            {
                Content = T(key),
                Tag = id,
                Style = TryFindResource("SettingsNavItem") as Style
            };
            if (b.Style is null)
            {
                b.Padding = new Thickness(12, 10, 12, 10);
                b.Margin = new Thickness(0, 0, 0, 4);
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
                b.Background = Brushes.Transparent;
                b.Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xBE));
                b.BorderThickness = new Thickness(2, 0, 0, 0);
                b.BorderBrush = Brushes.Transparent;
            }
            b.Click += (_, _) => ShowSection(id);
            _nav.Children.Add(b);
        }
        HighlightNav();
    }

    private void HighlightNav()
    {
        foreach (var b in _nav.Children.OfType<ToggleButton>())
            b.IsChecked = string.Equals(b.Tag as string, _section, StringComparison.Ordinal);
    }

    private void ShowSection(string id)
    {
        _section = id;
        HighlightNav();
        // Always build a brand-new visual tree — never reparent existing UIElements.
        _contentHost.Content = id switch
        {
            "storage" => BuildStorage(),
            "safety" => BuildSafety(),
            "about" => BuildAbout(),
            _ => BuildGeneral()
        };
    }

    private UIElement BuildGeneral()
    {
        var stack = new StackPanel();
        stack.Children.Add(SectionTitle(T("settings.nav.general")));

        stack.Children.Add(Label(T("settings.language")));
        var langBox = new ComboBox { Margin = new Thickness(0, 0, 0, 14), MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
        langBox.Items.Add(new ComboBoxItem { Content = T("settings.language.ru"), Tag = "ru" });
        langBox.Items.Add(new ComboBoxItem { Content = T("settings.language.en"), Tag = "en" });
        langBox.SelectedIndex = _draftLang == "en" ? 1 : 0;
        langBox.SelectionChanged += (_, _) =>
        {
            if (langBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
                _draftLang = tag;
        };
        stack.Children.Add(langBox);

        stack.Children.Add(Label(T("settings.theme")));
        var themeBox = new ComboBox
        {
            Margin = new Thickness(0, 0, 0, 14),
            MaxWidth = 320,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        foreach (var theme in new[] { "profile", "ash", "forest", "midnight" })
        {
            var item = new ComboBoxItem { Content = T($"settings.theme.{theme}"), Tag = theme };
            themeBox.Items.Add(item);
            if (theme == _draftColorTheme)
                themeBox.SelectedItem = item;
        }
        themeBox.SelectionChanged += (_, _) =>
        {
            if (themeBox.SelectedItem is ComboBoxItem { Tag: string theme })
                _draftColorTheme = theme;
        };
        stack.Children.Add(themeBox);

        stack.Children.Add(Label(T("settings.startupProfile")));
        var startupBox = new ComboBox { Margin = new Thickness(0, 0, 0, 14), MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
        startupBox.Items.Add(new ComboBoxItem { Content = T("settings.startup.last"), Tag = "last" });
        startupBox.Items.Add(new ComboBoxItem { Content = T("settings.startup.classic"), Tag = ProfileIds.Classic });
        startupBox.Items.Add(new ComboBoxItem { Content = T("settings.startup.16"), Tag = ProfileIds.Mode16 });
        startupBox.Items.Add(new ComboBoxItem { Content = T("settings.startup.18"), Tag = ProfileIds.Mode18 });
        startupBox.SelectedIndex = _draftStartup switch
        {
            ProfileIds.Classic => 1,
            ProfileIds.Mode16 => 2,
            ProfileIds.Mode18 => 3,
            _ => 0
        };
        startupBox.SelectionChanged += (_, _) =>
        {
            if (startupBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
                _draftStartup = tag;
        };
        stack.Children.Add(startupBox);

        var reduced = new CheckBox
        {
            Content = T("settings.reducedMotion"),
            IsChecked = _draftReducedMotion,
            Margin = new Thickness(0, 4, 0, 8)
        };
        reduced.Checked += (_, _) => _draftReducedMotion = true;
        reduced.Unchecked += (_, _) => _draftReducedMotion = false;
        stack.Children.Add(reduced);
        return stack;
    }

    private UIElement BuildSafety()
    {
        var stack = new StackPanel();
        stack.Children.Add(SectionTitle(T("settings.nav.safety")));
        var del = new CheckBox
        {
            Content = T("settings.confirmDelete"),
            IsChecked = _draftConfirmDelete,
            Margin = new Thickness(0, 4, 0, 10)
        };
        del.Checked += (_, _) => _draftConfirmDelete = true;
        del.Unchecked += (_, _) => _draftConfirmDelete = false;
        var move = new CheckBox
        {
            Content = T("settings.confirmMove"),
            IsChecked = _draftConfirmMove,
            Margin = new Thickness(0, 4, 0, 8)
        };
        move.Checked += (_, _) => _draftConfirmMove = true;
        move.Unchecked += (_, _) => _draftConfirmMove = false;
        stack.Children.Add(del);
        stack.Children.Add(move);
        return stack;
    }

    private UIElement BuildAbout()
    {
        var stack = new StackPanel();
        stack.Children.Add(SectionTitle(T("about.title")));
        stack.Children.Add(new TextBlock
        {
            Text = T("about.product"),
            FontFamily = (FontFamily?)TryFindResource("SettingsDisplayFont") ?? new FontFamily("Georgia"),
            FontSize = 22,
            Foreground = Brushes.WhiteSmoke,
            Margin = new Thickness(0, 0, 0, 4)
        });
        stack.Children.Add(new TextBlock
        {
            Text = $"{T("about.version")} {typeof(AppSettingsWindow).Assembly.GetName().Version?.ToString(3)}",
            FontFamily = UiSans(),
            Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xBE)),
            Margin = new Thickness(0, 0, 0, 10)
        });
        stack.Children.Add(new TextBlock
        {
            Text = T("about.description"),
            FontFamily = UiSans(),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xBE)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16),
            MaxWidth = 560
        });

        var devRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        devRow.Children.Add(GitHubMark(new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xEC))));
        var devText = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        devText.Children.Add(new TextBlock
        {
            Text = T("about.developer"),
            FontFamily = UiSans(),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x90, 0x90, 0x98))
        });
        devText.Children.Add(new TextBlock
        {
            Text = T("about.developerName"),
            FontFamily = UiSans(),
            FontSize = 15,
            Foreground = Brushes.WhiteSmoke
        });
        devRow.Children.Add(devText);
        stack.Children.Add(devRow);

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(MkBtn(T("about.openGitHub"), (_, _) => OpenGitHub(), primary: true));
        actions.Children.Add(MkBtn(T("about.openLogs"), (_, _) => OpenLogsFolder(), primary: false));
        stack.Children.Add(actions);

        stack.Children.Add(Label(T("about.logs")));
        stack.Children.Add(PathChip(ResolveLogsDir(), allowCopy: true));
        if (CheckForUpdates is { } checkUpdates)
            AddUpdateControls(stack, checkUpdates);
        return stack;
    }

    private void AddUpdateControls(StackPanel stack, Func<Task<GitHubUpdateChecker.Result>> checkUpdates)
    {
        stack.Children.Add(Label(T("update.title")));
        var status = new TextBlock { Foreground = Brushes.WhiteSmoke, TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(status);

        var result = InitialUpdateStatus;
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var openRelease = MkBtn(T("update.open"), (_, _) =>
        {
            if (result?.UpdatePage is { } page && !ExternalLinkLauncher.TryOpen(page, out _))
                ShowError(new InvalidOperationException(T("msg.openLinkFailed")), null);
        }, primary: false);

        void ShowUpdateStatus()
        {
            status.Text = result?.State switch
            {
                GitHubUpdateChecker.Status.Available => $"{T("update.available")} {result.Version}",
                GitHubUpdateChecker.Status.Current => T("update.current"),
                GitHubUpdateChecker.Status.Unavailable => T("update.unavailable"),
                _ => T("update.automatic")
            };
            openRelease.Visibility = result?.UpdatePage is null ? Visibility.Collapsed : Visibility.Visible;
        }

        actions.Children.Add(MkBtn(T("update.check"), async (sender, _) =>
        {
            var button = (Button)sender;
            button.IsEnabled = false;
            status.Text = T("update.checking");
            try
            {
                result = await checkUpdates();
                ShowUpdateStatus();
            }
            catch (OperationCanceledException) { }
            finally { button.IsEnabled = true; }
        }, primary: false));
        actions.Children.Add(openRelease);
        stack.Children.Add(actions);
        ShowUpdateStatus();
    }

    private UIElement BuildStorage()
    {
        try
        {
            var snap = DataLocationInfo.Capture(_resolution.Provider, _resolution.Mode, _resolution.DataRoot);
            var stack = new StackPanel();
            stack.Children.Add(SectionTitle(T("storage.title")));
            stack.Children.Add(Label(T("storage.root")));

            var pathRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var pathBox = new TextBox
            {
                Text = snap.DisplayPath,
                IsReadOnly = true,
                FontFamily = MonoFont(),
                FontSize = 12,
                ToolTip = snap.DisplayPath,
                TextWrapping = TextWrapping.NoWrap,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(pathBox, 0);
            pathRow.Children.Add(pathBox);

            var pathBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            pathBtns.Children.Add(IconBtn(CopyIcon(), T("storage.copy"), () =>
            {
                try
                {
                    Clipboard.SetText(snap.DisplayPath);
                    ShowTransientStatus(stack, T("storage.copied"));
                }
                catch (Exception ex) { ShowError(ex, () => ShowSection("storage")); }
            }));
            pathBtns.Children.Add(IconBtn(FolderIcon(), T("storage.open"), () => OpenPath(snap.DisplayPath)));
            Grid.SetColumn(pathBtns, 1);
            pathRow.Children.Add(pathBtns);
            stack.Children.Add(pathRow);

            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
            chips.Children.Add(StatChip(T("storage.size"), FormatBytes(snap.ProfileBytes)));
            chips.Children.Add(StatChip(T("storage.free"), FormatBytes(snap.FreeBytes)));
            chips.Children.Add(StatChip(T("storage.disk"), $"{snap.DriveType} · {snap.FileSystem}"));
            stack.Children.Add(chips);

            foreach (var p in snap.ProfilePaths)
                stack.Children.Add(ProfileCard(p));

            var backupBlock = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x30)),
                BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x15)),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 14),
                CornerRadius = new CornerRadius(6)
            };
            var backupStack = new StackPanel();
            backupStack.Children.Add(new TextBlock
            {
                Text = T("storage.backups"),
                FontFamily = UiSans(),
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.WhiteSmoke,
                Margin = new Thickness(0, 0, 0, 6)
            });
            backupStack.Children.Add(PathChip(snap.BackupHintPath ?? "", allowCopy: true));
            backupBlock.Child = backupStack;
            stack.Children.Add(backupBlock);

            var actions = new WrapPanel();
            actions.Children.Add(MkBtn(T("storage.change"), OnChangeLocation, primary: true));
            actions.Children.Add(MkBtn(T("storage.findLegacy"), OnFindLegacy, primary: false));
            actions.Children.Add(MkBtn(T("storage.integrity"), OnIntegrity, primary: false));
            stack.Children.Add(actions);

            var status = new TextBlock
            {
                Name = "StorageStatus",
                Margin = new Thickness(0, 12, 0, 0),
                FontFamily = UiSans(),
                Foreground = new SolidColorBrush(_accent),
                TextWrapping = TextWrapping.Wrap,
                Tag = "storage-status"
            };
            stack.Children.Add(status);
            return stack;
        }
        catch (Exception ex)
        {
            ShowError(ex, () => ShowSection("storage"));
            return new TextBlock
            {
                Text = T("settings.errorGeneric"),
                Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x7A, 0x7A)),
                TextWrapping = TextWrapping.Wrap,
                FontFamily = UiSans()
            };
        }
    }

    private void ShowTransientStatus(Panel stack, string text)
    {
        foreach (var child in stack.Children.OfType<TextBlock>())
        {
            if (Equals(child.Tag, "storage-status"))
            {
                child.Text = text;
                return;
            }
        }
    }

    private Border ProfileCard(DataLocationInfo.ProfilePathInfo p)
    {
        var accent = p.Label switch
        {
            "16+" => Color.FromRgb(0xD1, 0x84, 0x5B),
            "18+" => Color.FromRgb(0xC8, 0x62, 0x7A),
            _ => Color.FromRgb(0xC8, 0xA9, 0x6E)
        };
        var border = new Border
        {
            Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B)),
            Background = new SolidColorBrush(Color.FromArgb(0x18, accent.R, accent.G, accent.B))
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var strip = new Border
        {
            Background = new SolidColorBrush(accent),
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, 0, 10, 0)
        };
        Grid.SetColumn(strip, 0);
        grid.Children.Add(strip);

        var body = new StackPanel();
        Grid.SetColumn(body, 1);
        body.Children.Add(new TextBlock
        {
            Text = p.Label,
            FontFamily = UiSans(),
            FontWeight = FontWeights.SemiBold,
            FontSize = 16,
            Foreground = new SolidColorBrush(accent),
            Margin = new Thickness(0, 0, 0, 8)
        });
        body.Children.Add(PathRow(T("storage.db"), p.DatabasePath));
        body.Children.Add(PathRow(T("storage.media"), p.MediaRoot));
        var dbExists = File.Exists(p.DatabasePath);
        body.Children.Add(new TextBlock
        {
            Text = dbExists ? T("storage.dbOk") : T("storage.dbMissing"),
            FontFamily = UiSans(),
            FontSize = 12,
            Foreground = new SolidColorBrush(dbExists
                ? Color.FromRgb(0x7A, 0xC4, 0x9A)
                : Color.FromRgb(0xC4, 0x7A, 0x7A)),
            Margin = new Thickness(0, 6, 0, 0)
        });
        grid.Children.Add(body);
        border.Child = grid;
        return border;
    }

    private UIElement PathRow(string label, string path)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = UiSans(),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x90, 0x90, 0x98)),
            Margin = new Thickness(0, 0, 0, 2)
        });
        stack.Children.Add(PathChip(path, allowCopy: true));
        return stack;
    }

    private UIElement PathChip(string path, bool allowCopy)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new TextBox
        {
            Text = path,
            IsReadOnly = true,
            FontFamily = MonoFont(),
            FontSize = 12,
            ToolTip = path,
            TextWrapping = TextWrapping.NoWrap
        };
        Grid.SetColumn(box, 0);
        row.Children.Add(box);
        if (allowCopy)
        {
            var copy = IconBtn(CopyIcon(), T("storage.copy"), () =>
            {
                try { Clipboard.SetText(path); } catch { /* ignore */ }
            });
            copy.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(copy, 1);
            row.Children.Add(copy);
        }
        return row;
    }

    private Border StatChip(string label, string value)
    {
        var b = new Border
        {
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(10, 7, 10, 7),
            CornerRadius = new CornerRadius(6),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, _accent.R, _accent.G, _accent.B)),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x17))
        };
        var s = new StackPanel();
        s.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = UiSans(),
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x90))
        });
        s.Children.Add(new TextBlock
        {
            Text = value,
            FontFamily = UiSans(),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Foreground = Brushes.WhiteSmoke
        });
        b.Child = s;
        return b;
    }

    private void OnApplyCurrent(object sender, RoutedEventArgs e)
    {
        try
        {
            ClearError();
            _settings.Language = GlobalAppSettings.NormalizeLanguage(_draftLang);
            _settings.ColorTheme = _draftColorTheme;
            _settings.StartupProfile = _draftStartup;
            _settings.ReducedMotion = _draftReducedMotion;
            _settings.ConfirmDelete = _draftConfirmDelete;
            _settings.ConfirmCrossProfileMove = _draftConfirmMove;
            PersistAndNotify();
            _lang = _settings.Language;
            Title = T("settings.title");
            _titleBlock.Text = T("settings.title");
            RebuildNav();
            // Refresh footer button texts
            ShowSection(_section);
        }
        catch (Exception ex)
        {
            ShowError(ex, () => OnApplyCurrent(sender, e));
        }
    }

    private void PersistAndNotify()
    {
        GlobalAppSettingsStore.SaveAtomic(_appKind, _settings);
        _onSettingsSaved?.Invoke(_settings.Clone());
    }

    private async void OnChangeLocation(object sender, RoutedEventArgs e)
    {
        try
        {
            ClearError();
            var wizard = new CollectionLocationWizard(_appKind, _resolution.Provider);
            if (_prepareForRelocation is not null)
                await _prepareForRelocation().ConfigureAwait(true);

            wizard.Owner = this;
            wizard.ShowDialog();
            if (wizard.Result is CollectionLocationWizard.WizardResult.Relocated
                or CollectionLocationWizard.WizardResult.LeaveHere)
            {
                Relocated = true;
                Close();
                Close();
            }
            else
            {
                _resolution = DataLocationResolver.Resolve(_appKind);
                ShowSection("storage");
            }
        }
        catch (Exception ex)
        {
            ShowError(ex, () => OnChangeLocation(sender, e));
        }
    }

    private async void OnFindLegacy(object sender, RoutedEventArgs e)
    {
        try
        {
            ClearError();
            if (_prepareForRelocation is not null)
                await _prepareForRelocation().ConfigureAwait(true);

            var wizard = new LegacyStorageWizard(_resolution.Provider, _lang) { Owner = this };
            wizard.ShowDialog();
            if (wizard.Migrated)
            {
                Relocated = true;
                Close();
            }
        }
        catch (Exception ex)
        {
            ShowError(ex, () => OnFindLegacy(sender, e));
        }
    }

    private async void OnIntegrity(object sender, RoutedEventArgs e)
    {
        try
        {
            ClearError();
            var status = FindStorageStatus();
            if (status is not null) status.Text = T("storage.checking");
            var lines = new List<string>();
            var ids = new[] { ProfileIds.Classic, ProfileIds.Mode16, ProfileIds.Mode18 };
            foreach (var id in ids)
            {
                var db = ProfilePaths.For(_resolution.Provider, id).DatabasePath;
                var label = ProfileIds.DisplayName(id);
                if (!File.Exists(db))
                {
                    lines.Add($"{label}: {T("storage.dbMissing")}");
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
                    lines.Add($"{label}: integrity={integrity}");
                }
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA foreign_key_check;";
                    await using var r = await cmd.ExecuteReaderAsync().ConfigureAwait(true);
                    lines.Add(await r.ReadAsync().ConfigureAwait(true)
                        ? $"{label}: foreign_keys=FAIL"
                        : $"{label}: foreign_keys=ok");
                }
            }
            if (status is not null) status.Text = string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            ShowError(ex, () => OnIntegrity(sender, e));
        }
    }

    private TextBlock? FindStorageStatus()
    {
        if (_contentHost.Content is not DependencyObject root) return null;
        return FindByTag(root, "storage-status") as TextBlock;
    }

    private static DependencyObject? FindByTag(DependencyObject root, string tag)
    {
        if (root is FrameworkElement fe && Equals(fe.Tag, tag))
            return root;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindByTag(VisualTreeHelper.GetChild(root, i), tag);
            if (found is not null) return found;
        }
        if (root is Panel panel)
        {
            foreach (var child in panel.Children.OfType<DependencyObject>())
            {
                var found = FindByTag(child, tag);
                if (found is not null) return found;
            }
        }
        if (root is ContentControl cc && cc.Content is DependencyObject content)
            return FindByTag(content, tag);
        if (root is Border border && border.Child is DependencyObject borderChild)
            return FindByTag(borderChild, tag);
        return null;
    }

    private void ShowError(Exception ex, Action? retry)
    {
        StartupLog.Write(_appKind, "settings-error", ex.ToString());
        _errorRetry = retry;
        _errorText.Text = T("settings.errorGeneric") + "\n" + ex.Message;
        _errorBanner.Visibility = Visibility.Visible;
    }

    private void ClearError()
    {
        _errorBanner.Visibility = Visibility.Collapsed;
        _errorText.Text = "";
        _errorRetry = null;
    }

    private string ResolveLogsDir() =>
        string.IsNullOrWhiteSpace(_logsDir) ? ArtVaultIsolationRoots.LogsDirectory(_appKind) : _logsDir!;

    private void OpenLogsFolder() => OpenPath(ResolveLogsDir());

    private void OpenGitHub()
    {
        if (ExternalLinkLauncher.TryOpenGitHub(out var error))
            return;
        StartupLog.Write(_appKind, "external-link", "github open failed: " + (error ?? "unknown"));
        ShowError(new InvalidOperationException(T("msg.openLinkFailed") + (error is null ? "" : " (" + error + ")")), OpenGitHub);
    }

    private static void OpenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "/select,\"" + path + "\"",
                    UseShellExecute = true
                });
                return;
            }
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch { /* ignore */ }
    }

    private TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontFamily = (FontFamily?)TryFindResource("SettingsDisplayFont") ?? new FontFamily("Georgia"),
        FontSize = 22,
        Foreground = Brushes.WhiteSmoke,
        Margin = new Thickness(0, 0, 0, 14)
    };

    private TextBlock Label(string text) => new()
    {
        Text = text,
        FontFamily = UiSans(),
        Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xBE)),
        Margin = new Thickness(0, 0, 0, 4)
    };

    private FontFamily UiSans() =>
        (FontFamily?)TryFindResource("SettingsUiFont") ?? new FontFamily("Segoe UI");

    private FontFamily MonoFont() =>
        (FontFamily?)TryFindResource("SettingsMonoFont") ?? new FontFamily("Cascadia Mono, Consolas, Courier New");

    private Button MkBtn(string text, RoutedEventHandler handler, bool primary)
    {
        var b = new Button
        {
            Content = text,
            Margin = new Thickness(0, 0, 8, 0),
            Style = TryFindResource(primary ? "SettingsPrimaryButton" : "SettingsButton") as Style
        };
        if (b.Style is null)
        {
            b.Padding = new Thickness(14, 8, 14, 8);
            b.MinWidth = 108;
            b.Background = primary ? new SolidColorBrush(_accent) : Brushes.Transparent;
            b.Foreground = primary
                ? new SolidColorBrush(Color.FromRgb(0x12, 0x10, 0x0C))
                : new SolidColorBrush(_accent);
            b.BorderBrush = new SolidColorBrush(_accent);
            b.BorderThickness = primary ? new Thickness(0) : new Thickness(1);
        }
        b.Click += handler;
        return b;
    }

    private Button IconBtn(UIElement icon, string tooltip, Action action)
    {
        var b = new Button
        {
            Content = icon,
            ToolTip = tooltip,
            Margin = new Thickness(0, 0, 6, 0),
            Style = TryFindResource("SettingsIconButton") as Style
        };
        if (b.Style is null)
        {
            b.Width = 34;
            b.Height = 32;
            b.Background = Brushes.Transparent;
            b.BorderBrush = new SolidColorBrush(_accent);
            b.BorderThickness = new Thickness(1);
        }
        b.Click += (_, _) => action();
        return b;
    }

    private static UIElement CopyIcon()
    {
        var canvas = new Canvas { Width = 14, Height = 14 };
        canvas.Children.Add(new System.Windows.Shapes.Rectangle
        {
            Width = 9, Height = 9, Stroke = Brushes.WhiteSmoke, StrokeThickness = 1.2,
            RadiusX = 1, RadiusY = 1
        });
        Canvas.SetLeft(canvas.Children[0], 4);
        Canvas.SetTop(canvas.Children[0], 4);
        var back = new System.Windows.Shapes.Rectangle
        {
            Width = 9, Height = 9, Stroke = Brushes.WhiteSmoke, StrokeThickness = 1.2,
            RadiusX = 1, RadiusY = 1, Opacity = 0.7
        };
        Canvas.SetLeft(back, 1);
        Canvas.SetTop(back, 1);
        canvas.Children.Insert(0, back);
        return canvas;
    }

    private static UIElement FolderIcon()
    {
        return new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M1,3 H5 L6.5,5 H13 V12 H1 Z"),
            Stroke = Brushes.WhiteSmoke,
            StrokeThickness = 1.2,
            Fill = Brushes.Transparent,
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform
        };
    }

    private static UIElement GitHubMark(Brush brush)
    {
        // Simplified monochrome Octocat mark (vector, uses theme foreground).
        return new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(
                "M12,0.5 C5.4,0.5 0,5.9 0,12.5 C0,17.8 3.4,22.3 8.2,23.9 C8.8,24 9,23.6 9,23.3 " +
                "C9,23 9,22.2 9,21.2 C5.7,21.9 5,19.6 5,19.6 C4.5,18.2 3.7,17.8 3.7,17.8 " +
                "C2.6,17 3.8,17 3.8,17 C5,17.1 5.6,18.3 5.6,18.3 C6.7,20.2 8.5,19.6 9.1,19.3 " +
                "C9.2,18.5 9.5,17.9 9.9,17.6 C7.2,17.3 4.4,16.2 4.4,11.6 C4.4,10.3 4.9,9.2 5.7,8.4 " +
                "C5.6,8.1 5.2,6.9 5.8,5.3 C5.8,5.3 6.8,5 9,6.5 C9.9,6.2 10.9,6.1 12,6.1 " +
                "C13.1,6.1 14.1,6.2 15,6.5 C17.2,5 18.2,5.3 18.2,5.3 C18.8,6.9 18.4,8.1 18.3,8.4 " +
                "C19.1,9.2 19.6,10.3 19.6,11.6 C19.6,16.2 16.8,17.3 14.1,17.6 C14.5,18 14.9,18.8 14.9,20 " +
                "C14.9,21.7 14.9,23 14.9,23.3 C14.9,23.6 15.1,24 15.7,23.9 C20.6,22.3 24,17.8 24,12.5 " +
                "C24,5.9 18.6,0.5 12,0.5 Z"),
            Fill = brush,
            Width = 28,
            Height = 28,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true
        };
    }

    private static string FormatBytes(long n)
    {
        if (n < 1024) return $"{n} B";
        if (n < 1024 * 1024) return $"{n / 1024.0:0.#} KB";
        if (n < 1024L * 1024 * 1024) return $"{n / (1024.0 * 1024):0.#} MB";
        return $"{n / (1024.0 * 1024 * 1024):0.##} GB";
    }
}
