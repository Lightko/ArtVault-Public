namespace ArtVault.Domain.Entities;

public sealed class Art
{
    public long Id { get; init; }
    public string? Title { get; set; }
    public string? GameId { get; set; }
    public long? CharacterId { get; set; }
    public IReadOnlyList<long> FolderIds { get; set; } = Array.Empty<long>();
    public IReadOnlyList<string> Tags { get; set; } = Array.Empty<string>();
    public long AddedAtUnixMs { get; set; }
    public long UpdatedAtUnixMs { get; set; }
    public long? DeletedAtUnixMs { get; set; }
    public bool PurgePending { get; set; }
    public bool IsFavorite { get; set; }
    public double Aspect { get; set; } = 1.4;
    public string MediaExt { get; set; } = "webp";
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string? ContentSha256 { get; set; }
    public string? OriginalRelativePath { get; set; }
    public bool IsAnimated => string.Equals(MediaExt, "gif", StringComparison.OrdinalIgnoreCase);
}
