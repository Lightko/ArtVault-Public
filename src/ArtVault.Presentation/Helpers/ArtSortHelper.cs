namespace ArtVault.Presentation.Helpers;

using ArtVault.Domain.Query;

public static class ArtSortHelper
{
    public static ArtSort FromUi(string? sort) => sort switch
    {
        "date-asc" => ArtSort.AddedAtAsc,
        "title" => ArtSort.TitleAsc,
        "title-desc" => ArtSort.TitleDesc,
        "game" => ArtSort.GameThenTitle,
        _ => ArtSort.AddedAtDesc
    };

    public static string ToUi(ArtSort sort) => sort switch
    {
        ArtSort.AddedAtAsc => "date-asc",
        ArtSort.TitleAsc => "title",
        ArtSort.TitleDesc => "title-desc",
        ArtSort.GameThenTitle => "game",
        _ => "date"
    };
}
