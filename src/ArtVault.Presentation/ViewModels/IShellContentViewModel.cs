namespace ArtVault.Presentation.ViewModels;

public interface IShellContentViewModel
{
    Task LoadAsync(CancellationToken ct = default);
    Task ApplySearchAsync(string search, CancellationToken ct = default);
}
