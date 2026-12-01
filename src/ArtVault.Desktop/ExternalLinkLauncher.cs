namespace ArtVault.Desktop;

using System.Diagnostics;
using System.Runtime.InteropServices;
using ArtVault.Application.Localization;
using ArtVault.Desktop.Storage;
using ArtVault.Domain;

/// <summary>
/// Opens http(s) via the OS shell HTTPS handler.
/// One successful Process.Start (even when it returns null) must never fall through to ShellExecuteW.
/// Never mutates process-wide environment variables.
/// </summary>
public static class ExternalLinkLauncher
{
    private static readonly object Gate = new();
    private static long _lastLaunchTick;
    private const int DebounceMs = 600;

    /// <summary>Test hook — when set, replaces Process.Start.</summary>
    public static Func<ProcessStartInfo, Process?>? StartOverride { get; set; }

    /// <summary>Test/diag: total Process.Start (or override) attempts.</summary>
    public static int LaunchAttempts { get; private set; }

    /// <summary>Test/diag: last branch — process-start | shell-execute | debounced | invalid.</summary>
    public static string? LastBranch { get; private set; }

    public static void ResetDiagnostics()
    {
        lock (Gate)
        {
            LaunchAttempts = 0;
            LastBranch = null;
            _lastLaunchTick = 0;
        }
    }

    public static bool TryOpen(string url, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(url))
        {
            LastBranch = "invalid";
            error = "empty-url";
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            LastBranch = "invalid";
            error = "unsupported-scheme";
            return false;
        }

        var target = uri.AbsoluteUri;
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (_lastLaunchTick != 0 && now - _lastLaunchTick < DebounceMs)
            {
                LastBranch = "debounced";
                StartupLog.Write(AppKind.ArtVault, "external-link", "debounced " + target);
                return true;
            }
            _lastLaunchTick = now;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = target,
                UseShellExecute = true,
                Verb = "open"
            };

            LaunchAttempts++;
            Process? started = StartOverride is not null
                ? StartOverride(psi)
                : Process.Start(psi);

            // Success: shell accepted the URL. Null Process is normal — do NOT fallback.
            LastBranch = "process-start";
            StartupLog.Write(AppKind.ArtVault, "external-link",
                $"branch=process-start processNull={started is null} url={target}");
            try { started?.Dispose(); } catch { /* ignore */ }
            return true;
        }
        catch (Exception ex)
        {
            StartupLog.Write(AppKind.ArtVault, "external-link", "Process.Start exception: " + ex);
            try
            {
                LaunchAttempts++;
                var rc = ShellExecuteW(IntPtr.Zero, "open", target, null, null, 1);
                if (rc.ToInt64() > 32)
                {
                    LastBranch = "shell-execute";
                    StartupLog.Write(AppKind.ArtVault, "external-link",
                        $"branch=shell-execute rc={rc.ToInt64()} url={target}");
                    return true;
                }
                error = "shell-execute-rc=" + rc.ToInt64();
                LastBranch = "failed";
            }
            catch (Exception shellEx)
            {
                error = shellEx.Message;
                LastBranch = "failed";
                StartupLog.Write(AppKind.ArtVault, "external-link", "ShellExecute failed: " + shellEx);
            }
            return false;
        }
    }

    public static bool TryOpenGitHub(out string? error) =>
        TryOpen(NativeUiStrings.DeveloperGitHubUrl, out error);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr ShellExecuteW(
        IntPtr hwnd,
        string? lpOperation,
        string lpFile,
        string? lpParameters,
        string? lpDirectory,
        int nShowCmd);
}
