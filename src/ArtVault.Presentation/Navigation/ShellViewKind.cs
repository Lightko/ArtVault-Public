namespace ArtVault.Presentation.Navigation;

public enum ShellViewKind
{
    Home,
    AllArts,
    Games,
    Game,
    Character,
    Folders,
    FolderArts,
    Tags,
    TagArts,
    Favorites
}

public sealed record NavigationFrame(
    ShellViewKind View,
    string? GameId = null,
    long? CharacterId = null,
    long? FolderId = null,
    string? TagFilter = null,
    string Search = "");
