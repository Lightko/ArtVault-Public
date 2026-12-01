namespace ArtVault.Application.Paths;

using ArtVault.Domain;

/// <summary>
/// Smoke/manual isolation via ArtVault-owned env vars — never LOCALAPPDATA/APPDATA/USERPROFILE/TEMP.
/// Production leaves these unset and uses standard LocalAppData / collection roots.
/// </summary>
public static class ArtVaultIsolationRoots
{
    public const string DataRootEnv = "ARTVAULT_DATA_ROOT";
    public const string ConfigRootEnv = "ARTVAULT_CONFIG_ROOT";
    public const string BootstrapRootEnv = "ARTVAULT_BOOTSTRAP_ROOT"; // alias for ConfigRoot
    public const string WebView2RootEnv = "ARTVAULT_WEBVIEW2_ROOT";
    public const string LogRootEnv = "ARTVAULT_LOG_ROOT";
    public const string Stage3RootEnv = "ARTVAULT_STAGE3_ROOT"; // legacy data alias

    public static string? TryGetDataRoot() =>
        FirstNonEmpty(DataRootEnv) is { } root
            ? Path.GetFullPath(root)
            : ExistingDir(Stage3RootEnv);

    public static string? TryGetConfigRoot() =>
        FirstNonEmpty(ConfigRootEnv, BootstrapRootEnv) is { } raw
            ? Path.GetFullPath(raw)
            : null;

    public static string? TryGetWebView2Root() =>
        FirstNonEmpty(WebView2RootEnv) is { } raw
            ? Path.GetFullPath(raw)
            : null;

    public static string? TryGetLogRoot() =>
        FirstNonEmpty(LogRootEnv) is { } raw
            ? Path.GetFullPath(raw)
            : null;

    /// <summary>Config directory for one app under an isolation config root.</summary>
    public static string ConfigDirectory(AppKind kind, string configRoot) =>
        Path.Combine(configRoot, AppFolderName(kind));

    /// <summary>Logs directory: ARTVAULT_LOG_ROOT\{App} or {config}\{App}\logs.</summary>
    public static string LogsDirectory(AppKind kind)
    {
        var logRoot = TryGetLogRoot();
        if (logRoot is not null)
            return Path.Combine(logRoot, AppFolderName(kind));
        return Path.Combine(BootstrapStore.GetDirectory(kind), "logs");
    }

    public static string AppFolderName(AppKind kind)
    {
        _ = kind;
        return "ArtVault";
    }

    private static string? ExistingDir(string name)
    {
        var raw = FirstNonEmpty(name);
        return raw is not null && Directory.Exists(raw) ? Path.GetFullPath(raw) : null;
    }

    private static string? FirstNonEmpty(params string[] names)
    {
        foreach (var name in names)
        {
            var v = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(v))
                return v.Trim();
        }
        return null;
    }
}
