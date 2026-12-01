namespace ArtVault.Desktop;

/// <summary>
/// Hybrid chrome sizing derived from the Classic WebUI topbar layout
/// (logo + nav + search + spoilers + hidden + Classic/16+/18+ + settings + Add + window controls).
/// Values are device-independent pixels (match CSS px at 100% Windows scaling).
/// </summary>
public static class DesktopChromeMetrics
{
    /// <summary>WPF resize border applied as WebView margin when the window is not maximized.</summary>
    public const double ResizeBorderDip = 6;

    /// <summary>
    /// Compact hybrid topbar budget (Back lives in the route bar, not the topbar):
    /// logo≈110, nav≈300, search≥100, spoilers=36, hidden=36, profiles≈144, settings=36,
    /// Add(compact)≈78, window controls≈126, gaps≈64, padding≈22 → ≈1052.
    /// + safety for 125%/150% glyph rounding and focus rings → 1180.
    /// </summary>
    public const double MinWindowWidthDip = 1180;

    /// <summary>
    /// Approximate WebView client width at window MinWidth when not maximized
    /// (outer MinWidth minus left+right resize border margins).
    /// Compact CSS breakpoint must match this, not the outer window width.
    /// </summary>
    public const double MinWebViewWidthDip = MinWindowWidthDip - (2 * ResizeBorderDip); // 1168

    /// <summary>CSS px breakpoint for body.topbar-compact / @media compact rules.</summary>
    public const double CompactTopbarBreakpointCssPx = MinWebViewWidthDip;

    /// <summary>
    /// Topbar (56) + breadcrumb (36) + usable gallery viewport (~500+) + chrome.
    /// </summary>
    public const double MinWindowHeightDip = 700;

    public const double DefaultWindowWidthDip = 1280;
    public const double DefaultWindowHeightDip = 800;
}
