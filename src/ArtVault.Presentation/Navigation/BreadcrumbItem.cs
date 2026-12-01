namespace ArtVault.Presentation.Navigation;

public sealed class BreadcrumbItem
{
    public required string Label { get; init; }
    public bool IsCurrent { get; init; }
    public NavigationFrame? NavigateTo { get; init; }
}
