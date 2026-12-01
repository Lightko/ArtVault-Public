namespace ArtVault.Application.Paths;

using ArtVault.Domain;

/// <summary>
/// Development-only flat layout under <c>artifacts/stage3-data/{Classic|16|18}</c>.
/// Never points at production LocalAppData.
/// </summary>
public sealed class Stage3AppDataRootProvider : IAppDataRootProvider, IFlatProfileLayout
{
    private readonly string _stage3Root;

    public Stage3AppDataRootProvider(string stage3Root)
    {
        _stage3Root = Path.GetFullPath(stage3Root);
    }

    public string Stage3Root => _stage3Root;

    public string GetAppRoot(AppKind kind) => kind switch
    {
        AppKind.ArtVault => _stage3Root,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public string GetProfileRoot(string profileId) => profileId switch
    {
        ProfileIds.Classic => Path.Combine(_stage3Root, "Classic"),
        ProfileIds.Mode16 => Path.Combine(_stage3Root, "16"),
        ProfileIds.Mode18 => Path.Combine(_stage3Root, "18"),
        _ => throw new ArgumentOutOfRangeException(nameof(profileId), profileId, "Unknown profile id.")
    };

    public static string DefaultRootNearNative()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "artifacts", "stage3-data");
            if (Directory.Exists(candidate) || string.Equals(dir.Name, "Native", StringComparison.OrdinalIgnoreCase))
                return candidate;
        }

        return Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "stage3-data");
    }
}

/// <summary>Optional flat profile roots (Stage 3 development snapshot).</summary>
public interface IFlatProfileLayout
{
    string GetProfileRoot(string profileId);
}
