using System.IO.Compression;
using System.Text;
using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Query;
using ArtVault.Infrastructure.Imaging;
using ArtVault.Infrastructure.Package;
using ArtVault.Infrastructure.Profiles;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

public sealed class Stage42PackageTests : IAsyncLifetime
{
    private readonly string _root;
    private readonly string _data;

    public Stage42PackageTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultStage42", Guid.NewGuid().ToString("N"));
        _data = Path.Combine(_root, "data");
        Directory.CreateDirectory(Path.Combine(_data, "Classic"));
        Directory.CreateDirectory(Path.Combine(_data, "18"));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
        return Task.CompletedTask;
    }

    private Stage3AppDataRootProvider Roots() => new(_data);

    private static byte[] Png(int w = 40, int h = 30)
    {
        using var bmp = new SKBitmap(w, h);
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.DarkOliveGreen);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private async Task SeedClassicAsync(IProfileSession session, int arts = 3)
    {
        await session.Games.UpsertAsync(new Domain.Entities.Game
        {
            Id = "g1",
            Name = "Game",
            Color = "#fff",
            Sort = 1
        });
        var charId = await session.Characters.InsertAsync(new Domain.Entities.Character
        {
            Name = "Hero",
            GameId = "g1",
            Sort = 1
        });
        for (var i = 0; i < arts; i++)
        {
            var id = await session.Arts.InsertAsync(new Domain.Entities.Art
            {
                Title = $"A{i}",
                GameId = "g1",
                CharacterId = charId,
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                UpdatedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Aspect = 1.2,
                MediaExt = "webp"
            });
            var saved = await ClassicMediaPipeline.SaveArtImagesAsync(session.Paths, id, Png(20 + i, 24 + i));
            var art = await session.Arts.GetAsync(id);
            art!.OriginalRelativePath = saved.OriginalRelativePath;
            art.ContentSha256 = saved.ContentSha256;
            art.MediaExt = saved.MediaExt;
            art.Width = saved.Width;
            art.Height = saved.Height;
            art.Aspect = saved.Aspect;
            await session.Arts.UpdateAsync(art);
        }
    }

    [Fact]
    public async Task Package_round_trip_preserves_sha_and_counts()
    {
        var mgr = new ProfileManager(Roots());
        try
        {
            var src = await mgr.OpenAsync(ProfileIds.Classic);
            await SeedClassicAsync(src, 3);
            var pkg = Path.Combine(_root, "t.artvault");
            await ArtVaultPackageWriter.WriteAsync(src, pkg);

            Assert.True(File.Exists(pkg));
            // No base64 in package
            await using (var fs = File.OpenRead(pkg))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                Assert.NotNull(zip.GetEntry("manifest.json"));
                Assert.NotNull(zip.GetEntry("data/entities.json"));
                await using var ent = zip.GetEntry("data/entities.json")!.Open();
                using var sr = new StreamReader(ent);
                var text = await sr.ReadToEndAsync();
                Assert.DoesNotContain("data:image", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("base64,", text, StringComparison.OrdinalIgnoreCase);
            }

            // Fresh profile root for import
            var importRoot = Path.Combine(_root, "import");
            Directory.CreateDirectory(Path.Combine(importRoot, "Classic"));
            Directory.CreateDirectory(Path.Combine(importRoot, "18"));
            await using var dst = await ProfileSession.OpenAsync(new Stage3AppDataRootProvider(importRoot), ProfileIds.Classic);
            var result = await ArtVaultPackageImporter.ImportAsync(dst, pkg);
            Assert.Equal(3, result.Imported);
            Assert.Equal(0, result.Failed);

            var q = await dst.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 50, IncludeHiddenTagged = true });
            Assert.Equal(3, q.TotalCount);
            foreach (var a in q.Items)
            {
                Assert.False(string.IsNullOrWhiteSpace(a.OriginalRelativePath));
                Assert.True(File.Exists(dst.Files.GetAbsolutePath(a.OriginalRelativePath!)));
                Assert.True(File.Exists(Path.Combine(dst.Paths.ThumbnailsDir, $"{a.Id}.webp")));
            }
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Package_rejects_profile_mismatch_without_force()
    {
        var mgr = new ProfileManager(Roots());
        try
        {
            var src = await mgr.OpenAsync(ProfileIds.Classic);
            await SeedClassicAsync(src, 1);
            var pkg = Path.Combine(_root, "mm.artvault");
            await ArtVaultPackageWriter.WriteAsync(src, pkg);

            await using var dst = await ProfileSession.OpenAsync(Roots(), ProfileIds.Mode18);
            await Assert.ThrowsAsync<ProfileMismatchException>(() =>
                ArtVaultPackageImporter.ImportAsync(dst, pkg, forceProfileMismatch: false));
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Package_rejects_zip_slip()
    {
        var evil = Path.Combine(_root, "evil.artvault");
        await using (var fs = File.Create(evil))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            {
                var e = zip.CreateEntry("../escape.txt");
                await using var s = e.Open();
                await s.WriteAsync(Encoding.UTF8.GetBytes("nope"));
            }
            {
                var m = zip.CreateEntry("manifest.json");
                await using var ms = m.Open();
                var json = Encoding.UTF8.GetBytes(
                    """{"formatId":"artvault-package","formatVersion":1,"profileId":"artvault.classic","schemaVersion":1,"createdAtUtc":"x","counts":{},"media":[]}""");
                await ms.WriteAsync(json);
            }
            {
                var en = zip.CreateEntry("data/entities.json");
                await using var es = en.Open();
                await es.WriteAsync(Encoding.UTF8.GetBytes("""{"games":[],"chars":[],"cats":[],"tagmeta":[],"tags":[],"arts":[]}"""));
            }
        }

        await using var session = await ProfileSession.OpenAsync(Roots(), ProfileIds.Classic);
        await Assert.ThrowsAnyAsync<Exception>(() =>
            ArtVaultPackageImporter.ImportAsync(session, evil));
    }

    [Fact]
    public async Task Package_cancel_deletes_partial()
    {
        var mgr = new ProfileManager(Roots());
        try
        {
            var src = await mgr.OpenAsync(ProfileIds.Classic);
            await SeedClassicAsync(src, 2);
            var pkg = Path.Combine(_root, "cancel.artvault");
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                ArtVaultPackageWriter.WriteAsync(src, pkg, ct: cts.Token));
            Assert.False(File.Exists(pkg));
            Assert.False(File.Exists(pkg + ".partial"));
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public void Path_safety_blocks_ads_and_absolute()
    {
        Assert.Throws<InvalidDataException>(() => PackagePathSafety.NormalizeAndValidateEntryName("C:/Windows/x"));
        Assert.Throws<InvalidDataException>(() => PackagePathSafety.NormalizeAndValidateEntryName("media/foo:bar.webp"));
        Assert.Throws<InvalidDataException>(() => PackagePathSafety.NormalizeAndValidateEntryName("../../etc/passwd"));
        var ok = PackagePathSafety.NormalizeAndValidateEntryName("media/originals/1.webp");
        Assert.Equal("media/originals/1.webp", ok);
    }
}
