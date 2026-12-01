namespace ArtVault.Domain.Query;

public sealed class LibraryCounts
{
    public int Arts { get; init; }
    public int Characters { get; init; }
    public int Games { get; init; }
    public int Favorites { get; init; }
    public int Folders { get; init; }
    public int Tags { get; init; }
}
