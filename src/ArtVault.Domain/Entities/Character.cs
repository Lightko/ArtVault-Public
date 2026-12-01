namespace ArtVault.Domain.Entities;

public sealed class Character
{
    public long Id { get; init; }
    public string? GameId { get; set; }
    public required string Name { get; set; }
    public long? CoverArtId { get; set; }
    public int Sort { get; set; } = 999;

    public const string DefaultJointName = "Совместные";
    public const int DefaultJointSort = 99999;

    public static bool IsDefaultJoint(string? name) =>
        string.Equals((name ?? string.Empty).Trim(), DefaultJointName, StringComparison.OrdinalIgnoreCase);
}
