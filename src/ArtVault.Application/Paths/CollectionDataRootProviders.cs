namespace ArtVault.Application.Paths;

using ArtVault.Domain;

/// <summary>
/// ArtVault collection data only (Classic + 16+ + 18+).
/// Layout: &lt;SelectedRoot&gt;\ArtVault Data\Profiles\{Classic|16|18} + Backups/Logs/Cache/WebView2
/// </summary>
public sealed class ArtVaultCollectionDataRootProvider : IAppDataRootProvider, IFlatProfileLayout
{
    public const string FolderName = "ArtVault Data";

    public ArtVaultCollectionDataRootProvider(string dataRoot)
    {
        DataRoot = Path.GetFullPath(dataRoot);
    }

    /// <summary>Absolute path to the "ArtVault Data" folder.</summary>
    public string DataRoot { get; }

    public string GetAppRoot(AppKind kind)
    {
        if (kind != AppKind.ArtVault)
            throw new InvalidOperationException("ArtVault data provider cannot serve other products.");
        return DataRoot;
    }

    public string GetProfileRoot(string profileId) => profileId switch
    {
        ProfileIds.Classic => Path.Combine(DataRoot, "Profiles", "Classic"),
        ProfileIds.Mode16 => Path.Combine(DataRoot, "Profiles", "16"),
        ProfileIds.Mode18 => Path.Combine(DataRoot, "Profiles", "18"),
        _ => throw new ArgumentOutOfRangeException(nameof(profileId), profileId, "Unknown profile.")
    };

    public string BackupsDir => Path.Combine(DataRoot, "Backups");
    public string LogsDir => Path.Combine(DataRoot, "Logs");
    public string CacheDir => Path.Combine(DataRoot, "Cache");
    public string WebView2Dir => Path.Combine(DataRoot, "WebView2");

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(GetProfileRoot(ProfileIds.Classic));
        Directory.CreateDirectory(GetProfileRoot(ProfileIds.Mode16));
        Directory.CreateDirectory(GetProfileRoot(ProfileIds.Mode18));
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(CacheDir);
        Directory.CreateDirectory(WebView2Dir);
    }

    public static string ResolveFromParent(string parentFolder)
    {
        var full = Path.GetFullPath(parentFolder.Trim());
        var name = Path.GetFileName(full.TrimEnd('\\', '/'));
        if (string.Equals(name, FolderName, StringComparison.OrdinalIgnoreCase))
            return full;
        return Path.Combine(full, FolderName);
    }
}

/// <summary>Legacy LocalAppData — ArtVault Classic/16/18 only.</summary>
public sealed class ArtVaultLegacyLocalProvider : IAppDataRootProvider, IFlatProfileLayout
{
    private readonly string _artVaultRoot =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Lightko", "ArtVault");

    public string GetAppRoot(AppKind kind)
    {
        if (kind != AppKind.ArtVault)
            throw new InvalidOperationException("ArtVault legacy provider cannot serve other products.");
        return _artVaultRoot;
    }

    public string GetProfileRoot(string profileId) => profileId switch
    {
        ProfileIds.Classic => Path.Combine(_artVaultRoot, "Profiles", "Classic"),
        ProfileIds.Mode16 => Path.Combine(_artVaultRoot, "Profiles", "16"),
        ProfileIds.Mode18 => Path.Combine(_artVaultRoot, "Profiles", "18"),
        _ => throw new InvalidOperationException("Only Classic/16+/18+ on ArtVault legacy provider.")
    };

    public static bool HasExistingProfiles()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Lightko", "ArtVault");
        return File.Exists(Path.Combine(root, "Profiles", "Classic", "database", "artvault.db"))
               || File.Exists(Path.Combine(root, "Profiles", "16", "database", "artvault.db"))
               || File.Exists(Path.Combine(root, "Profiles", "18", "database", "artvault.db"));
    }
}

/// <summary>Obsolete Stage 5.1 combined suite — kept for migration detection (Main only).</summary>
[Obsolete("Use ArtVaultCollectionDataRootProvider")]
public sealed class SuiteDataRootProvider : IAppDataRootProvider, IFlatProfileLayout
{
    public SuiteDataRootProvider(string dataRoot) => DataRoot = Path.GetFullPath(dataRoot);
    public string DataRoot { get; }
    public string GetAppRoot(AppKind kind) => Path.Combine(DataRoot, "Main");
    public string GetProfileRoot(string profileId) => profileId switch
    {
        ProfileIds.Classic => Path.Combine(DataRoot, "Main", "Profiles", "Classic"),
        ProfileIds.Mode16 => Path.Combine(DataRoot, "Main", "Profiles", "16"),
        ProfileIds.Mode18 => Path.Combine(DataRoot, "Main", "Profiles", "18"),
        _ => throw new ArgumentOutOfRangeException(nameof(profileId))
    };
    public void EnsureSuiteDirectories() { }
    public string GetWebView2UserDataFolder(AppKind kind) =>
        Path.Combine(GetAppRoot(kind), "WebView2");
}

[Obsolete("Use ArtVaultLegacyLocalProvider")]
public sealed class LegacyLocalAppDataRootProvider : IAppDataRootProvider
{
    public string GetAppRoot(AppKind kind) => new SystemAppDataRootProvider().GetAppRoot(kind);
    public static bool HasExistingProfiles() => ArtVaultLegacyLocalProvider.HasExistingProfiles();
    public static string ClassicProfileRoot =>
        Path.Combine(new SystemAppDataRootProvider().GetAppRoot(AppKind.ArtVault), "Profiles", "Classic");
    public static string Mode16ProfileRoot =>
        Path.Combine(new SystemAppDataRootProvider().GetAppRoot(AppKind.ArtVault), "Profiles", "16");
    public static string Mode18ProfileRoot =>
        Path.Combine(new SystemAppDataRootProvider().GetAppRoot(AppKind.ArtVault), "Profiles", "18");
}
