namespace ArtVault.Infrastructure.Package;

/// <summary>ArtVault backup package (.artvault) — ZIP with metadata + binary originals (no base64).</summary>
public static class ArtVaultPackageFormat
{
    public const string FormatId = "artvault-package";
    public const int FormatVersion = 1;
    public const string FileExtension = ".artvault";
    public const string ManifestEntry = "manifest.json";
    public const string EntitiesEntry = "data/entities.json";
    public const string MediaPrefix = "media/originals/";

    public const int CopyBufferBytes = 128 * 1024;
    public const int MaxZipEntries = 50_000;
    public const long MaxUncompressedBytes = 64L * 1024 * 1024 * 1024; // 64 GB safety
    public const long MaxSingleEntryBytes = 512L * 1024 * 1024; // 512 MB per original
    public const double MaxCompressionRatio = 200.0; // zip-bomb heuristic

    /// <summary>Legacy artvault-full-v2 JSON over HTTP — hard cap (no 4GB body).</summary>
    public const long LegacyJsonHttpMaxBytes = 32L * 1024 * 1024;
}

public sealed class PackageManifest
{
    public string FormatId { get; set; } = ArtVaultPackageFormat.FormatId;
    public int FormatVersion { get; set; } = ArtVaultPackageFormat.FormatVersion;
    public string ProfileId { get; set; } = "";
    public int SchemaVersion { get; set; }
    public string CreatedAtUtc { get; set; } = "";
    public string AppKind { get; set; } = "artvault";
    public PackageCounts Counts { get; set; } = new();
    public List<PackageMediaEntry> Media { get; set; } = new();
    public bool IncludesThumbnails { get; set; }
    public bool IncludesCovers { get; set; }
}

public sealed class PackageCounts
{
    public int Arts { get; set; }
    public int Games { get; set; }
    public int Chars { get; set; }
    public int Cats { get; set; }
    public int Tags { get; set; }
    public int MediaFiles { get; set; }
    public long MediaBytes { get; set; }
}

public sealed class PackageMediaEntry
{
    public long ArtId { get; set; }
    public string Entry { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Bytes { get; set; }
    public string MediaExt { get; set; } = "webp";
    public string ContentType { get; set; } = "image/webp";
    public string? OriginalFileName { get; set; }
}

public sealed class PackageEntities
{
    public List<object> Games { get; set; } = new();
    public List<object> Chars { get; set; } = new();
    public List<object> Cats { get; set; } = new();
    public List<object> Tagmeta { get; set; } = new();
    public List<object> Tags { get; set; } = new();
    public List<PackageArtMeta> Arts { get; set; } = new();
}

public sealed class PackageArtMeta
{
    public long Id { get; set; }
    public string? Title { get; set; }
    public string? GameId { get; set; }
    public long? CharId { get; set; }
    public long[] Cats { get; set; } = Array.Empty<long>();
    public string[] Tags { get; set; } = Array.Empty<string>();
    public long AddedAt { get; set; }
    public bool Fav { get; set; }
    public double Aspect { get; set; } = 1.4;
    public string MediaExt { get; set; } = "webp";
    public string? MediaEntry { get; set; }
}

public sealed class PackageProgress
{
    public string Op { get; init; } = "";
    public string Phase { get; init; } = "";
    public int FilesDone { get; init; }
    public int FilesTotal { get; init; }
    public long BytesDone { get; init; }
    public long BytesTotal { get; init; }
}

public delegate void PackageProgressHandler(PackageProgress progress);
