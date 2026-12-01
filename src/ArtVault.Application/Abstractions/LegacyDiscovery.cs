namespace ArtVault.Application.Abstractions;

using ArtVault.Application.Paths;
using ArtVault.Domain;

/// <summary>Read-only discovery of legacy Node/Express and prior native ArtVault data folders.</summary>
public interface ILegacyDiscoveryService
{
    Task<IReadOnlyList<LegacyVaultReport>> DiscoverAsync(IEnumerable<string> candidateRoots, CancellationToken ct = default);
}

/// <summary>Expanded scout: quick search, manual pick, optional full-disk scan.</summary>
public interface ILegacyStorageScout
{
    Task<IReadOnlyList<LegacyVaultReport>> QuickSearchAsync(LegacyScoutOptions options, CancellationToken ct = default);

    Task<LegacyVaultReport?> ProbeFolderAsync(string folderPath, LegacyScoutOptions options, CancellationToken ct = default);

    Task<LegacyVaultReport?> ProbeDatabaseFileAsync(string databasePath, LegacyScoutOptions options, CancellationToken ct = default);

    Task<IReadOnlyList<LegacyVaultReport>> FullDiskScanAsync(
        LegacyDiskScanOptions scanOptions,
        IProgress<LegacyScanProgress>? progress,
        CancellationToken ct = default);
}

public sealed class LegacyScoutOptions
{
    /// <summary>Active native database paths that must be excluded from import candidates.</summary>
    public IReadOnlyList<string> ActiveDatabasePaths { get; init; } = Array.Empty<string>();

    /// <summary>Active collection / profile roots to skip during scans.</summary>
    public IReadOnlyList<string> ActiveDataRoots { get; init; } = Array.Empty<string>();

    /// <summary>Optional extra seed roots (tests / app-settings relocated paths).</summary>
    public IReadOnlyList<string> ExtraCandidateRoots { get; init; } = Array.Empty<string>();

    public string? BootstrapDataRoot { get; init; }
    public string? BootstrapLastKnownValidRoot { get; init; }
    public string? InstallPath { get; init; }
    public string LocalAppData { get; init; } =
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>When false, skip shallow fixed-drive name scan (tests / constrained environments).</summary>
    public bool EnableLimitedDriveScan { get; init; } = true;
}

public sealed class LegacyDiskScanOptions
{
    public required LegacyScoutOptions Scout { get; init; }
    public required IReadOnlyList<string> DriveRoots { get; init; }
    public bool IncludeNetwork { get; init; }
    public bool IncludeRemovable { get; init; }
    public int MaxDepth { get; init; } = 8;
}

public sealed class LegacyScanProgress
{
    public string? CurrentPath { get; init; }
    public int CandidatesFound { get; init; }
    public int DirectoriesVisited { get; init; }
}

public static class LegacyLayoutTypes
{
    public const string ExpressLegacy = "express-legacy";
    public const string NativeProfile = "native-profile";
    public const string NativeCollection = "native-collection";
    public const string UnsupportedLegacy = "unsupported-legacy";
    public const string Unknown = "unknown";
}

public static class LegacySchemaCompatibility
{
    public const string Ok = "ok";
    public const string Incompatible = "incompatible";
    public const string Corrupted = "corrupted";
    public const string Missing = "missing";
    public const string Active = "active";
    public const string Unsupported = "unsupported";
    public const string Unknown = "unknown";
}

public sealed class LegacyVaultReport
{
    public required string RootPath { get; init; }
    public required string DetectedProfileId { get; init; }
    public required string DatabasePath { get; init; }
    public bool DatabaseExists { get; init; }
    public bool WalExists { get; init; }
    public bool ShmExists { get; init; }
    public int? ApproximateSchemaHint { get; set; }
    public int? ArtCount { get; set; }
    public int? GameCount { get; set; }
    public int? CharacterCount { get; set; }
    public int MediaFileCount { get; init; }
    public string? Notes { get; set; }
    public bool IsReadOnlyProbe { get; init; } = true;
    /// <summary>True when the folder looks like an unsupported companion / non-ArtVault layout.</summary>
    public bool IsUnsupportedLegacyLayout { get; init; }

    public string LayoutType { get; init; } = LegacyLayoutTypes.Unknown;
    public DateTimeOffset? LastModifiedUtc { get; set; }
    public string Integrity { get; set; } = "";
    public long DatabaseBytes { get; set; }
    public long MediaBytes { get; set; }
    public string SchemaCompatibility { get; set; } = LegacySchemaCompatibility.Unknown;
    public bool IsActiveDatabase { get; set; }
    public string SuggestedDestinationProfileId { get; set; } = ProfileIds.Classic;
    public IReadOnlyList<string> ProfilesFound { get; init; } = Array.Empty<string>();
}

/// <summary>Copy-only migration from a validated legacy candidate into Classic / 16+ / 18+.</summary>
public interface ILegacyCopyMigrator
{
    Task<LegacyCopyMigrationResult> CopyMigrateAsync(LegacyCopyMigrationRequest request, CancellationToken ct = default);
}

public sealed class LegacyCopyMigrationRequest
{
    public required string SourceRoot { get; init; }
    public required string SourceDatabasePath { get; init; }
    public required string DestinationProfileId { get; init; }
    public required IAppDataRootProvider DestinationRoots { get; init; }
    public string JournalDirectory { get; init; } = "";
    public IProgress<string>? Progress { get; init; }
}

public sealed class LegacyCopyMigrationResult
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string? JournalPath { get; set; }
    public bool SourcePreserved { get; set; } = true;
    public bool SourceFingerprintUnchanged { get; set; }
    public bool UsedMerge { get; set; }
    public int Imported { get; set; }
    public int Skipped { get; set; }
    public int Conflicts { get; set; }
    public int Errors { get; set; }
    public List<string> Log { get; } = new();
}
