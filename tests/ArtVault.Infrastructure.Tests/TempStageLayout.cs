using System.Text;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

namespace ArtVault.Infrastructure.Tests;

/// <summary>Self-contained temp Stage3-layout fixture (no artifacts/stage*-data dependency).</summary>
internal sealed class TempStageLayout : IAsyncDisposable
{
    public string Root { get; }
    public Stage3AppDataRootProvider Provider { get; }
    public int ClassicArts { get; }
    public int Mode18Arts { get; }

    private TempStageLayout(string root, int classic, int mode18)
    {
        Root = root;
        Provider = new Stage3AppDataRootProvider(root);
        ClassicArts = classic;
        Mode18Arts = mode18;
    }

    public static async Task<TempStageLayout> CreateAsync(
        int classicArts = 5,
        int mode18Arts = 1)
    {
        var root = Path.Combine(Path.GetTempPath(), "av-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var layout = new TempStageLayout(root, classicArts, mode18Arts);
        await SeedAsync(layout.Provider, ProfileIds.Classic, classicArts);
        await SeedAsync(layout.Provider, ProfileIds.Mode18, mode18Arts);
        return layout;
    }

    public static async Task SeedAsync(IAppDataRootProvider flat, string profileId, int arts)
    {
        var paths = ProfilePaths.For(flat, profileId);
        paths.EnsureDirectories();
        var thumbs = Path.Combine(paths.MediaRoot, "thumbnails");
        Directory.CreateDirectory(thumbs);
        var db = new SqliteDatabase(paths.DatabasePath);
        await db.OpenAsync();
        await SchemaMigrator.MigrateAsync(db);
        var baseId = Math.Abs(profileId.GetHashCode(StringComparison.Ordinal)) % 100000;
        for (var i = 1; i <= arts; i++)
        {
            var id = baseId * 10 + i;
            var bytes = Encoding.UTF8.GetBytes("img-" + id);
            var rel = $"media/originals/{id}.png";
            var abs = paths.ResolveUnderProfile(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(abs)!);
            await File.WriteAllBytesAsync(abs, bytes);
            await File.WriteAllBytesAsync(Path.Combine(thumbs, id + ".png"), bytes);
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

    public async ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch { /* ignore */ }
    }
}
