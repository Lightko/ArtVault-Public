namespace ArtVault.Domain.Entities;

public sealed class TagMeta
{
    public required string Name { get; init; }
    public string? Color { get; set; }
    public bool IsHidden { get; set; }

    /// <summary>Stable system semantics (e.g. spoiler). Null for ordinary tags.</summary>
    public string? SystemKey { get; set; }

    public bool IsSystem => !string.IsNullOrWhiteSpace(SystemKey);
    public bool IsSpoiler => string.Equals(SystemKey, "spoiler", StringComparison.Ordinal);
}
