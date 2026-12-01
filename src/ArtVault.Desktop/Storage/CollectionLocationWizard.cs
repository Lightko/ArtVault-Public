namespace ArtVault.Desktop.Storage;

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using IOPath = System.IO.Path;

/// <summary>
/// Custom first-run / relocate wizard for ArtVault.
/// </summary>
public sealed class CollectionLocationWizard : Window
{
    public enum WizardResult
    {
        Cancel = 0,
        LeaveHere = 1,
        Relocated = 2
    }

    public WizardResult Result { get; private set; } = WizardResult.Cancel;
    public DataLocationResolver.Resolution? ResolutionAfter { get; private set; }

    private readonly AppKind _kind;
    private readonly IAppDataRootProvider _sourceProvider;
    private readonly Grid _body = new();
    private readonly TextBlock _status = new();
    private string? _pendingTarget;
    private bool _busy;
    private CollectionInfo? _demoInfo;
    private Border? _chrome;

    // Classic tokens (ArtVault)
    private static readonly Color Gold = Color.FromRgb(0xC8, 0xA9, 0x6E);
    private static readonly Color GoldSoft = Color.FromRgb(0xA8, 0x8C, 0x55);
    private static readonly Color Bg = Color.FromRgb(0x09, 0x0A, 0x0C);
    private static readonly Color Surface = Color.FromRgb(0x12, 0x13, 0x18);
    private static readonly Color SurfaceLift = Color.FromRgb(0x17, 0x18, 0x1D);
    private static readonly Color BorderMuted = Color.FromRgb(0x29, 0x2B, 0x33);
    private static readonly Color Ivory = Color.FromRgb(0xE6, 0xE0, 0xD4);
    private static readonly Color TextMuted = Color.FromRgb(0x8A, 0x8A, 0x96);
    private static readonly Color TextBody = Color.FromRgb(0xC4, 0xC4, 0xCC);
    private static readonly Color Success = Color.FromRgb(0x60, 0xA0, 0x80);
    private static readonly Color Warn = Color.FromRgb(0xE0, 0xB0, 0x4A);
    private static readonly Color Danger = Color.FromRgb(0xC0, 0x60, 0x60);


    public CollectionLocationWizard(AppKind kind, IAppDataRootProvider sourceProvider)
    {
        _kind = kind;
        _sourceProvider = sourceProvider;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Width = 648;
        SizeToContent = SizeToContent.Height;
        MinHeight = 360;
        MaxHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = "ArtVault — хранилище";
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        TextOptions.SetTextHintingMode(this, TextHintingMode.Fixed);

        try
        {
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        }
        catch { /* optional */ }

        var accent = Accent;
        _chrome = BuildChrome(accent);
        Content = _chrome;
        ShowHome();
        Loaded += (_, _) => FitToContent();
    }

    private Color Accent => Gold;
    private Color AccentSoft => GoldSoft;
    private Color ThemeBg => Bg;
    private Color ThemeSurface => Surface;
    private Color ThemeSurfaceLift => SurfaceLift;
    private Color ThemeBorder => BorderMuted;
    private Color ThemeIvory => Ivory;
    private Color ThemeMuted => TextMuted;

    /// <summary>Visual-capture only: inject sample stats without touching bootstrap.</summary>
    public void SetVisualDemoInfo(string path, int classic, int mode18, long bytes, long free)
    {
        _demoInfo = new CollectionInfo
        {
            Path = path,
            ClassicArts = classic,
            Mode16Arts = 0,
            Mode18Arts = mode18,
            Bytes = bytes,
            Free = free
        };
    }

    /// <summary>Visual-capture helpers — do not use in production flow.</summary>
    public void VisualShowHome() => ShowHome();
    public void VisualShowConfirm(string target, long freeBytes)
    {
        _pendingTarget = target;
        ShowConfirm(new DataPathValidator.Result
        {
            Ok = true,
            NormalizedPath = target,
            FreeBytes = freeBytes,
            Warnings = new List<string>()
        });
    }
    public void VisualShowProgress(string stage, string? profile = null, int filesDone = 0, int filesTotal = 0, long bytesDone = 0, long bytesTotal = 0)
        => ShowProgress(stage, profile, filesDone, filesTotal, bytesDone, bytesTotal);
    public void VisualShowSuccess(string target)
    {
        var report = new DataRelocator.Report { Ok = true, TargetDataRoot = target };
        report.Profiles[ProfileIds.Classic] = new DataRelocator.ProfileVerify
        {
            TargetArts = 1115, ShaMatched = 1115, ShaTotal = 1115, Integrity = "ok", ForeignKeys = "ok"
        };
            report.Profiles[ProfileIds.Mode16] = new DataRelocator.ProfileVerify
            {
                TargetArts = 0, ShaMatched = 0, ShaTotal = 0, Integrity = "ok", ForeignKeys = "ok"
            };
            report.Profiles[ProfileIds.Mode18] = new DataRelocator.ProfileVerify
            {
                TargetArts = 1, ShaMatched = 1, ShaTotal = 1, Integrity = "ok", ForeignKeys = "ok"
            };
        ShowSuccess(report);
    }
    public void VisualShowError(string message)
    {
        ShowHome();
        _status.Text = message;
    }

    private Border BuildChrome(Color accent)
    {
        var outer = new Border
        {
            Background = new SolidColorBrush(ThemeBg),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xB8, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Effect = new DropShadowEffect
            {
                BlurRadius = 32,
                ShadowDepth = 0,
                Opacity = 0.58,
                Color = Colors.Black
            },
            Margin = new Thickness(12),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };

        var root = new DockPanel();

        var titleBar = BuildTitleBar(accent);
        DockPanel.SetDock(titleBar, Dock.Top);
        root.Children.Add(titleBar);

        _body.Margin = new Thickness(30, 22, 30, 24);
        root.Children.Add(_body);
        outer.Child = root;
        return outer;
    }

    private FrameworkElement BuildTitleBar(Color accent)
    {
        var bar = new Border
        {
            Height = 46,
            Background = new SolidColorBrush(ThemeSurface),
            BorderBrush = new SolidColorBrush(ThemeBorder),
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(12, 12, 0, 0),
            SnapsToDevicePixels = true
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 1 && e.OriginalSource is not Button)
                DragMove();
        };

        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0)
        };

        var icon = TryLoadAppIcon(22);
        if (icon != null)
        {
            icon.Margin = new Thickness(0, 0, 10, 0);
            brand.Children.Add(icon);
        }

        brand.Children.Add(BuildLogoText(accent));
        Grid.SetColumn(brand, 0);
        grid.Children.Add(brand);

        var close = MakeCloseButton(() =>
        {
            if (_busy) return;
            Result = WizardResult.Cancel;
            Close();
        });
        close.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(close, 1);
        grid.Children.Add(close);

        bar.Child = grid;
        return bar;
    }

    private FrameworkElement BuildLogoText(Color accent)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        // Match frontend ARTVAULT letter-spacing without WPF LetterSpacing API.
        var logo = new TextBlock
        {
            Text = LetterSpace("ARTVAULT"),
            FontFamily = UiFonts.DisplayLight,
            FontSize = 15,
            FontWeight = FontWeights.Light,
            Foreground = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true
        };
        TextOptions.SetTextFormattingMode(logo, TextFormattingMode.Display);
        panel.Children.Add(logo);


        return panel;
    }

    private static string LetterSpace(string text, bool thin = false)
    {
        var gap = thin ? "\u200A" : "\u2009";
        return string.Join(gap, text.ToCharArray());
    }

    private static Image? TryLoadAppIcon(int size)
    {
        try
        {
            var decoder = BitmapDecoder.Create(
                new Uri("pack://application:,,,/app.ico"),
                BitmapCreateOptions.None,
                BitmapCacheOption.OnLoad);
            var frame = decoder.Frames
                .OrderBy(f => Math.Abs(f.PixelWidth - size * 2))
                .FirstOrDefault() ?? decoder.Frames[0];
            return new Image
            {
                Source = frame,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                SnapsToDevicePixels = true
            };
        }
        catch
        {
            return null;
        }
    }

    private void FitToContent()
    {
        SizeToContent = SizeToContent.Height;
        UpdateLayout();
        if (_chrome == null) return;
        _chrome.Measure(new Size(Width, double.PositiveInfinity));
        var h = _chrome.DesiredSize.Height + 4;
        if (h < MinHeight) h = MinHeight;
        if (h > MaxHeight) h = MaxHeight;
        // Keep SizeToContent.Height so shorter screens stay compact.
        Height = h;
    }

    private void ShowHome()
    {
        _body.Children.Clear();
        var stack = new StackPanel();

        stack.Children.Add(TitleText(
            "Где хранить коллекцию?"));

        stack.Children.Add(SubtitleText(
            "Выберите диск для коллекции. Приложение останется на системном диске, а арты, база и резервные копии могут храниться отдельно."));

        var info = CaptureCollectionInfo();
        stack.Children.Add(MakeInfoCard(info));

        stack.Children.Add(MakeActionRow(
            secondaryLabel: "Оставить здесь",
            secondaryAction: ApplyLeaveHere,
            primaryLabel: "Выбрать другой диск",
            primaryAction: () => _ = BeginRelocateFlowAsync()));

        stack.Children.Add(new TextBlock
        {
            Text = "Расположение можно изменить позже в настройках хранилища.",
            FontFamily = UiFonts.Ui,
            FontSize = 12,
            Foreground = new SolidColorBrush(ThemeMuted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 14, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        });

        var closeLink = new Button
        {
            Content = "Закрыть приложение",
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = UiFonts.Ui,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xB0, ThemeMuted.R, ThemeMuted.G, ThemeMuted.B)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(8, 4, 8, 4),
            Template = FlatButtonTemplate()
        };
        closeLink.Click += (_, _) =>
        {
            if (_busy) return;
            Result = WizardResult.Cancel;
            Close();
        };
        closeLink.MouseEnter += (_, _) => closeLink.Foreground = new SolidColorBrush(ThemeIvory);
        closeLink.MouseLeave += (_, _) =>
            closeLink.Foreground = new SolidColorBrush(Color.FromArgb(0xB0, ThemeMuted.R, ThemeMuted.G, ThemeMuted.B));
        stack.Children.Add(closeLink);

        ResetStatus();
        stack.Children.Add(_status);
        _body.Children.Add(stack);
        Dispatcher.BeginInvoke(FitToContent, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void ApplyLeaveHere()
    {
        try
        {
            var boot = BootstrapStore.LoadOrCreate(_kind);
            boot.LayoutMode = DataLayoutMode.LegacyLocalAppData;
            boot.FirstRunPromptCompleted = true;
            boot.LastOpenedUtc = DateTimeOffset.UtcNow;
            boot.DataRoot = null;
            boot.LastKnownValidRoot = ProfilePaths.For(_sourceProvider, ProfileIds.Classic).ProfileRoot;
            boot.MigrationState = "none";
            boot.InstallPath = InstallerPathHints.DefaultInstallPath(_kind);
            BootstrapStore.SaveAtomic(_kind, boot);
            ResolutionAfter = DataLocationResolver.Resolve(_kind, allowDebugStageFallback: false);
            Result = WizardResult.LeaveHere;
            // Do NOT Close here — App closes wizard after Shell is MainWindow.
            Hide();
        }
        catch (Exception ex)
        {
            _status.Text = "Не удалось сохранить настройки: " + ex.Message;
            StartupLog.Write(_kind, "leave-here-failed", ex.ToString());
        }
    }

    private async Task BeginRelocateFlowAsync()
    {
        if (_busy) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Выберите папку для коллекции ArtVault"
        };
        if (dialog.ShowDialog(this) != true)
            return; // keep wizard open

        var target = ArtVaultCollectionDataRootProvider.ResolveFromParent(dialog.FolderName);

        var validation = DataPathValidator.Validate(target);
        if (!validation.Ok)
        {
            _status.Text = validation.Error;
            return;
        }

        _pendingTarget = target;
        ShowConfirm(validation);
    }

    private void ShowConfirm(DataPathValidator.Result validation)
    {
        _body.Children.Clear();
        var stack = new StackPanel();
        var info = CaptureCollectionInfo();

        stack.Children.Add(TitleText("Подтверждение переноса"));
        stack.Children.Add(SubtitleText("Проверьте путь и объём до начала копирования."));

        var targetCard = MakeSimpleCard();
        var targetInner = new StackPanel();
        targetInner.Children.Add(CardLabel("Будет создано"));
        targetInner.Children.Add(PathLine(_pendingTarget ?? validation.NormalizedPath ?? "", showCopy: true));
        targetCard.Child = targetInner;
        stack.Children.Add(targetCard);

        var stats = new UniformGridLike(5);
            stats.Add(StatCell(info.ClassicArts.ToString("N0", Ru), "Classic"));
            stats.Add(StatCell(info.Mode16Arts.ToString("N0", Ru), "16+"));
            stats.Add(StatCell(info.Mode18Arts.ToString("N0", Ru), "18+"));
            stats.Add(StatCell(FormatBytes(info.Bytes * 2 + 50_000_000), "Требуется"));
            stats.Add(StatCell(FormatBytes(validation.FreeBytes), "Доступно"));
        stack.Children.Add(stats.Element);


        if (validation.Warnings.Count > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = string.Join("\n", validation.Warnings),
                FontFamily = UiFonts.Ui,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Warn),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0)
            });
        }

        stack.Children.Add(MakeActionRow(
            secondaryLabel: "Назад",
            secondaryAction: ShowHome,
            primaryLabel: "Начать перенос",
            primaryAction: () => _ = RunRelocateAsync()));

        var otherFolder = new Button
        {
            Content = "Выбрать другую папку",
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = UiFonts.Ui,
            FontSize = 12.5,
            Foreground = new SolidColorBrush(AccentSoft),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(8, 4, 8, 4),
            Template = FlatButtonTemplate()
        };
        otherFolder.Click += (_, _) => _ = BeginRelocateFlowAsync();
        otherFolder.MouseEnter += (_, _) => otherFolder.Foreground = new SolidColorBrush(Accent);
        otherFolder.MouseLeave += (_, _) => otherFolder.Foreground = new SolidColorBrush(AccentSoft);
        stack.Children.Add(otherFolder);

        ResetStatus();
        stack.Children.Add(_status);
        _body.Children.Add(stack);
        Dispatcher.BeginInvoke(FitToContent, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private async Task RunRelocateAsync()
    {
        if (_busy || string.IsNullOrWhiteSpace(_pendingTarget)) return;
        _busy = true;
        ShowProgress("Подготовка…");

        try
        {
            var report = await DataRelocator.RelocateAsync(new DataRelocator.Options
            {
                AppKind = _kind,
                SourceProvider = _sourceProvider,
                TargetDataRoot = _pendingTarget!
            }, new Progress<string>(s => Dispatcher.Invoke(() => ShowProgress(s)))).ConfigureAwait(true);

            if (!report.Ok)
            {
                _busy = false;
                ShowHome();
                _status.Text = report.Error ?? "Перенос не удался";
                StartupLog.Write(_kind, "relocate-failed", report.Error ?? "");
                return;
            }

            ResolutionAfter = DataLocationResolver.Resolve(_kind, allowDebugStageFallback: false);
            Result = WizardResult.Relocated;
            ShowSuccess(report);
        }
        catch (Exception ex)
        {
            _busy = false;
            ShowHome();
            _status.Text = ex.Message;
            StartupLog.Write(_kind, "relocate-exception", ex.ToString());
        }
    }

    private void ShowProgress(
        string stage,
        string? profile = null,
        int filesDone = 0,
        int filesTotal = 0,
        long bytesDone = 0,
        long bytesTotal = 0)
    {
        _body.Children.Clear();
        var stack = new StackPanel();
        stack.Children.Add(TitleText("Перенос коллекции"));
        stack.Children.Add(SubtitleText("Идёт безопасное копирование. Не выключайте компьютер."));

        var card = MakeSimpleCard();
        var inner = new StackPanel();
        inner.Children.Add(new TextBlock
        {
            Text = stage,
            FontFamily = UiFonts.UiSemiBold,
            FontSize = 14,
            Foreground = new SolidColorBrush(ThemeIvory),
            TextWrapping = TextWrapping.Wrap
        });

        if (!string.IsNullOrWhiteSpace(profile))
        {
            inner.Children.Add(new TextBlock
            {
                Text = "Сейчас: " + profile,
                FontFamily = UiFonts.Ui,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(ThemeMuted),
                Margin = new Thickness(0, 8, 0, 0)
            });
        }

        if (filesTotal > 0)
        {
            inner.Children.Add(new TextBlock
            {
                Text = $"Файлы {filesDone:N0} / {filesTotal:N0}",
                FontFamily = UiFonts.Ui,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(TextBody),
                Margin = new Thickness(0, 10, 0, 0)
            });
        }

        if (bytesTotal > 0)
        {
            inner.Children.Add(new TextBlock
            {
                Text = $"{FormatBytes(bytesDone)} / {FormatBytes(bytesTotal)}",
                FontFamily = UiFonts.Ui,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(TextBody),
                Margin = new Thickness(0, 4, 0, 0)
            });
        }

        double ratio = 0;
        if (filesTotal > 0) ratio = Math.Clamp(filesDone / (double)filesTotal, 0, 1);
        else if (bytesTotal > 0) ratio = Math.Clamp(bytesDone / (double)bytesTotal, 0, 1);

        inner.Children.Add(MakeProgressTrack(ratio, indeterminate: filesTotal == 0 && bytesTotal == 0));
        card.Child = inner;
        stack.Children.Add(card);

        _body.Children.Add(stack);
        Dispatcher.BeginInvoke(FitToContent, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void ShowSuccess(DataRelocator.Report report)
    {
        _busy = false;
        _body.Children.Clear();
        var stack = new StackPanel();

        stack.Children.Add(TitleText("Коллекция перенесена"));
        stack.Children.Add(new TextBlock
        {
            Text = "Проверка целостности пройдена. Можно открыть приложение.",
            FontFamily = UiFonts.Ui,
            FontSize = 13.5,
            Foreground = new SolidColorBrush(Success),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 18)
        });

        var card = MakeSimpleCard();
        var inner = new StackPanel();
        inner.Children.Add(CardLabel("Новый путь"));
        inner.Children.Add(PathLine(report.TargetDataRoot ?? "", showCopy: true));

        foreach (var (id, v) in report.Profiles)
        {
            var label = id switch
            {
                ProfileIds.Classic => "Classic",
                ProfileIds.Mode16 => "16+",
                ProfileIds.Mode18 => "18+",
                _ => ProfileIds.DisplayName(id)
            };

            inner.Children.Add(new TextBlock
            {
                Text = $"{label}: {v.TargetArts:N0} · SHA {v.ShaMatched}/{v.ShaTotal} · {v.Integrity}",
                FontFamily = UiFonts.Ui,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(TextBody),
                Margin = new Thickness(0, 10, 0, 0)
            });
        }

        card.Child = inner;
        stack.Children.Add(card);

        stack.Children.Add(MakeActionRow(
            secondaryLabel: null,
            secondaryAction: null,
            primaryLabel: "Открыть ArtVault",
            primaryAction: () => Hide(),
            primaryOnly: true));

        _body.Children.Add(stack);
        Dispatcher.BeginInvoke(FitToContent, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private CollectionInfo CaptureCollectionInfo()
    {
        if (_demoInfo != null) return _demoInfo;

        var info = new CollectionInfo();
        try
        {
            if (_kind == AppKind.ArtVault)
            {
                info.ClassicArts = CountArts(ProfilePaths.For(_sourceProvider, ProfileIds.Classic).DatabasePath);
                info.Mode16Arts = CountArts(ProfilePaths.For(_sourceProvider, ProfileIds.Mode16).DatabasePath);
                info.Mode18Arts = CountArts(ProfilePaths.For(_sourceProvider, ProfileIds.Mode18).DatabasePath);
                info.Path = ProfilePaths.For(_sourceProvider, ProfileIds.Classic).ProfileRoot;
                info.Bytes = DirSize(ProfilePaths.For(_sourceProvider, ProfileIds.Classic).ProfileRoot)
                             + DirSize(ProfilePaths.For(_sourceProvider, ProfileIds.Mode16).ProfileRoot)
                             + DirSize(ProfilePaths.For(_sourceProvider, ProfileIds.Mode18).ProfileRoot);
            }
            else
            {
                info.Bytes = DirSize(info.Path);
            }

            var drive = new DriveInfo(IOPath.GetPathRoot(info.Path)!);
            if (drive.IsReady) info.Free = drive.AvailableFreeSpace;
        }
        catch { /* display best-effort */ }
        return info;
    }

    private Border MakeInfoCard(CollectionInfo info)
    {
        var card = MakeSimpleCard();
        var root = new DockPanel();

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 12)
        };
        header.Children.Add(MakeDiskIcon());
        header.Children.Add(new TextBlock
        {
            Text = "Текущее хранилище",
            FontFamily = UiFonts.UiSemiBold,
            FontSize = 13,
            Foreground = new SolidColorBrush(ThemeIvory),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        });
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var pathBlock = PathLine(info.Path, showCopy: true);
        pathBlock.Margin = new Thickness(0, 0, 0, 14);
        DockPanel.SetDock(pathBlock, Dock.Top);
        root.Children.Add(pathBlock);

        var stats = new UniformGridLike(5);
            stats.Add(StatCell(info.ClassicArts.ToString("N0", Ru), "Classic"));
            stats.Add(StatCell(info.Mode16Arts.ToString("N0", Ru), "16+"));
            stats.Add(StatCell(info.Mode18Arts.ToString("N0", Ru), "18+"));
            stats.Add(StatCell(FormatBytes(info.Bytes), "Занято"));
            stats.Add(StatCell(FormatBytes(info.Free), "Свободно"));
        root.Children.Add(stats.Element);

        card.Child = root;
        return card;
    }

    private Border MakeSimpleCard()
    {
        return new Border
        {
            Background = new SolidColorBrush(ThemeSurfaceLift),
            BorderBrush = new SolidColorBrush(ThemeBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 0, 0, 18),
            SnapsToDevicePixels = true
        };
    }

    private FrameworkElement PathLine(string path, bool showCopy)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tb = new TextBlock
        {
            Text = EllipsizeMiddle(path, 62),
            ToolTip = path,
            FontFamily = UiFonts.Ui,
            FontSize = 12.5,
            Foreground = new SolidColorBrush(TextBody),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(tb, 0);
        row.Children.Add(tb);

        if (showCopy && !string.IsNullOrWhiteSpace(path))
        {
            var copy = new Button
            {
                Content = "Копировать",
                Cursor = Cursors.Hand,
                FontFamily = UiFonts.Ui,
                FontSize = 11,
                Foreground = new SolidColorBrush(AccentSoft),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 2, 0, 2),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Template = FlatButtonTemplate()
            };
            copy.Click += (_, _) =>
            {
                try { Clipboard.SetText(path); }
                catch { /* ignore */ }
            };
            copy.MouseEnter += (_, _) => copy.Foreground = new SolidColorBrush(Accent);
            copy.MouseLeave += (_, _) => copy.Foreground = new SolidColorBrush(AccentSoft);
            Grid.SetColumn(copy, 1);
            row.Children.Add(copy);
        }

        return row;
    }

    private FrameworkElement StatCell(string value, string label)
    {
        var border = new Border
        {
            Padding = new Thickness(6, 4, 6, 4),
            Margin = new Thickness(0, 0, 4, 0)
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock
        {
            Text = value,
            FontFamily = UiFonts.DisplayLight,
            FontSize = 22,
            Foreground = new SolidColorBrush(Accent),
            LineHeight = 26
        });
        sp.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = UiFonts.Ui,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(ThemeMuted),
            Margin = new Thickness(0, 2, 0, 0)
        });
        border.Child = sp;
        return border;
    }

    private FrameworkElement MakeDiskIcon()
    {
        var g = new Canvas { Width = 18, Height = 18 };
        var drive = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M2,5.5 H16 V13.5 H2 Z M2,8.2 H16"),
            Stroke = new SolidColorBrush(AccentSoft),
            StrokeThickness = 1.2,
            Fill = Brushes.Transparent,
            Width = 18,
            Height = 18,
            Stretch = Stretch.Uniform
        };
        g.Children.Add(drive);
        return g;
    }

    private FrameworkElement MakeProgressTrack(double ratio, bool indeterminate)
    {
        var track = new Border
        {
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(ThemeBorder),
            Margin = new Thickness(0, 16, 0, 0),
            ClipToBounds = true,
            SnapsToDevicePixels = true
        };

        if (indeterminate)
        {
            var fill = new Border
            {
                Width = 120,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Accent),
                CornerRadius = new CornerRadius(4)
            };
            track.Child = fill;
            var anim = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = -120,
                To = 520,
                Duration = TimeSpan.FromSeconds(1.4),
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
            };
            fill.RenderTransform = new TranslateTransform();
            fill.RenderTransform.BeginAnimation(TranslateTransform.XProperty, anim);
        }
        else
        {
            track.Child = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = Math.Max(8, 560 * ratio),
                Background = new SolidColorBrush(Accent),
                CornerRadius = new CornerRadius(4)
            };
        }

        return track;
    }

    private FrameworkElement MakeActionRow(
        string? secondaryLabel,
        Action? secondaryAction,
        string primaryLabel,
        Action primaryAction,
        bool primaryOnly = false)
    {
        var wrap = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };

        var row = new Grid();
        if (primaryOnly || secondaryLabel == null)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var primary = MakePrimaryButton(primaryLabel, primaryAction);
            primary.HorizontalAlignment = HorizontalAlignment.Right;
            primary.MinWidth = 200;
            Grid.SetColumn(primary, 0);
            row.Children.Add(primary);
        }
        else
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var secondary = MakeOutlineButton(secondaryLabel, secondaryAction!);
            secondary.MinWidth = 148;
            Grid.SetColumn(secondary, 0);
            row.Children.Add(secondary);

            var primary = MakePrimaryButton(primaryLabel, primaryAction);
            primary.MinWidth = 196;
            Grid.SetColumn(primary, 2);
            row.Children.Add(primary);
        }

        wrap.Children.Add(row);
        return wrap;
    }

    private Button MakePrimaryButton(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            Height = 44,
            Cursor = Cursors.Hand,
            Background = new SolidColorBrush(Accent),
            Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x14, 0x08)),
            FontFamily = UiFonts.UiSemiBold,
            FontSize = 13.5,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(22, 0, 22, 0),
            Template = RoundedButtonTemplate(9),
            FocusVisualStyle = FocusRingStyle()
        };
        b.Click += (_, _) => onClick();
        b.MouseEnter += (_, _) =>
        {
            if (b.IsEnabled)
                b.Background = new SolidColorBrush(Color.FromRgb(
                    (byte)Math.Min(255, Accent.R + 12),
                    (byte)Math.Min(255, Accent.G + 10),
                    (byte)Math.Min(255, Accent.B + 8)));
        };
        b.MouseLeave += (_, _) => b.Background = new SolidColorBrush(Accent);
        b.PreviewMouseLeftButtonDown += (_, _) =>
            b.Background = new SolidColorBrush(AccentSoft);
        return b;
    }

    private Button MakeOutlineButton(string text, Action onClick, bool fullWidth = false)
    {
        var b = new Button
        {
            Content = text,
            Height = 44,
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(ThemeIvory),
            FontFamily = UiFonts.UiSemiBold,
            FontSize = 13.5,
            BorderBrush = new SolidColorBrush(ThemeBorder),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 0, 18, 0),
            HorizontalAlignment = fullWidth ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            Template = RoundedButtonTemplate(9),
            FocusVisualStyle = FocusRingStyle()
        };
        b.Click += (_, _) => onClick();
        b.MouseEnter += (_, _) =>
        {
            b.BorderBrush = new SolidColorBrush(AccentSoft);
            b.Foreground = new SolidColorBrush(Accent);
        };
        b.MouseLeave += (_, _) =>
        {
            b.BorderBrush = new SolidColorBrush(ThemeBorder);
            b.Foreground = new SolidColorBrush(ThemeIvory);
        };
        return b;
    }

    private Button MakeCloseButton(Action onClick)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M3 3l6 6M9 3L3 9"),
            Stroke = new SolidColorBrush(Color.FromRgb(0x73, 0x78, 0x89)),
            StrokeThickness = 1.25,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 11,
            Height = 11,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var b = new Button
        {
            Content = path,
            Width = 40,
            Height = 32,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = "Закрыть",
            Template = RoundedButtonTemplate(5),
            FocusVisualStyle = FocusRingStyle()
        };
        b.Click += (_, _) => onClick();
        b.MouseEnter += (_, _) =>
        {
            b.Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x78, 0x24, 0x2A));
            path.Stroke = new SolidColorBrush(Color.FromRgb(0xF0, 0xE8, 0xE8));
        };
        b.MouseLeave += (_, _) =>
        {
            b.Background = Brushes.Transparent;
            path.Stroke = new SolidColorBrush(Color.FromRgb(0x73, 0x78, 0x89));
        };
        return b;
    }

    private TextBlock TitleText(string t) => new()
    {
        Text = t,
        FontFamily = UiFonts.DisplayLight,
        FontSize = 32,
        FontWeight = FontWeights.Light,
        Foreground = new SolidColorBrush(ThemeIvory),
        Margin = new Thickness(0, 0, 0, 10),
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 38
    };

    private TextBlock SubtitleText(string t) => new()
    {
        Text = t,
        FontFamily = UiFonts.Ui,
        FontSize = 13.5,
        LineHeight = 20,
        Foreground = new SolidColorBrush(TextBody),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 22)
    };

    private TextBlock CardLabel(string t) => new()
    {
        Text = t,
        FontFamily = UiFonts.UiSemiBold,
        FontSize = 12,
        Foreground = new SolidColorBrush(ThemeMuted),
        Margin = new Thickness(0, 0, 0, 6)
    };

    private void ResetStatus()
    {
        if (_status.Parent is Panel parent)
            parent.Children.Remove(_status);

        _status.FontFamily = UiFonts.Ui;
        _status.FontSize = 12.5;
        _status.Foreground = new SolidColorBrush(Danger);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 12, 0, 0);
        _status.Text = "";
    }

    private static ControlTemplate RoundedButtonTemplate(double radius)
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        border.SetValue(Border.SnapsToDevicePixelsProperty, true);
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        template.VisualTree = border;
        return template;
    }

    private static ControlTemplate FlatButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        template.VisualTree = content;
        return template;
    }

    private Style FocusRingStyle()
    {
        var style = new Style(typeof(Control));
        var template = new ControlTemplate();
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.MarginProperty, new Thickness(-2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(0xA0, Accent.R, Accent.G, Accent.B)));
        template.VisualTree = border;
        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private static int CountArts(string db)
    {
        if (!File.Exists(db)) return 0;
        try
        {
            using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = db, Mode = SqliteOpenMode.ReadOnly, Pooling = false
            }.ToString());
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM arts;";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
        catch { return 0; }
    }

    private static long DirSize(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        try
        {
            return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }
        catch (UnauthorizedAccessException) { return 0; }
        catch (IOException) { return 0; }
    }

    private static string FormatBytes(long n)
    {
        if (n < 1024) return $"{n} Б";
        if (n < 1024 * 1024) return string.Format(Ru, "{0:0.#} КБ", n / 1024.0);
        if (n < 1024L * 1024 * 1024) return string.Format(Ru, "{0:0.#} МБ", n / (1024.0 * 1024));
        return string.Format(Ru, "{0:0.#} ГБ", n / (1024.0 * 1024 * 1024));
    }

    private static string EllipsizeMiddle(string path, int maxChars)
    {
        if (string.IsNullOrEmpty(path) || path.Length <= maxChars) return path;
        var keep = Math.Max(8, (maxChars - 3) / 2);
        return path[..keep] + "…" + path[^keep..];
    }

    private sealed class CollectionInfo
    {
        public string Path { get; set; } = "";
        public int ClassicArts { get; set; }
        public int Mode16Arts { get; set; }
        public int Mode18Arts { get; set; }
        public long Bytes { get; set; }
        public long Free { get; set; }
    }

    /// <summary>Simple equal-column strip without UniformGrid dependency quirks.</summary>
    private sealed class UniformGridLike
    {
        private readonly Grid _grid = new() { Margin = new Thickness(0, 2, 0, 0) };
        private readonly int _cols;
        private int _index;

        public UniformGridLike(int cols)
        {
            _cols = Math.Max(1, cols);
            for (var i = 0; i < _cols; i++)
                _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        public FrameworkElement Element => _grid;

        public void Add(FrameworkElement child)
        {
            var row = _index / _cols;
            while (_grid.RowDefinitions.Count <= row)
                _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var col = _index % _cols;
            Grid.SetRow(child, row);
            Grid.SetColumn(child, col);
            _grid.Children.Add(child);
            _index++;
        }
    }
}

public static class UiFonts
{
    private static FontFamily? _ui;
    private static FontFamily? _uiSemi;
    private static FontFamily? _display;
    private static FontFamily? _displayLight;

    public static FontFamily Ui => _ui ??= Load("Rajdhani", "Rajdhani-Regular.ttf") ?? new FontFamily("Segoe UI");
    public static FontFamily UiSemiBold => _uiSemi ??= Load("Rajdhani", "Rajdhani-SemiBold.ttf") ?? Ui;
    public static FontFamily Display => _display ??= Load("Cormorant Garamond", "CormorantGaramond-Regular.ttf") ?? new FontFamily("Georgia");
    public static FontFamily DisplayLight => _displayLight ??= Load("Cormorant Garamond", "CormorantGaramond-Light.ttf") ?? Display;

    private static FontFamily? Load(string familyName, string fileName)
    {
        try
        {
            var candidates = new[]
            {
                IOPath.Combine(AppContext.BaseDirectory, "wwwroot", "classic", "fonts", fileName),
                IOPath.Combine(AppContext.BaseDirectory, "wwwroot", "fonts", fileName)
            };
            foreach (var f in candidates)
            {
                if (!File.Exists(f)) continue;
                var dir = IOPath.GetDirectoryName(f)!.Replace('\\', '/') + "/";
                return new FontFamily(new Uri("file:///" + dir), "./#" + familyName);
            }
        }
        catch { /* fallback */ }
        return null;
    }
}

public static class StartupLog
{
    public static void Write(AppKind kind, string eventName, string details)
    {
        try
        {
            var dir = ArtVaultIsolationRoots.LogsDirectory(kind);
            Directory.CreateDirectory(dir);
            var path = IOPath.Combine(dir, "startup.log");
            File.AppendAllText(path,
                $"{DateTimeOffset.Now:O}\t{eventName}\t{details.Replace('\n', ' ')}\n");
        }
        catch { /* ignore */ }
    }
}
