using ArtVault.Application.Paths;
using ArtVault.Domain;

namespace ArtVault.Application.Tests;

public class AppPathsTests
{
    [Fact]
    public void ArtVault_profiles_are_isolated()
    {
        var classic = AppPaths.GetProfileRoot(AppKind.ArtVault, CollectionProfile.Classic);
        var mode16 = AppPaths.GetProfileRoot(AppKind.ArtVault, CollectionProfile.Mode16);
        var mode18 = AppPaths.GetProfileRoot(AppKind.ArtVault, CollectionProfile.Mode18);
        Assert.NotEqual(classic, mode16);
        Assert.NotEqual(classic, mode18);
        Assert.NotEqual(mode16, mode18);
        Assert.Contains($"{Path.DirectorySeparatorChar}Classic", classic);
        Assert.EndsWith($"{Path.DirectorySeparatorChar}16", mode16);
        Assert.EndsWith($"{Path.DirectorySeparatorChar}18", mode18);
        Assert.Contains(Path.Combine("Lightko", "ArtVault"), classic);
    }

    [Fact]
    public void ProfileIds_are_stable()
    {
        Assert.Equal("artvault.classic", ProfileIds.Classic);
        Assert.Equal("artvault.16", ProfileIds.Mode16);
        Assert.Equal("artvault.18", ProfileIds.Mode18);
        Assert.Equal(ProfileIds.Classic, ProfileIds.From(AppKind.ArtVault, CollectionProfile.Classic));
        Assert.Equal(ProfileIds.Mode16, ProfileIds.From(AppKind.ArtVault, CollectionProfile.Mode16));
    }

    [Fact]
    public void Injectable_roots_do_not_touch_LocalAppData()
    {
        var temp = Path.Combine(Path.GetTempPath(), "av-roots-" + Guid.NewGuid().ToString("N"));
        var roots = new FixedAppDataRootProvider(Path.Combine(temp, "A"));
        var classic = ProfilePaths.For(roots, ProfileIds.Classic);
        Assert.StartsWith(temp, classic.ProfileRoot);
        Assert.DoesNotContain(Path.Combine("Lightko", "ArtVault"), classic.ProfileRoot.Replace(temp, ""));
    }
}
