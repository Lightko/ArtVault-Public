namespace ArtVault.Application.Paths;

using ArtVault.Domain;

/// <summary>Disk / path summary for Storage settings UI.</summary>
public static class DataLocationInfo
{
    public sealed class ProfilePathInfo
    {
        public required string ProfileId { get; init; }
        public required string Label { get; init; }
        public required string ProfileRoot { get; init; }
        public required string DatabasePath { get; init; }
        public required string MediaRoot { get; init; }
    }

    public sealed class Snapshot
    {
        public string DisplayPath { get; init; } = "";
        public DataLayoutMode Mode { get; init; }
        public long ProfileBytes { get; init; }
        public long FreeBytes { get; init; }
        public long TotalBytes { get; init; }
        public string DriveType { get; init; } = "";
        public string FileSystem { get; init; } = "";
        public string? BackupHintPath { get; init; }
        public IReadOnlyList<ProfilePathInfo> ProfilePaths { get; init; } = Array.Empty<ProfilePathInfo>();
    }

    public static Snapshot Capture(IAppDataRootProvider provider, DataLayoutMode mode, string? dataRoot)
    {
        long bytes = 0;
        string? backup = null;
        string path;
        var profilePaths = new List<ProfilePathInfo>();

        if (provider is ArtVaultCollectionDataRootProvider av)
        {
            path = dataRoot ?? av.DataRoot;
            foreach (var id in ProfileIds.ArtVaultProfiles)
            {
                var pp = ProfilePaths.For(provider, id);
                bytes += SizeSafe(pp.ProfileRoot);
                profilePaths.Add(ToInfo(id, pp));
            }
            backup = av.BackupsDir;
        }
        else if (provider is ArtVaultLegacyLocalProvider leg)
        {
            path = ProfilePaths.For(leg, ProfileIds.Classic).ProfileRoot;
            foreach (var id in ProfileIds.ArtVaultProfiles)
            {
                var pp = ProfilePaths.For(leg, id);
                bytes += SizeSafe(pp.ProfileRoot);
                profilePaths.Add(ToInfo(id, pp));
            }
            backup = Path.Combine(leg.GetAppRoot(AppKind.ArtVault), "Backups");
        }
        else
        {
            path = dataRoot ?? provider.GetAppRoot(AppKind.ArtVault);
            try
            {
                foreach (var id in ProfileIds.ArtVaultProfiles)
                {
                    var pp = ProfilePaths.For(provider, id);
                    bytes += SizeSafe(pp.ProfileRoot);
                    profilePaths.Add(ToInfo(id, pp));
                }
            }
            catch { /* ignore */ }
            backup = Path.Combine(path, "Backups");
        }

        long free = 0, total = 0;
        var dtype = "";
        var fs = "";
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
            if (drive.IsReady)
            {
                free = drive.AvailableFreeSpace;
                total = drive.TotalSize;
                dtype = drive.DriveType.ToString();
                fs = drive.DriveFormat;
            }
        }
        catch { /* ignore */ }

        return new Snapshot
        {
            DisplayPath = path,
            Mode = mode,
            ProfileBytes = bytes,
            FreeBytes = free,
            TotalBytes = total,
            DriveType = dtype,
            FileSystem = fs,
            BackupHintPath = backup,
            ProfilePaths = profilePaths
        };
    }

    private static ProfilePathInfo ToInfo(string id, ProfilePaths pp) => new()
    {
        ProfileId = id,
        Label = Domain.ProfileIds.DisplayName(id),
        ProfileRoot = pp.ProfileRoot,
        DatabasePath = pp.DatabasePath,
        MediaRoot = pp.MediaRoot
    };

    private static long SizeSafe(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        try
        {
            return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }
        catch { return 0; }
    }
}
