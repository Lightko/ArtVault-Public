namespace ArtVault.Desktop;

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

/// <summary>
/// Makes WindowStyle.None maximize to the monitor work area (taskbar-aware, PerMonitorV2)
/// and enforces WPF MinWidth/MinHeight via WM_GETMINMAXINFO.ptMinTrackSize.
/// </summary>
internal static class BorderlessWindowInterop
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 2;

    public static void Hook(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            var source = HwndSource.FromHwnd(hwnd);
            source?.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg == WmGetMinMaxInfo)
                {
                    ApplyMinMaxInfo(window, hwnd, lParam);
                    handled = true;
                }

                return IntPtr.Zero;
            });
        };
    }

    private static void ApplyMinMaxInfo(Window window, IntPtr hwnd, IntPtr lParam)
    {
        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero)
        {
            var monitorInfo = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref monitorInfo))
            {
                var work = monitorInfo.rcWork;
                var monitorRect = monitorInfo.rcMonitor;
                mmi.ptMaxPosition.X = Math.Abs(work.Left - monitorRect.Left);
                mmi.ptMaxPosition.Y = Math.Abs(work.Top - monitorRect.Top);
                mmi.ptMaxSize.X = Math.Abs(work.Right - work.Left);
                mmi.ptMaxSize.Y = Math.Abs(work.Bottom - work.Top);
            }
        }

        // Without ptMinTrackSize, handling WM_GETMINMAXINFO with handled=true
        // bypasses WPF MinWidth/MinHeight and the window can shrink to a thin strip.
        var dpi = VisualTreeHelper.GetDpi(window);
        var minW = double.IsNaN(window.MinWidth) || window.MinWidth <= 0
            ? DesktopChromeMetrics.MinWindowWidthDip
            : window.MinWidth;
        var minH = double.IsNaN(window.MinHeight) || window.MinHeight <= 0
            ? DesktopChromeMetrics.MinWindowHeightDip
            : window.MinHeight;
        mmi.ptMinTrackSize.X = Math.Max(1, (int)Math.Ceiling(minW * dpi.DpiScaleX));
        mmi.ptMinTrackSize.Y = Math.Max(1, (int)Math.Ceiling(minH * dpi.DpiScaleY));

        Marshal.StructureToPtr(mmi, lParam, true);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point ptReserved;
        public Point ptMaxSize;
        public Point ptMaxPosition;
        public Point ptMinTrackSize;
        public Point ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public int dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
