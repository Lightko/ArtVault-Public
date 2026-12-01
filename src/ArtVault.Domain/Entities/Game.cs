namespace ArtVault.Domain.Entities;

public sealed class Game
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public string Color { get; set; } = "var(--accent)";
    public int Sort { get; set; } = 999;
}
