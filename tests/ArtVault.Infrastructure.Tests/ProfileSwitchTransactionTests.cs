using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Profiles;

namespace ArtVault.Infrastructure.Tests;

public sealed class ProfileSwitchTransactionTests
{
    [Fact]
    public void CollectionProfile_numeric_values_preserve_compat_order()
    {
        // UI order is Classic / 16+ / 18+, but Mode18 keeps historical value 1.
        Assert.Equal(0, (int)CollectionProfile.Classic);
        Assert.Equal(1, (int)CollectionProfile.Mode18);
        Assert.Equal(2, (int)CollectionProfile.Mode16);

        Assert.Equal(ProfileIds.Classic, ProfileIds.From(AppKind.ArtVault, CollectionProfile.Classic));
        Assert.Equal(ProfileIds.Mode16, ProfileIds.From(AppKind.ArtVault, CollectionProfile.Mode16));
        Assert.Equal(ProfileIds.Mode18, ProfileIds.From(AppKind.ArtVault, CollectionProfile.Mode18));

        Assert.Equal(CollectionProfile.Mode16, ProfileIds.Parse(ProfileIds.Mode16).Profile);
        Assert.Equal(CollectionProfile.Mode18, ProfileIds.Parse(ProfileIds.Mode18).Profile);
    }

    [Fact]
    public void Hybrid_buttons_use_stable_string_ids_not_enum_ordinals()
    {
        var index = File.ReadAllText(FindWeb("index.html"));
        Assert.Contains("data-profile=\"artvault.classic\"", index, StringComparison.Ordinal);
        Assert.Contains("data-profile=\"artvault.16\"", index, StringComparison.Ordinal);
        Assert.Contains("data-profile=\"artvault.18\"", index, StringComparison.Ordinal);
        Assert.DoesNotContain("data-profile=\"1\"", index, StringComparison.Ordinal);
        Assert.DoesNotContain("data-profile=\"2\"", index, StringComparison.Ordinal);

        var js = File.ReadAllText(FindWeb("js/hybrid-profile.js"));
        Assert.Contains("requestSwitch('artvault.16')", js, StringComparison.Ordinal);
        Assert.Contains("requestSwitch('artvault.18')", js, StringComparison.Ordinal);
        Assert.DoesNotContain("parseInt", js, StringComparison.Ordinal);
    }

    [Fact]
    public void Stale_generation_guard_compares_switch_request_to_host_generation()
    {
        var src = File.ReadAllText(FindDesktop("HybridMainWindow.cs"));
        Assert.Contains("profile.switch.request", src, StringComparison.Ordinal);
        Assert.Contains("sourceGen != _host.Profile.Generation", src, StringComparison.Ordinal);
        Assert.Contains("BindGenerationProvider", src, StringComparison.Ordinal);
        Assert.Contains("sourceGen != _host.Profile.Generation", src, StringComparison.Ordinal);
        Assert.DoesNotContain("Startup.SetGeneration", src, StringComparison.Ordinal);
        // Must not drop switch solely because Startup lagged behind AttachProfile.
        Assert.Contains("Compare against the live host generation", src, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Prepare_does_not_change_current_until_activate()
    {
        var root = Path.Combine(Path.GetTempPath(), "ArtVaultPrep", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var provider = new ArtVaultCollectionDataRootProvider(root);
        provider.EnsureDirectories();
        var mgr = new ProfileManager(provider);
        try
        {
            await mgr.OpenAsync(ProfileIds.Classic);
            Assert.Equal(ProfileIds.Classic, mgr.Current!.ProfileId);

            var prepared = await mgr.PrepareAsync(ProfileIds.Mode18);
            Assert.Equal(ProfileIds.Mode18, prepared.ProfileId);
            Assert.Equal(ProfileIds.Classic, mgr.Current.ProfileId); // still Classic
            Assert.True(File.Exists(prepared.Paths.DatabasePath));

            await mgr.ActivateAsync(ProfileIds.Mode18);
            Assert.Equal(ProfileIds.Mode18, mgr.Current.ProfileId);
        }
        finally
        {
            await mgr.CloseAsync();
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public async Task Classic_16_18_sequence_keeps_isolation_and_stable_ids()
    {
        var root = Path.Combine(Path.GetTempPath(), "ArtVaultSeq", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var provider = new ArtVaultCollectionDataRootProvider(root);
        provider.EnsureDirectories();
        var mgr = new ProfileManager(provider);
        try
        {
            await mgr.OpenAsync(ProfileIds.Classic);
            await mgr.PrepareAsync(ProfileIds.Mode16);
            await mgr.ActivateAsync(ProfileIds.Mode16);
            Assert.Equal(ProfileIds.Mode16, mgr.Current!.ProfileId);

            await mgr.PrepareAsync(ProfileIds.Mode18);
            await mgr.ActivateAsync(ProfileIds.Mode18);
            Assert.Equal(ProfileIds.Mode18, mgr.Current.ProfileId);

            Assert.True(File.Exists(ProfilePaths.For(provider, ProfileIds.Classic).DatabasePath));
            Assert.True(File.Exists(ProfilePaths.For(provider, ProfileIds.Mode16).DatabasePath));
            Assert.True(File.Exists(ProfilePaths.For(provider, ProfileIds.Mode18).DatabasePath));
            Assert.NotEqual(
                ProfilePaths.For(provider, ProfileIds.Mode16).DatabasePath,
                ProfilePaths.For(provider, ProfileIds.Mode18).DatabasePath);

            await mgr.ActivateAsync(ProfileIds.Classic);
            Assert.Equal(ProfileIds.Classic, mgr.Current.ProfileId);
            Assert.Equal(3, mgr.PooledSessionCount);
        }
        finally
        {
            await mgr.CloseAsync();
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    private static string FindWeb(string relative)
    {
        var fromRepo = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.WebUi", "Classic", relative));
        if (File.Exists(fromRepo)) return fromRepo;
        throw new FileNotFoundException(relative);
    }

    private static string FindDesktop(string relative)
    {
        var fromRepo = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.Desktop", relative));
        if (File.Exists(fromRepo)) return fromRepo;
        throw new FileNotFoundException(relative);
    }
}
