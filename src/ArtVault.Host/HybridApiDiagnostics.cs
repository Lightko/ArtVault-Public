namespace ArtVault.Host;

using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

/// <summary>Loopback API request log (no image bodies / PII).</summary>
public static class HybridApiDiagnostics
{
    private const long MaxLogBytes = 5 * 1024 * 1024;
    private static readonly object LogGate = new();

    public static void UseRequestLogging(IApplicationBuilder app, Func<string> logFilePath)
    {
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "";
            if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }

            var id = Guid.NewGuid().ToString("N")[..12];
            ctx.Items["hybrid.reqId"] = id;
            var started = DateTimeOffset.UtcNow;
            var method = ctx.Request.Method;
            Exception? error = null;
            try
            {
                await next();
            }
            catch (Exception ex)
            {
                error = ex;
                throw;
            }
            finally
            {
                var status = ctx.Response.StatusCode;
                var line =
                    $"{started:O}\treq={id}\t{method}\t{path}\tstatus={status}\tms={(DateTimeOffset.UtcNow - started).TotalMilliseconds:F0}" +
                    (error is null ? "" : $"\tex={error.GetType().Name}:{Sanitize(error.Message)}");
                try { AppendLine(logFilePath(), line); }
                catch { /* ignore log IO */ }
            }
        });
    }

    public static void AppendClientDiag(string logFilePath, string kind, string message)
    {
        var line = $"{DateTimeOffset.UtcNow:O}\tclient\t{Sanitize(kind)}\t{Sanitize(message)}";
        AppendLine(logFilePath, line);
    }

    private static void AppendLine(string path, string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        lock (LogGate)
        {
            var file = new FileInfo(path);
            if (file.Exists && file.Length >= MaxLogBytes)
                File.Move(path, path + ".1", overwrite: true);
            File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
        }
    }

    private static string Sanitize(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var t = s.Replace('\r', ' ').Replace('\n', ' ');
        if (t.Length > 400) t = t[..400] + "…";
        if (t.Contains("base64,", StringComparison.OrdinalIgnoreCase))
            return "[redacted-base64]";
        return t;
    }
}
