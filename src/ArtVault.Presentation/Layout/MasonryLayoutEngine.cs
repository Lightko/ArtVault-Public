namespace ArtVault.Presentation.Layout;

/// <summary>
/// Shortest-column masonry packer approximating Classic web CSS multi-column density
/// (.agrid columns + 12px gaps). Not byte-identical to CSS column-fill:balance, but
/// preserves aspect ratios and column breakpoints from the web reference.
/// </summary>
public static class MasonryLayoutEngine
{
    public const double Gap = 12.0;
    public const double Overscan = 400.0;

    public static int ColumnCountForWidth(double viewportWidth) => viewportWidth switch
    {
        <= 420 => 1,
        <= 700 => 2,
        <= 1100 => 3,
        _ => 4
    };

    public static IReadOnlyList<MasonryItemRect> Pack(
        IReadOnlyList<double> aspectsHeightOverWidth,
        double viewportWidth,
        double gap = Gap)
    {
        if (aspectsHeightOverWidth.Count == 0 || viewportWidth <= 0)
            return Array.Empty<MasonryItemRect>();

        var cols = ColumnCountForWidth(viewportWidth);
        var colWidth = (viewportWidth - gap * (cols - 1)) / cols;
        if (colWidth <= 1) colWidth = 1;

        var heights = new double[cols];
        var result = new MasonryItemRect[aspectsHeightOverWidth.Count];

        for (var i = 0; i < aspectsHeightOverWidth.Count; i++)
        {
            var aspect = aspectsHeightOverWidth[i];
            if (aspect < 0.35) aspect = 0.35;
            if (aspect > 3.0) aspect = 3.0;

            var col = 0;
            for (var c = 1; c < cols; c++)
            {
                if (heights[c] < heights[col])
                    col = c;
            }

            var x = col * (colWidth + gap);
            var y = heights[col];
            var h = colWidth * aspect;
            result[i] = new MasonryItemRect(i, x, y, colWidth, h, col);
            heights[col] = y + h + gap;
        }

        return result;
    }

    public static double TotalHeight(IReadOnlyList<MasonryItemRect> rects, double gap = Gap)
    {
        if (rects.Count == 0) return 0;
        var max = 0.0;
        foreach (var r in rects)
            max = Math.Max(max, r.Y + r.Height);
        return max;
    }

    public static IEnumerable<int> VisibleIndices(
        IReadOnlyList<MasonryItemRect> rects,
        double scrollY,
        double viewportHeight,
        double overscan = Overscan)
    {
        var top = scrollY - overscan;
        var bottom = scrollY + viewportHeight + overscan;
        for (var i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            if (r.Y + r.Height < top) continue;
            if (r.Y > bottom) continue;
            yield return i;
        }
    }

    public static (long? AnchorId, double OffsetY) CaptureAnchor(
        IReadOnlyList<(long Id, MasonryItemRect Rect)> items,
        double scrollY)
    {
        foreach (var (id, rect) in items)
        {
            if (rect.Y + rect.Height <= scrollY) continue;
            return (id, scrollY - rect.Y);
        }

        return (null, 0);
    }

    public static double RestoreScrollY(
        IReadOnlyList<(long Id, MasonryItemRect Rect)> items,
        long? anchorId,
        double offsetY,
        double extentHeight,
        double viewportHeight)
    {
        if (anchorId is long id)
        {
            foreach (var (itemId, rect) in items)
            {
                if (itemId != id) continue;
                return Math.Clamp(rect.Y + offsetY, 0, Math.Max(0, extentHeight - viewportHeight));
            }
        }

        return 0;
    }
}

public readonly record struct MasonryItemRect(
    int Index,
    double X,
    double Y,
    double Width,
    double Height,
    int Column);
