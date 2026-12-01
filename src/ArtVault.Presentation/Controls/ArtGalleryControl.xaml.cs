using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ArtVault.Presentation.ViewModels;

namespace ArtVault.Presentation.Controls;

public partial class ArtGalleryControl : UserControl
{
    public static readonly DependencyProperty ItemsProperty =
        DependencyProperty.Register(nameof(Items), typeof(object), typeof(ArtGalleryControl),
            new PropertyMetadata(null));

    public static readonly DependencyProperty GalleryProperty =
        DependencyProperty.Register(nameof(Gallery), typeof(ArtGalleryViewModel), typeof(ArtGalleryControl),
            new PropertyMetadata(null, OnGalleryChanged));

    public static readonly DependencyProperty RealizedCountProperty =
        DependencyProperty.Register(nameof(RealizedCount), typeof(int), typeof(ArtGalleryControl),
            new PropertyMetadata(0));

    public static readonly DependencyProperty TileClickCommandProperty =
        DependencyProperty.Register(nameof(TileClickCommand), typeof(ICommand), typeof(ArtGalleryControl));

    private VirtualizingMasonryPanel? _masonry;
    private System.Windows.Threading.DispatcherTimer? _anchorTimer;
    private System.Windows.Threading.DispatcherTimer? _layoutStableTimer;

    public object? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public ArtGalleryViewModel? Gallery
    {
        get => (ArtGalleryViewModel?)GetValue(GalleryProperty);
        set => SetValue(GalleryProperty, value);
    }

    public int RealizedCount
    {
        get => (int)GetValue(RealizedCountProperty);
        set => SetValue(RealizedCountProperty, value);
    }

    public ICommand? TileClickCommand
    {
        get => (ICommand?)GetValue(TileClickCommandProperty);
        set => SetValue(TileClickCommandProperty, value);
    }

    public ArtGalleryControl()
    {
        InitializeComponent();
#if !DEBUG
        DebugContainersBlock.Visibility = Visibility.Collapsed;
#endif
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        GalleryList.ItemContainerGenerator.StatusChanged += (_, _) => UpdateRealizedCount();
        GalleryList.LayoutUpdated += (_, _) =>
        {
            _masonry ??= FindMasonry(GalleryList);
            UpdateRealizedCount();
            ScheduleLayoutStableSignal();
        };

        if (Gallery is { PendingAnchorArtId: not null } g)
        {
            Dispatcher.BeginInvoke(() =>
            {
                _masonry ??= FindMasonry(GalleryList);
                _masonry?.RestoreAnchor(g.PendingAnchorArtId, g.PendingAnchorOffsetY);
                g.ClearPendingAnchor();
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private static void OnGalleryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ArtGalleryControl c && e.NewValue is ArtGalleryViewModel g)
            c.Items = g.Items;
    }

    private void UpdateRealizedCount()
    {
        var count = 0;
        for (var i = 0; i < GalleryList.Items.Count; i++)
        {
            if (GalleryList.ItemContainerGenerator.ContainerFromIndex(i) is not null)
                count++;
        }

        RealizedCount = count;
        if (Gallery is not null)
            Gallery.RealizedContainerCount = count;
    }

    private void ScheduleLayoutStableSignal()
    {
        if (Gallery is null) return;
        Gallery.ReportLayoutStable(false);
        _layoutStableTimer ??= new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(180)
        };
        _layoutStableTimer.Stop();
        _layoutStableTimer.Tick -= LayoutStableTimerOnTick;
        _layoutStableTimer.Tick += LayoutStableTimerOnTick;
        _layoutStableTimer.Start();
    }

    private void LayoutStableTimerOnTick(object? sender, EventArgs e)
    {
        _layoutStableTimer?.Stop();
        Gallery?.ReportLayoutStable(true);
    }

    private void GalleryList_OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Gallery is null) return;
        if (e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 400)
            _ = Gallery.LoadNextPageAsync();

        Gallery.ReportLayoutStable(false);
        _anchorTimer ??= new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _anchorTimer.Stop();
        _anchorTimer.Tick -= AnchorTimerOnTick;
        _anchorTimer.Tick += AnchorTimerOnTick;
        _anchorTimer.Start();
    }

    private void AnchorTimerOnTick(object? sender, EventArgs e)
    {
        _anchorTimer?.Stop();
        _masonry ??= FindMasonry(GalleryList);
        if (_masonry is null || Gallery is null) return;
        var (id, offset) = _masonry.CaptureAnchor();
        Gallery.ReportScrollAnchor(id, offset);
    }

    private void Tile_OnClick(object sender, MouseButtonEventArgs e)
    {
        // Web opens lightbox on single click (unless bulk-select mode — not in Stage 3.5 RO).
        if (sender is ListBoxItem { DataContext: ArtTileViewModel tile } && TileClickCommand?.CanExecute(tile) == true)
            TileClickCommand.Execute(tile);
    }

    private void Tile_OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: ArtTileViewModel tile } && TileClickCommand?.CanExecute(tile) == true)
            TileClickCommand.Execute(tile);
    }

    private static VirtualizingMasonryPanel? FindMasonry(DependencyObject root)
    {
        if (root is VirtualizingMasonryPanel p) return p;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = FindMasonry(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }

        return null;
    }
}
