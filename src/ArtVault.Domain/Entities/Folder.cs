namespace ArtVault.Domain.Entities;

/// <summary>Maps to Classic table <c>cats</c> (folders).</summary>
public sealed class Folder
{
    public long Id { get; init; }
    public required string Name { get; set; }
}
