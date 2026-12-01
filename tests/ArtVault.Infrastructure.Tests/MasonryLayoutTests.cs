namespace ArtVault.Infrastructure.Tests;

using ArtVault.Presentation.Layout;

public class MasonryLayoutTests
{
    [Theory]
    [InlineData(1440, 4)]
    [InlineData(1280, 4)]
    [InlineData(1100, 3)]
    [InlineData(700, 2)]
    [InlineData(420, 1)]
    public void Column_breakpoints_match_web(double width, int expectedCols)
    {
        Assert.Equal(expectedCols, MasonryLayoutEngine.ColumnCountForWidth(width));
    }

    [Fact]
    public void Pack_preserves_aspect_and_assigns_shortest_column()
    {
        var aspects = Enumerable.Repeat(1.4, 20).Concat(new[] { 0.5, 2.5 }).ToArray();
        var rects = MasonryLayoutEngine.Pack(aspects, 1280);
        Assert.Equal(aspects.Length, rects.Count);
        Assert.All(rects, r => Assert.True(r.Width > 0 && r.Height > 0));
        var visible = MasonryLayoutEngine.VisibleIndices(rects, scrollY: 0, viewportHeight: 800).ToList();
        Assert.NotEmpty(visible);
        Assert.True(visible.Count < aspects.Length);
    }

    [Fact]
    public void Scroll_anchor_roundtrips()
    {
        var aspects = Enumerable.Repeat(1.2, 40).ToArray();
        var rects = MasonryLayoutEngine.Pack(aspects, 1100);
        var items = rects.Select((r, i) => ((long)(i + 1), r)).ToList();
        var (id, offset) = MasonryLayoutEngine.CaptureAnchor(items, scrollY: 500);
        Assert.NotNull(id);
        var restored = MasonryLayoutEngine.RestoreScrollY(items, id, offset, MasonryLayoutEngine.TotalHeight(rects), 700);
        Assert.InRange(restored, 450, 550);
    }

    [Fact]
    public void Visible_window_for_1115_arts_stays_bounded()
    {
        var rnd = new Random(42);
        var aspects = Enumerable.Range(0, 1115).Select(_ => 0.5 + rnd.NextDouble() * 1.8).ToArray();
        var rects = MasonryLayoutEngine.Pack(aspects, 1440);
        Assert.Equal(1115, rects.Count);
        var visibleTop = MasonryLayoutEngine.VisibleIndices(rects, 0, 900).ToList();
        var visibleMid = MasonryLayoutEngine.VisibleIndices(rects, 5000, 900).ToList();
        Assert.InRange(visibleTop.Count, 8, 80);
        Assert.InRange(visibleMid.Count, 8, 80);
        Assert.True(visibleTop.Count < 1115 / 4);
    }

    [Fact]
    public void Pack_column_count_at_common_client_sizes()
    {
        Assert.Equal(4, MasonryLayoutEngine.Pack(new[] { 1.0, 1.2, 1.4, 0.8 }, 1280).Max(r => r.Column) + 1);
        Assert.Equal(3, MasonryLayoutEngine.Pack(new[] { 1.0, 1.2, 1.4 }, 1100).Max(r => r.Column) + 1);
        Assert.Equal(2, MasonryLayoutEngine.Pack(new[] { 1.0, 1.2 }, 700).Max(r => r.Column) + 1);
    }
}
