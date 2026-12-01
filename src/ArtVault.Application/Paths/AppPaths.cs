namespace ArtVault.Application.Paths;

using ArtVault.Domain;

/// <summary>
/// Resolves isolated profile roots. Roots are injectable for tests via <see cref="IAppDataRootProvider"/>.
/// </summary>
public interface IAppDataRootProvider
{
    string GetAppRoot(AppKind kind);
}

public sealed class SystemAppDataRootProvider : IAppDataRootProvider
{
    public string GetAppRoot(AppKind kind) => kind switch
    {
        AppKind.ArtVault => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Lightko", "ArtVault"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

public sealed class FixedAppDataRootProvider : IAppDataRootProvider
{
    private readonly string _artVaultRoot;

    public FixedAppDataRootProvider(string artVaultRoot)
    {
        _artVaultRoot = artVaultRoot;
    }

    public string GetAppRoot(AppKind kind) => kind switch
    {
        AppKind.ArtVault => _artVaultRoot,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

public sealed class ProfilePaths
{
    public ProfilePaths(string profileId, string profileRoot)
    {
        ProfileId = profileId;
        ProfileRoot = Path.GetFullPath(profileRoot);
    }

    public string ProfileId { get; }
    public string ProfileRoot { get; }
    public string DatabaseDir => Path.Combine(ProfileRoot, "database");
    public string DatabasePath => Path.Combine(DatabaseDir, "artvault.db");
    public string MediaRoot => Path.Combine(ProfileRoot, "media");
    public string OriginalsDir => Path.Combine(MediaRoot, "originals");
    public string ThumbnailsDir => Path.Combine(MediaRoot, "thumbnails");
    public string CoversDir => Path.Combine(MediaRoot, "covers");
    public string CacheDir => Path.Combine(ProfileRoot, "cache");
    public string BackupsDir => Path.Combine(ProfileRoot, "backups");
    public string LogsDir => Path.Combine(ProfileRoot, "logs");
    public string SettingsPath => Path.Combine(ProfileRoot, "settings.json");
    public string UiStatePath => Path.Combine(ProfileRoot, "ui-state.json");
    public string ProfileMetaPath => Path.Combine(ProfileRoot, "profile.json");

    public static ProfilePaths For(IAppDataRootProvider roots, string profileId)
    {
        if (roots is IFlatProfileLayout flat)
            return new ProfilePaths(profileId, flat.GetProfileRoot(profileId));

        var (kind, profile) = ProfileIds.Parse(profileId);
        var appRoot = roots.GetAppRoot(kind);
        var root = Path.Combine(appRoot, "Profiles", profile switch
        {
            CollectionProfile.Mode16 => "16",
            CollectionProfile.Mode18 => "18",
            _ => "Classic"
        });
        return new ProfilePaths(profileId, root);
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(ProfileRoot);
        Directory.CreateDirectory(DatabaseDir);
        Directory.CreateDirectory(OriginalsDir);
        Directory.CreateDirectory(ThumbnailsDir);
        Directory.CreateDirectory(CoversDir);
        Directory.CreateDirectory(CacheDir);
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(LogsDir);
    }

    public string ResolveUnderProfile(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("Path is empty.", nameof(relativePath));
        if (Path.IsPathRooted(relativePath))
            throw new InvalidOperationException("Absolute paths are not allowed inside a profile.");

        var combined = Path.GetFullPath(Path.Combine(ProfileRoot, relativePath));
        var root = ProfileRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(combined, ProfileRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Path traversal outside ProfileRoot is not allowed.");
        }

        return combined;
    }
}

/// <summary>Legacy helper kept for Phase 1 tests; prefer <see cref="ProfilePaths"/>.</summary>
public static class AppPaths
{
    public static string GetLocalAppDataRoot(AppKind kind) =>
        new SystemAppDataRootProvider().GetAppRoot(kind);

    public static string GetProfileRoot(AppKind kind, CollectionProfile? profile)
    {
        var id = ProfileIds.From(kind, profile);
        return ProfilePaths.For(new SystemAppDataRootProvider(), id).ProfileRoot;
    }

    public static string GetDatabasePath(string profileRoot) =>
        Path.Combine(profileRoot, "database", "artvault.db");

    public static string GetFullMediaDir(string profileRoot) =>
        Path.Combine(profileRoot, "media", "originals");

    public static string GetThumbMediaDir(string profileRoot) =>
        Path.Combine(profileRoot, "media", "thumbnails");

    public static string GetCoverMediaDir(string profileRoot) =>
        Path.Combine(profileRoot, "media", "covers");

    public static string GetCacheDir(string profileRoot) => Path.Combine(profileRoot, "cache");
    public static string GetSettingsPath(string profileRoot) => Path.Combine(profileRoot, "settings.json");
    public static string GetUiStatePath(string profileRoot) => Path.Combine(profileRoot, "ui-state.json");
    public static string GetBackupsDir(string profileRoot) => Path.Combine(profileRoot, "backups");
    public static string GetLogsDir(AppKind kind) => Path.Combine(GetLocalAppDataRoot(kind), "logs");

    public static void EnsureProfileLayout(string profileRoot)
    {
        new ProfilePaths("temp", profileRoot).EnsureDirectories();
    }
}
