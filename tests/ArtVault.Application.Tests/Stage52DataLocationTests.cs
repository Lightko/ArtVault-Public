using ArtVault.Application.Paths;
using ArtVault.Domain;

namespace ArtVault.Application.Tests;

[Collection("Data location environment")]
public class Stage52DataLocationTests : IDisposable
{
    private readonly string _root;

    public Stage52DataLocationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "av52-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        BootstrapStore.OverrideBootstrapRoot = Path.Combine(_root, "boot");
        DataPathValidator.AllowTempRootsForTests = true;
    }

    public void Dispose()
    {
        BootstrapStore.OverrideBootstrapRoot = null;
        DataPathValidator.AllowTempRootsForTests = false;
        try { Directory.Delete(_root, true); } catch { /* ignore */ }
    }

    [Fact]
    public void ArtVault_provider_rejects_unknown_profile()
    {
        var p = new ArtVaultCollectionDataRootProvider(Path.Combine(_root, "ArtVault Data"));
        p.EnsureDirectories();
        Assert.Throws<ArgumentOutOfRangeException>(() => p.GetProfileRoot("artvault.unknown"));
    }

    [Fact]
    public void Installer_hints_default_to_Programs()
    {
        var av = InstallerPathHints.DefaultInstallPath(AppKind.ArtVault);
        Assert.Contains(Path.Combine("Programs", "ArtVault"), av);
    }

    [Fact]
    public void LeaveHere_marks_first_run_complete_without_dataRoot()
    {
        var boot = BootstrapStore.LoadOrCreate(AppKind.ArtVault);
        boot.LayoutMode = DataLayoutMode.LegacyLocalAppData;
        boot.FirstRunPromptCompleted = true;
        boot.DataRoot = null;
        BootstrapStore.SaveAtomic(AppKind.ArtVault, boot);

        var res = DataLocationResolver.Resolve(AppKind.ArtVault, allowDebugStageFallback: false);
        Assert.False(res.NeedsFirstRunPrompt);
        Assert.Equal(DataLayoutMode.LegacyLocalAppData, res.Mode);
    }

    [Fact]
    public void Env_data_root_uses_profiles_layout_not_flat_stage()
    {
        var data = Path.Combine(_root, "env-collection");
        Assert.False(Directory.Exists(data));
        var prev = Environment.GetEnvironmentVariable("ARTVAULT_DATA_ROOT");
        try
        {
            Environment.SetEnvironmentVariable("ARTVAULT_DATA_ROOT", data);
            var resolution = DataLocationResolver.Resolve(AppKind.ArtVault);
            Assert.IsType<ArtVaultCollectionDataRootProvider>(resolution.Provider);
            var classic = ProfilePaths.For(resolution.Provider, ProfileIds.Classic).ProfileRoot;
            Assert.Contains(Path.Combine("Profiles", "Classic"), classic);
            Assert.True(Directory.Exists(Path.Combine(data, "Profiles", "Classic")));
            Assert.True(Directory.Exists(Path.Combine(data, "Profiles", "16")));
            Assert.True(Directory.Exists(Path.Combine(data, "Profiles", "18")));
        }
        finally
        {
            Environment.SetEnvironmentVariable("ARTVAULT_DATA_ROOT", prev);
        }
    }
}
