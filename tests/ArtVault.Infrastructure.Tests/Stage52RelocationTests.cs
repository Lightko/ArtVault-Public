using System.Text;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Data;
using ArtVault.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

namespace ArtVault.Infrastructure.Tests;

public class Stage52RelocationTests : IDisposable
{
    private readonly string _root;

    public Stage52RelocationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "av52r-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        BootstrapStore.OverrideBootstrapRoot = Path.Combine(_root, "boot");
        DataPathValidator.AllowTempRootsForTests = true;
    }

    public void Dispose()
    {
        BootstrapStore.OverrideBootstrapRoot = null;
        DataPathValidator.AllowTempRootsForTests = false;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { /* ignore */ }
    }

    [Fact]
    public async Task ArtVault_relocate_classic_16_18_only()
    {
        var flat = new Stage3AppDataRootProvider(Path.Combine(_root, "flat-av"));
        await Seed(flat, ProfileIds.Classic, 2);
        await Seed(flat, ProfileIds.Mode18, 1);


        var target = Path.Combine(_root, "dest", ArtVaultCollectionDataRootProvider.FolderName);
        var report = await DataRelocator.RelocateAsync(new DataRelocator.Options
        {
            AppKind = AppKind.ArtVault,
            SourceProvider = new ArtVaultFromFlat(flat),
            TargetDataRoot = target,
            PackageBackupRoot = Path.Combine(_root, "pkg-av")
        });

        Assert.True(report.Ok, report.Error + "\n" + string.Join("\n", report.Log));
        Assert.Equal(2, report.Profiles[ProfileIds.Classic].TargetArts);
        Assert.Equal(0, report.Profiles[ProfileIds.Mode16].TargetArts);
        Assert.Equal(1, report.Profiles[ProfileIds.Mode18].TargetArts);

        var boot = BootstrapStore.LoadOrCreate(AppKind.ArtVault);
        Assert.Equal(DataLayoutMode.CollectionData, boot.LayoutMode);
    }

    [Fact]
    public void Collection_folder_names_are_correct()
    {
        Assert.Equal("ArtVault Data", ArtVaultCollectionDataRootProvider.FolderName);
        var av = ArtVaultCollectionDataRootProvider.ResolveFromParent(@"D:\Games");
        Assert.EndsWith("ArtVault Data", av);
    }

    private static async Task Seed(Stage3AppDataRootProvider flat, string profileId, int arts)
    {
        await SeedAt(ProfilePaths.For(flat, profileId).ProfileRoot, profileId, arts);
    }

    private static async Task SeedAt(string profileRoot, string profileId, int arts)
    {
        var paths = new ProfilePaths(profileId, profileRoot);
        paths.EnsureDirectories();
        var db = new SqliteDatabase(paths.DatabasePath);
        await db.OpenAsync();
        await SchemaMigrator.MigrateAsync(db);
        var baseId = Math.Abs(profileId.GetHashCode(StringComparison.Ordinal)) % 10000;
        for (var i = 1; i <= arts; i++)
        {
            var id = baseId * 10 + i;
            var bytes = Encoding.UTF8.GetBytes("img-" + id);
            var rel = $"media/originals/{id}.png";
            var abs = paths.ResolveUnderProfile(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(abs)!);
            await File.WriteAllBytesAsync(abs, bytes);
            await db.ExecuteAsync(async (conn, ct) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO arts(id,title,added_at,updated_at,fav,aspect,media_ext,original_relpath,content_sha256)
                    VALUES($id,$t,$a,$a,0,1.0,'png',$p,$s);
                    """;
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$t", "t" + id);
                cmd.Parameters.AddWithValue("$a", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                cmd.Parameters.AddWithValue("$p", rel.Replace('\\', '/'));
                cmd.Parameters.AddWithValue("$s",
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant());
                await cmd.ExecuteNonQueryAsync(ct);
            });
        }
        await db.DisposeAsync();
        SqliteConnection.ClearAllPools();
    }

    private sealed class ArtVaultFromFlat : IAppDataRootProvider, IFlatProfileLayout
    {
        private readonly Stage3AppDataRootProvider _flat;
        public ArtVaultFromFlat(Stage3AppDataRootProvider flat) => _flat = flat;
        public string GetAppRoot(AppKind kind) => _flat.GetAppRoot(AppKind.ArtVault);
        public string GetProfileRoot(string profileId) => profileId switch
        {
            ProfileIds.Classic or ProfileIds.Mode16 or ProfileIds.Mode18 => _flat.GetProfileRoot(profileId),
            _ => throw new InvalidOperationException("Unknown profile")
        };
    }

}
