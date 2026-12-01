namespace ArtVault.Presentation.Controls;

using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

/// <summary>Fixed-size virtualizing wrap panel with container recycling.</summary>
public sealed class VirtualizingWrapPanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty ItemWidthProperty =
        DependencyProperty.Register(nameof(ItemWidth), typeof(double), typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(148.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ItemHeightProperty =
        DependencyProperty.Register(nameof(ItemHeight), typeof(double), typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(208.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty RealizedContainerCountProperty =
        DependencyProperty.RegisterAttached("RealizedContainerCount", typeof(int), typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(0));

    private bool _canHorizontallyScroll;
    private bool _canVerticallyScroll = true;
    private Size _extent;
    private Size _viewport;
    private Vector _offset;

    public double ItemWidth
    {
        get => (double)GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    public double ItemHeight
    {
        get => (double)GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    public static int GetRealizedContainerCount(DependencyObject obj) =>
        (int)obj.GetValue(RealizedContainerCountProperty);

    public static void SetRealizedContainerCount(DependencyObject obj, int value) =>
        obj.SetValue(RealizedContainerCountProperty, value);

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        UpdateScrollInfo(availableSize);
        var generator = (ItemContainerGenerator)ItemContainerGenerator;
        var itemGenerator = (IItemContainerGenerator)generator;
        var startIndex = GetFirstVisibleIndex();
        var endIndex = GetLastVisibleIndex(startIndex);
        var realized = 0;

        using (itemGenerator.StartAt(new GeneratorPosition(startIndex, 0), GeneratorDirection.Forward, true))
        {
            for (var i = startIndex; i <= endIndex; i++)
            {
                var child = itemGenerator.GenerateNext(out var isNewlyRealized) as UIElement;
                if (child is null) continue;
                if (isNewlyRealized)
                    AddInternalChild(child);
                child.Measure(new Size(ItemWidth, ItemHeight));
                realized++;
            }
        }

        RemoveInvisibleChildren(startIndex, endIndex, generator);
        var host = TemplatedParent as DependencyObject ?? this;
        SetRealizedContainerCount(host, realized);
        return new Size(Math.Min(availableSize.Width, _extent.Width), _extent.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = (ItemContainerGenerator)ItemContainerGenerator;
        var startIndex = GetFirstVisibleIndex();
        var endIndex = GetLastVisibleIndex(startIndex);
        var cols = Math.Max(1, ColumnsFor(finalSize.Width));

        for (var i = startIndex; i <= endIndex; i++)
        {
            var child = generator.ContainerFromIndex(i) as UIElement;
            if (child is null) continue;
            var col = i % cols;
            var row = i / cols;
            child.Arrange(new Rect(col * ItemWidth, row * ItemHeight - _offset.Y, ItemWidth, ItemHeight));
        }

        return finalSize;
    }

    private void RemoveInvisibleChildren(int startIndex, int endIndex, ItemContainerGenerator generator)
    {
        var itemGenerator = (IItemContainerGenerator)generator;
        for (var i = InternalChildren.Count - 1; i >= 0; i--)
        {
            if (InternalChildren[i] is not UIElement ui) continue;
            var index = generator.IndexFromContainer(ui);
            if (index < startIndex || index > endIndex)
            {
                itemGenerator.Remove(new GeneratorPosition(index, 0), 1);
                RemoveInternalChildRange(i, 1);
            }
        }
    }

    private int ItemCount
    {
        get
        {
            var owner = ItemsControl.GetItemsOwner(this);
            return owner?.Items.Count ?? 0;
        }
    }

    private int ColumnsFor(double width) =>
        Math.Max(1, (int)Math.Floor(Math.Max(1, width) / Math.Max(1, ItemWidth)));

    private void UpdateScrollInfo(Size availableSize)
    {
        var cols = ColumnsFor(availableSize.Width);
        var count = ItemCount;
        var rows = count == 0 ? 0 : (count + cols - 1) / cols;
        _extent = new Size(cols * ItemWidth, rows * ItemHeight);
        _viewport = availableSize;
        _offset = new Vector(0, VerticalOffset);
        ScrollOwner?.InvalidateScrollInfo();
    }

    private int GetFirstVisibleIndex()
    {
        if (ItemCount == 0) return 0;
        var cols = ColumnsFor(_viewport.Width);
        var firstRow = Math.Max(0, (int)Math.Floor(_offset.Y / ItemHeight));
        return Math.Min(ItemCount - 1, firstRow * cols);
    }

    private int GetLastVisibleIndex(int startIndex)
    {
        if (ItemCount == 0) return -1;
        var cols = ColumnsFor(_viewport.Width);
        var visibleRows = (int)Math.Ceiling(_viewport.Height / ItemHeight) + 1;
        var lastRow = (int)Math.Floor(_offset.Y / ItemHeight) + visibleRows;
        var end = (lastRow + 1) * cols - 1;
        return Math.Min(ItemCount - 1, Math.Max(startIndex, end));
    }

    public void SetScrollOwner(ScrollContentPresenter? owner) { }

    public bool CanHorizontallyScroll
    {
        get => _canHorizontallyScroll;
        set => _canHorizontallyScroll = value;
    }

    public bool CanVerticallyScroll
    {
        get => _canVerticallyScroll;
        set => _canVerticallyScroll = value;
    }

    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => _offset.X;
    public double VerticalOffset => _offset.Y;
    public ScrollViewer? ScrollOwner { get; set; }

    public void LineUp() => SetVerticalOffset(VerticalOffset - ItemHeight * 0.5);
    public void LineDown() => SetVerticalOffset(VerticalOffset + ItemHeight * 0.5);
    public void LineLeft() => SetHorizontalOffset(HorizontalOffset - ItemWidth);
    public void LineRight() => SetHorizontalOffset(HorizontalOffset + ItemWidth);
    public void PageUp() => SetVerticalOffset(VerticalOffset - _viewport.Height);
    public void PageDown() => SetVerticalOffset(VerticalOffset + _viewport.Height);
    public void PageLeft() => SetHorizontalOffset(HorizontalOffset - _viewport.Width);
    public void PageRight() => SetHorizontalOffset(HorizontalOffset + _viewport.Width);
    public void MouseWheelUp() => LineUp();
    public void MouseWheelDown() => LineDown();
    public void MouseWheelLeft() => LineLeft();
    public void MouseWheelRight() => LineRight();

    public void SetHorizontalOffset(double offset)
    {
        _offset.X = Math.Max(0, Math.Min(offset, Math.Max(0, _extent.Width - _viewport.Width)));
        InvalidateMeasure();
    }

    public void SetVerticalOffset(double offset)
    {
        _offset.Y = Math.Max(0, Math.Min(offset, Math.Max(0, _extent.Height - _viewport.Height)));
        InvalidateMeasure();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (visual is not UIElement element) return rectangle;
        var index = ((ItemContainerGenerator)ItemContainerGenerator).IndexFromContainer(element);
        if (index < 0) return rectangle;
        var cols = ColumnsFor(_viewport.Width);
        var y = index / cols * ItemHeight;
        if (y < VerticalOffset)
            SetVerticalOffset(y);
        else if (y + ItemHeight > VerticalOffset + _viewport.Height)
            SetVerticalOffset(y + ItemHeight - _viewport.Height);
        return rectangle;
    }
}
