using ArtVault.Domain;

namespace ArtVault.Domain.Tests;

public class CharacterTests
{
    [Theory]
    [InlineData("Совместные", true)]
    [InlineData("совместные", true)]
    [InlineData("  Совместные  ", true)]
    [InlineData("Other", false)]
    [InlineData(null, false)]
    public void IsDefaultJoint_matches_classic_rule(string? name, bool expected)
    {
        Assert.Equal(expected, ArtVault.Domain.Entities.Character.IsDefaultJoint(name));
    }

    [Fact]
    public void ProfileIds_roundtrip()
    {
        var (kind16, profile16) = ProfileIds.Parse(ProfileIds.Mode16);
        Assert.Equal(AppKind.ArtVault, kind16);
        Assert.Equal(CollectionProfile.Mode16, profile16);
        var (kind, profile) = ProfileIds.Parse(ProfileIds.Mode18);
        Assert.Equal(AppKind.ArtVault, kind);
        Assert.Equal(CollectionProfile.Mode18, profile);
        Assert.Equal(3, ProfileIds.ArtVaultProfiles.Count);
    }
}
