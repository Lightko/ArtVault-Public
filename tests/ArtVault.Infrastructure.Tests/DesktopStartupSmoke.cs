using System.Diagnostics;
using System.Text;

namespace ArtVault.Infrastructure.Tests;

public sealed class DesktopStartupSmoke
{
    [Fact]
    [Trait("Category", "DesktopSmoke")]
    public async Task Desktop_reaches_ui_ready_and_passes_switch_matrix()
    {
        var desktopDll = FindDesktopDll();
        if (desktopDll is null)
            return; // A source-only test invocation has no built desktop application to exercise.

        var root = Path.Combine(Path.GetTempPath(), "ArtVaultDesktopSmoke", Guid.NewGuid().ToString("N"));
        var dataRoot = Path.Combine(root, "data");
        var configRoot = Path.Combine(root, "config");
        var webView2Root = Path.Combine(root, "webview2");
        var logRoot = Path.Combine(root, "logs");
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(configRoot);
        Directory.CreateDirectory(webView2Root);
        Directory.CreateDirectory(logRoot);

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet", "\"" + desktopDll + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(desktopDll)!,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        // Isolation via ArtVault-owned roots only — never LOCALAPPDATA / APPDATA / USERPROFILE / TEMP.
        process.StartInfo.Environment["ARTVAULT_DATA_ROOT"] = dataRoot;
        process.StartInfo.Environment["ARTVAULT_CONFIG_ROOT"] = configRoot;
        process.StartInfo.Environment["ARTVAULT_WEBVIEW2_ROOT"] = webView2Root;
        process.StartInfo.Environment["ARTVAULT_LOG_ROOT"] = logRoot;
        process.StartInfo.Environment["ARTVAULT_SMOKE_MATRIX"] = "1";
        process.StartInfo.Environment.Remove("ARTVAULT_BOOTSTRAP_ROOT");

        try
        {
            Assert.True(process.Start(), "Desktop process did not start.");
            var log = Path.Combine(logRoot, "ArtVault", "startup.log");
            var deadline = DateTime.UtcNow.AddSeconds(180);
            var sawUiReady = false;
            var sawMatrixPass = false;
            while (DateTime.UtcNow < deadline && !process.HasExited)
            {
                var text = TryReadShared(log);
                if (text is not null)
                {
                    if (text.Contains("startup-state UiReady", StringComparison.Ordinal))
                        sawUiReady = true;
                    if (text.Contains("PASS all transitions", StringComparison.Ordinal))
                    {
                        sawMatrixPass = true;
                        break;
                    }
                    if (text.Contains("smoke-matrix", StringComparison.Ordinal) &&
                        text.Contains("\tFAIL ", StringComparison.Ordinal))
                    {
                        Assert.Fail($"Smoke matrix failed.{Environment.NewLine}{Tail(text, 80)}");
                    }
                }
                await Task.Delay(250);
            }

            Assert.True(sawUiReady, "Desktop did not reach UiReady.");
            Assert.True(sawMatrixPass, "Desktop smoke matrix did not PASS within 180 seconds." +
                Environment.NewLine + Tail(TryReadShared(log) ?? "(startup.log missing)", 80));

            var finalLog = TryReadShared(log) ?? "";
            Assert.DoesNotContain("FAIL Navigate during warm switch", finalLog, StringComparison.Ordinal);
            Assert.Contains("artvault.16->artvault.18", finalLog, StringComparison.Ordinal);
            Assert.Contains("RenderedAck", finalLog, StringComparison.Ordinal);

            // Config + data stayed under smoke temp roots.
            Assert.True(Directory.Exists(Path.Combine(configRoot, "ArtVault")), "config root missing ArtVault/");
            Assert.True(
                Directory.Exists(Path.Combine(dataRoot, "Profiles")) ||
                Directory.Exists(Path.Combine(dataRoot, "Classic")) ||
                Directory.GetDirectories(dataRoot).Length > 0,
                "data root should contain profile layout");
            Assert.True(Directory.Exists(webView2Root), "webview2 root should exist");
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.CloseMainWindow();
                    if (!process.WaitForExit(3000))
                        process.Kill(entireProcessTree: true);
                }
            }
            catch { /* cleanup only */ }
            try { Directory.Delete(root, true); } catch { /* locked files may remain briefly */ }
        }
    }

    [Fact]
    public void Desktop_smoke_source_uses_artvault_roots_not_system_folders()
    {
        var src = File.ReadAllText(FindTestSource("DesktopStartupSmoke.cs"));
        Assert.Contains("ARTVAULT_DATA_ROOT", src, StringComparison.Ordinal);
        Assert.Contains("ARTVAULT_CONFIG_ROOT", src, StringComparison.Ordinal);
        Assert.Contains("ARTVAULT_WEBVIEW2_ROOT", src, StringComparison.Ordinal);
        Assert.Contains("ARTVAULT_LOG_ROOT", src, StringComparison.Ordinal);
        Assert.DoesNotContain("Environment[\"LOCALAPPDATA\"]", src, StringComparison.Ordinal);
        Assert.DoesNotContain("Environment[\"APPDATA\"]", src, StringComparison.Ordinal);
        Assert.DoesNotContain("Environment[\"USERPROFILE\"]", src, StringComparison.Ordinal);
        Assert.DoesNotContain("Environment[\"TEMP\"]", src, StringComparison.Ordinal);
        Assert.DoesNotContain("[\"LOCALAPPDATA\"]", src, StringComparison.Ordinal);
        Assert.DoesNotContain("[\"APPDATA\"]", src, StringComparison.Ordinal);
    }

    private static string? TryReadShared(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string Tail(string text, int lines)
    {
        var arr = text.Replace("\r\n", "\n").Split('\n');
        return string.Join(Environment.NewLine, arr.Skip(Math.Max(0, arr.Length - lines)));
    }

    private static string FindTestSource(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var p = Path.Combine(dir.FullName, "tests", "ArtVault.Infrastructure.Tests", fileName);
            if (File.Exists(p)) return p;
            dir = dir.Parent;
        }
        throw new FileNotFoundException(fileName);
    }

    private static string? FindDesktopDll()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var release = Path.Combine(dir.FullName, "src", "ArtVault.Desktop", "bin", "Release", "net10.0-windows", "ArtVault.dll");
            if (File.Exists(release)) return release;
            var debug = Path.Combine(dir.FullName, "src", "ArtVault.Desktop", "bin", "Debug", "net10.0-windows", "ArtVault.dll");
            if (File.Exists(debug)) return debug;
            dir = dir.Parent;
        }
        return null;
    }
}
