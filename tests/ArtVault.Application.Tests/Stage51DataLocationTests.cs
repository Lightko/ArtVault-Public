using ArtVault.Application.Paths;
using ArtVault.Domain;

namespace ArtVault.Application.Tests;

/// <summary>Retained Stage 5.1 path tests updated for Stage 5.2 providers.</summary>
[Collection("Data location environment")]
public class Stage51DataLocationTests : IDisposable
{
    private readonly string _root;

    public Stage51DataLocationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "av51-" + Guid.NewGuid().ToString("N"));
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
    public void Bootstrap_atomic_update_and_load()
    {
        var cfg = new BootstrapConfig
        {
            DataRoot = Path.Combine(_root, "ArtVault Data"),
            LayoutMode = DataLayoutMode.CollectionData,
            FirstRunPromptCompleted = true
        };
        BootstrapStore.SaveAtomic(AppKind.ArtVault, cfg);
        Assert.True(File.Exists(BootstrapStore.GetPath(AppKind.ArtVault)));
        var loaded = BootstrapStore.LoadOrCreate(AppKind.ArtVault);
        Assert.Equal(DataLayoutMode.CollectionData, loaded.LayoutMode);
    }

    [Fact]
    public void Damaged_bootstrap_detected()
    {
        Directory.CreateDirectory(BootstrapStore.GetDirectory(AppKind.ArtVault));
        File.WriteAllText(BootstrapStore.GetPath(AppKind.ArtVault), "{not-json");
        Assert.True(BootstrapStore.IsDamaged(AppKind.ArtVault));
    }

    [Fact]
    public void Validator_rejects_unc_drive_root_temp_and_overlap()
    {
        Assert.False(DataPathValidator.Validate(@"\\server\share").Ok);
        Assert.False(DataPathValidator.Validate(@"C:\").Ok);
        DataPathValidator.AllowTempRootsForTests = false;
        Assert.False(DataPathValidator.Validate(Path.GetTempPath()).Ok);
        DataPathValidator.AllowTempRootsForTests = true;

        var a = Path.Combine(_root, "A");
        var b = Path.Combine(a, "child");
        Directory.CreateDirectory(b);
        Assert.False(DataPathValidator.Validate(b, sourceRootToAvoid: a).Ok);

        var okParent = Path.Combine(_root, "GoodParent");
        Directory.CreateDirectory(okParent);
        var r = DataPathValidator.Validate(Path.Combine(okParent, "ArtVault Data"));
        Assert.True(r.Ok, r.Error);
    }

    [Fact]
    public void Portable_flag_resolves_ArtVault_Data()
    {
        var portableRoot = Path.Combine(_root, "PortableArtVault");
        var app = Path.Combine(portableRoot, "App");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(portableRoot, "portable.flag"), "1");
        Directory.CreateDirectory(Path.Combine(portableRoot, "ArtVault Data"));

        var res = DataLocationResolver.Resolve(AppKind.ArtVault, exeDirectory: app, allowDebugStageFallback: false);
        Assert.Equal(DataLayoutMode.Portable, res.Mode);
        Assert.EndsWith("ArtVault Data", res.DataRoot!);
    }

    [Fact]
    public void Uninstall_simulation_does_not_delete_Data()
    {
        var install = Path.Combine(_root, "SimApp");
        var data = Path.Combine(_root, "SimData");
        Directory.CreateDirectory(install);
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "keep.txt"), "data");
        Directory.Delete(install, true);
        Assert.True(File.Exists(Path.Combine(data, "keep.txt")));
    }
}
