using System.Text.Json;
using ArtVault.Desktop;

namespace ArtVault.Infrastructure.Tests;

public sealed class GitHubUpdateCheckerTests
{
    [Theory]
    [InlineData("v1.10.0", "Available")]
    [InlineData("v1.2.0", "Current")]
    [InlineData("v1.1.9", "Current")]
    public void Compares_published_installer_versions_numerically(string tag, string state)
    {
        var result = GitHubUpdateChecker.Parse(Release(tag), new Version(1, 2, 0, 0));

        Assert.Equal(state, result.State.ToString());
        Assert.Equal(state == "Available"
            ? "https://github.com/Lightko/ArtVault-Public/releases/tag/v1.10.0"
            : null, result.UpdatePage);
    }

    [Theory]
    [InlineData("v1.3.0-preview", false, false, true, "uploaded")]
    [InlineData("v1.3.0", true, false, true, "uploaded")]
    [InlineData("v1.3.0", false, true, true, "uploaded")]
    [InlineData("v1.3.0", false, false, false, "uploaded")]
    [InlineData("v1.3.0", false, false, true, "new")]
    public void Ignores_unfinished_or_nonstandard_releases(
        string tag, bool draft, bool prerelease, bool hasInstaller, string assetState)
    {
        var result = GitHubUpdateChecker.Parse(Release(tag, draft, prerelease, hasInstaller, assetState),
            new Version(1, 2, 0, 0));

        Assert.Equal(GitHubUpdateChecker.Status.Unavailable, result.State);
        Assert.Null(result.UpdatePage);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("network error")]
    public void Invalid_responses_do_not_produce_update_links(string response) =>
        Assert.Equal(GitHubUpdateChecker.Status.Unavailable,
            GitHubUpdateChecker.Parse(response, new Version(1, 2, 0)).State);

    private static string Release(string tag, bool draft = false, bool prerelease = false,
        bool hasInstaller = true, string assetState = "uploaded") => JsonSerializer.Serialize(new
    {
        tag_name = tag,
        draft,
        prerelease,
        assets = new[]
        {
            new { name = hasInstaller ? $"ArtVault-Setup-{tag[1..]}.exe" : "README.txt", state = assetState }
        }
    });
}
