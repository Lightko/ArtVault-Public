namespace ArtVault.Host;

using System.Net;
using ArtVault.Application.Abstractions;
using ArtVault.Infrastructure.Imaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>In-process loopback Kestrel host for hybrid frontend + Express-compatible API.</summary>
public sealed class InternalWebHost : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly CancellationTokenSource _cts = new();
    private int _disposed;

    private InternalWebHost(
        IHost host,
        Uri baseAddress,
        string sessionToken,
        string webRoot,
        ActiveProfileContext profile)
    {
        _host = host;
        BaseAddress = baseAddress;
        SessionToken = sessionToken;
        WebRoot = webRoot;
        Profile = profile;
    }

    public Uri BaseAddress { get; }
    public string SessionToken { get; }
    public string WebRoot { get; }
    public ActiveProfileContext Profile { get; }
    public string DiagnosticsDir => Profile.DiagnosticsDir;
    public string ApiLogPath => Path.Combine(DiagnosticsDir, "hybrid-api.log");
    public string ClientLogPath => Path.Combine(DiagnosticsDir, "hybrid-webview.log");
    public int Port => BaseAddress.Port;

    public static async Task<InternalWebHost> StartAsync(
        ActiveProfileContext profile,
        string webRoot,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(webRoot))
            throw new DirectoryNotFoundException($"Web UI root missing: {webRoot}");

        var sessionToken = Convert.ToHexString(Guid.NewGuid().ToByteArray());
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = webRoot,
            Args = Array.Empty<string>()
        });

        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, 0);
            options.AddServerHeader = false;
            // Default JSON/API body. Single-art upload uses FormOptions below (≤80 MB).
            // Full .artvault backup never goes through HTTP — desktop bridge only.
            options.Limits.MaxRequestBodySize = 100L * 1024 * 1024;
        });

        builder.Services.AddSingleton(profile);
        builder.Services.AddScoped<ActiveProfileSessionAdapter>();
        builder.Services.AddScoped<IProfileSession>(services => services.GetRequiredService<ActiveProfileSessionAdapter>());
        builder.Services.AddSingleton(_ => new PhysicalFileProvider(webRoot));
        builder.Services.AddSingleton(new HostSession(sessionToken));
        builder.Services.AddRouting();
        builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
        {
            o.MultipartBodyLengthLimit = ClassicMediaPipeline.MaxUploadBytes;
            o.ValueLengthLimit = int.MaxValue;
            o.MemoryBufferThreshold = 1024 * 1024;
        });

        var app = builder.Build();

        profile.Session.Paths.EnsureDirectories();
        HybridApiDiagnostics.UseRequestLogging(app, () => Path.Combine(profile.DiagnosticsDir, "hybrid-api.log"));

        app.Use(async (ctx, next) =>
        {
            var remote = ctx.Connection.RemoteIpAddress;
            if (remote is not null && !IPAddress.IsLoopback(remote) && !remote.Equals(IPAddress.IPv6Loopback))
            {
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsJsonAsync(new { error = "loopback only" });
                return;
            }

            var hostHeader = ctx.Request.Host.Host;
            if (!string.Equals(hostHeader, "127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(hostHeader, "localhost", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(hostHeader, "::1", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = "invalid host" });
                return;
            }

            await next();
        });

        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "";
            var isApi = path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
            if (isApi)
            {
                ctx.Response.OnStarting(() =>
                {
                    ctx.Response.Headers.CacheControl = "no-store";
                    return Task.CompletedTask;
                });
                var hostSession = ctx.RequestServices.GetRequiredService<HostSession>();
                if (!hostSession.IsAuthorized(ctx))
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await ctx.Response.WriteAsJsonAsync(new { error = "unauthorized" });
                    return;
                }

                // Media elements send their generation as a URL parameter, fetch calls use a header.
                var requestProfile = ctx.RequestServices.GetRequiredService<ActiveProfileSessionAdapter>();
                if ((ctx.Request.Headers.TryGetValue("X-ArtVault-Profile-Gen", out var genHdr) &&
                     (!long.TryParse(genHdr.ToString(), out var headerGen) || headerGen != requestProfile.Generation)) ||
                    (ctx.Request.Query.TryGetValue("pv", out var pv) &&
                     (!long.TryParse(pv.ToString(), out var urlGen) || urlGen != requestProfile.Generation)))
                {
                    ctx.Response.StatusCode = StatusCodes.Status409Conflict;
                    await ctx.Response.WriteAsJsonAsync(new { error = "profile generation mismatch" });
                    return;
                }
            }

            await next();
        });

        app.Use(async (ctx, next) =>
        {
            try
            {
                await next();
            }
            catch (Exception ex)
            {
                if (ctx.Response.HasStarted) throw;
                ctx.Response.Clear();
                ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message, type = ex.GetType().FullName });
            }
        });

        ClassicApiEndpoints.Map(app);

        var fileProvider = app.Services.GetRequiredService<PhysicalFileProvider>();
        app.UseDefaultFiles(new DefaultFilesOptions
        {
            FileProvider = fileProvider,
            RequestPath = ""
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = fileProvider,
            RequestPath = "",
            ServeUnknownFileTypes = false,
            OnPrepareResponse = ctx =>
            {
                var headers = ctx.Context.Response.Headers;
                // HTML/JS/CSS must not stick after hotfix deploys (WebView2 otherwise keeps
                // stale Classic UI for up to an hour and delete/migrate fixes look "unavailable").
                if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                    ctx.File.Name.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                    ctx.File.Name.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                    ctx.File.Name.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
                    headers.CacheControl = "no-cache, no-store, must-revalidate";
                else if (ctx.File.Name.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
                         ctx.File.Name.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase))
                    headers.CacheControl = "public, max-age=31536000, immutable";
            }
        });

        app.MapGet("/", async (HttpContext ctx, HostSession hostSession) =>
        {
            hostSession.WriteSessionCookie(ctx);
            var index = Path.Combine(webRoot, "index.html");
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-store";
            await ctx.Response.SendFileAsync(index, ctx.RequestAborted);
        });

        await app.StartAsync(ct).ConfigureAwait(false);

        var addresses = app.Urls;
        var url = addresses.FirstOrDefault() ?? throw new InvalidOperationException("Kestrel did not bind.");
        var uri = new Uri(url);
        if (!IPAddress.IsLoopback(IPAddress.Parse(uri.Host == "localhost" ? "127.0.0.1" : uri.Host)))
            throw new InvalidOperationException("Internal host must bind loopback only.");

        return new InternalWebHost(app, new Uri($"http://127.0.0.1:{uri.Port}/"), sessionToken, webRoot, profile);
    }

    /// <summary>Attach a new profile session after ProfileManager.SwitchAsync (generation bumps).</summary>
    public long AttachProfile(IProfileSession session) => Profile.Attach(session);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _cts.Cancel();
        try
        {
            await _host.StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch { /* ignore */ }

        if (_host is IAsyncDisposable ad)
            await ad.DisposeAsync().ConfigureAwait(false);
        else
            _host.Dispose();
        _cts.Dispose();
    }
}

public sealed class HostSession(string token)
{
    public const string CookieName = "ArtVault.Session";
    public const string HeaderName = "X-ArtVault-Session";

    public string Token { get; } = token;

    public bool IsAuthorized(HttpContext ctx)
    {
        if (ctx.Request.Headers.TryGetValue(HeaderName, out var header) &&
            string.Equals(header.ToString(), Token, StringComparison.Ordinal))
            return true;

        if (ctx.Request.Cookies.TryGetValue(CookieName, out var cookie) &&
            string.Equals(cookie, Token, StringComparison.Ordinal))
            return true;

        if (ctx.Request.Headers.TryGetValue("X-ArtVault-Token", out var legacy) &&
            string.Equals(legacy.ToString(), Token, StringComparison.Ordinal))
            return true;

        return false;
    }

    public void WriteSessionCookie(HttpContext ctx)
    {
        ctx.Response.Cookies.Append(CookieName, Token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = false,
            Path = "/",
            IsEssential = true
        });
    }
}
