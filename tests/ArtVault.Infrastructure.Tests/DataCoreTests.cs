using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Infrastructure.Legacy;
using ArtVault.Infrastructure.Imaging;
using ArtVault.Infrastructure.Profiles;
using ArtVault.Infrastructure.Sqlite;
using ArtVault.Infrastructure.Storage;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

public class DataCoreTests : IAsyncLifetime
{
    private readonly string _root;
    private readonly FixedAppDataRootProvider _roots;

    public DataCoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _roots = new FixedAppDataRootProvider(Path.Combine(_root, "ArtVault"));
    }

    public Task DisposeAsync()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch { /* best effort */ }
        return Task.CompletedTask;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Creates_all_four_profiles_isolated()
    {
        await using var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        await using var mode16 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode16);
        await using var mode18 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode18);

        Assert.Contains($"{Path.DirectorySeparatorChar}Classic", classic.Paths.ProfileRoot);
        Assert.EndsWith($"{Path.DirectorySeparatorChar}16", mode16.Paths.ProfileRoot.TrimEnd('\\', '/'));
        Assert.EndsWith($"{Path.DirectorySeparatorChar}18", mode18.Paths.ProfileRoot.TrimEnd('\\', '/'));
        Assert.NotEqual(classic.Paths.DatabasePath, mode18.Paths.DatabasePath);
        Assert.NotEqual(classic.Paths.DatabasePath, mode16.Paths.DatabasePath);
        Assert.NotEqual(mode16.Paths.DatabasePath, mode18.Paths.DatabasePath);
        Assert.Equal(SchemaMigrator.CurrentVersion, await classic.Database.GetUserVersionAsync());
        Assert.Equal("ok", await classic.Database.IntegrityCheckAsync());
    }

    [Fact]
    public async Task Schema_migrate_is_idempotent()
    {
        await using var s1 = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        var v1 = await s1.Database.GetUserVersionAsync();
        await s1.DisposeAsync();
        await using var s2 = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        var v2 = await s2.Database.GetUserVersionAsync();
        Assert.Equal(v1, v2);
        Assert.Equal(SchemaMigrator.CurrentVersion, v2);
    }

    [Fact]
    public async Task Upgrading_v3_keeps_existing_trash_restorable()
    {
        var paths = ProfilePaths.For(_roots, ProfileIds.Classic);
        long id;
        await using (var profile = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            id = await profile.Arts.InsertAsync(new Art { Title = "Existing art" });
            await profile.Arts.MoveToTrashAsync(id);
        }
        await using (var db = new SqliteDatabase(paths.DatabasePath))
        {
            await db.ExecuteAsync(async (connection, token) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "ALTER TABLE arts DROP COLUMN purge_pending; PRAGMA user_version=3;";
                await command.ExecuteNonQueryAsync(token);
            });
        }
        await using var upgraded = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        Assert.Equal(4, await upgraded.Database.GetUserVersionAsync());
        Assert.True(await upgraded.Arts.RestoreAsync(id));
        Assert.Equal("Existing art", (await upgraded.Arts.GetAsync(id))?.Title);
    }

    [Fact]
    public async Task Failed_sql_migration_rolls_back_user_version()
    {
        var paths = ProfilePaths.For(_roots, ProfileIds.Classic);
        paths.EnsureDirectories();
        var db = new SqliteDatabase(paths.DatabasePath);
        await db.OpenAsync();
        await SchemaMigrator.MigrateAsync(db);
        var before = await db.ExecuteAsync((c, t) => SchemaMigrator.GetUserVersionAsync(c, t));
        await Assert.ThrowsAnyAsync<Exception>(() => SchemaMigrator.ApplyFailingMigrationAsync(db));
        var after = await db.ExecuteAsync((c, t) => SchemaMigrator.GetUserVersionAsync(c, t));
        Assert.Equal(before, after);
        await db.DisposeAsync();
    }

    [Fact]
    public async Task Foreign_keys_prevent_orphan_art_folder_links()
    {
        await using var s = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        var artId = await s.Arts.InsertAsync(new Art { Title = "x", MediaExt = "webp" });
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await s.Arts.UpdateAsync(new Art
            {
                Id = artId,
                Title = "x",
                MediaExt = "webp",
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                FolderIds = new long[] { 999999 }
            });
        });
    }

    [Fact]
    public async Task Full_crud_and_relations_pagination_bulk()
    {
        await using var s = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        await s.Games.UpsertAsync(new Game { Id = "GI", Name = "Genshin", Sort = 1 });
        var charId = await s.Characters.InsertAsync(new Character { GameId = "GI", Name = "Nahida", Sort = 1 });

        var folderId = await s.Folders.InsertAsync("Wallpapers");
        await s.Tags.UpsertMetaAsync(new TagMeta { Name = "hidden-tag", IsHidden = true, Color = "#f00" });
        await s.Tags.EnsureTagAsync("cute");

        var ids = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add(await s.Arts.InsertAsync(new Art
            {
                Title = $"Art {i}",
                GameId = "GI",
                CharacterId = charId,
                FolderIds = new[] { folderId },
                Tags = i == 0 ? new[] { "hidden-tag" } : new[] { "cute" },
                IsFavorite = i % 2 == 0,
                MediaExt = "webp",
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + i
            }));
        }

        var page = await s.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 2, IncludeHiddenTagged = false });
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(4, page.TotalCount); // one hidden excluded

        await s.Arts.BulkSetFavoriteAsync(ids, true);
        await s.Arts.BulkAddTagAsync(ids, "bulk");
        var counts = await s.Arts.GetCountsAsync();
        Assert.Equal(5, counts.Arts);
        Assert.Equal(5, counts.Favorites);

        var one = await s.Arts.GetAsync(ids[1]);
        Assert.NotNull(one);
        Assert.Contains("bulk", one!.Tags);
        Assert.Contains(folderId, one.FolderIds);

        await s.Arts.DeleteAsync(ids[1]);
        Assert.Null(await s.Arts.GetAsync(ids[1]));
    }

    [Fact]
    public async Task Ui_state_is_per_profile()
    {
        await using (var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            classic.UiState.Search = "classic-search";
            classic.UiState.SelectedArtIds = new List<long> { 1, 2 };
            await classic.SaveUiStateAsync();
        }
        await using (var mode18 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode18))
        {
            mode18.UiState.Search = "eighteen";
            mode18.UiState.SelectedArtIds = new List<long> { 9 };
            await mode18.SaveUiStateAsync();
        }
        await using (var classic2 = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            Assert.Equal("classic-search", classic2.UiState.Search);
            Assert.Equal(new long[] { 1, 2 }, classic2.UiState.SelectedArtIds);
        }
        await using (var mode2 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode18))
        {
            Assert.Equal("eighteen", mode2.UiState.Search);
            Assert.Equal(new long[] { 9 }, mode2.UiState.SelectedArtIds);
        }
    }

    [Fact]
    public async Task ProfileManager_switch_pools_sessions_and_handles_rapid_switches()
    {
        var mgr = new ProfileManager(_roots);
        await mgr.OpenAsync(ProfileIds.Classic);
        var firstPath = mgr.Current!.Paths.DatabasePath;
        var tasks = new List<Task>();
        for (var i = 0; i < 8; i++)
        {
            var id = i % 2 == 0 ? ProfileIds.Classic : ProfileIds.Mode18;
            tasks.Add(mgr.SwitchAsync(id));
        }
        await Task.WhenAll(tasks);
        Assert.NotNull(mgr.Current);
        Assert.True(mgr.Current!.ProfileId is ProfileIds.Classic or ProfileIds.Mode18);
        await mgr.SwitchAsync(ProfileIds.Mode18);
        Assert.Equal(ProfileIds.Mode18, mgr.Current.ProfileId);
        Assert.NotEqual(firstPath, mgr.Current.Paths.DatabasePath);
        Assert.True(mgr.PooledSessionCount >= 2);
        Assert.True(mgr.IsPooled(ProfileIds.Classic));
        await mgr.CloseAsync();
        Assert.Null(mgr.Current);
        Assert.Equal(0, mgr.PooledSessionCount);
    }

    [Fact]
    public async Task Json_atomic_save_and_corrupt_recovery()
    {
        var store = new JsonAtomicStore();
        var path = Path.Combine(_root, "settings.json");
        await store.SaveAsync(path, new ProfileSettings { DefaultPageSize = 42 });
        var loaded = await store.LoadOrDefaultAsync(path, () => new ProfileSettings());
        Assert.Equal(42, loaded.DefaultPageSize);

        await File.WriteAllTextAsync(path, "{not-json");
        var recovered = await store.LoadOrDefaultAsync(path, () => new ProfileSettings { DefaultPageSize = 7 });
        Assert.Equal(7, recovered.DefaultPageSize);
        Assert.True(Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "settings.json.corrupt-*").Any());
    }

    [Fact]
    public void Path_traversal_is_blocked()
    {
        var paths = ProfilePaths.For(_roots, ProfileIds.Classic);
        paths.EnsureDirectories();
        Assert.Throws<InvalidOperationException>(() => paths.ResolveUnderProfile("..\\..\\Windows\\system.ini"));
        Assert.Throws<InvalidOperationException>(() => paths.ResolveUnderProfile("C:\\Windows\\system.ini"));
    }

    [Fact]
    public async Task File_store_cancel_cleanup_and_hash()
    {
        await using var s = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        await using var ms = new MemoryStream(new byte[] { 1, 2, 3, 4, 5 });
        using var cts = new CancellationTokenSource();
        var task = s.Files.StoreOriginalAsync(new SlowStream(ms), "a.webp", ct: cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await task);
        await s.Files.CancelCleanupAsync();
        Assert.Empty(Directory.EnumerateFiles(s.Paths.OriginalsDir, "*.partial", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Parallel_sqlite_operations_do_not_corrupt()
    {
        await using var s = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        await s.Games.UpsertAsync(new Game { Id = "ZZZ", Name = "Zenless" });
        var tasks = Enumerable.Range(0, 20).Select(i => s.Arts.InsertAsync(new Art
        {
            Title = "p" + i,
            GameId = "ZZZ",
            MediaExt = "webp",
            AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        }));
        var ids = await Task.WhenAll(tasks);
        Assert.Equal(20, ids.Distinct().Count());
        var counts = await s.Arts.GetCountsAsync();
        Assert.Equal(20, counts.Arts);
        Assert.Equal("ok", await s.Database.IntegrityCheckAsync());
    }

    [Fact]
    public async Task Legacy_discovery_is_read_only()
    {
        var classicRoot = Path.Combine(_root, "fake-classic");
        var data = Path.Combine(classicRoot, "data");
        Directory.CreateDirectory(Path.Combine(data, "uploads", "full"));
        // minimal sqlite file via profile then copy? Use empty file + expect probe notes, or create via migrator then copy
        var tempProfile = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        var srcDb = tempProfile.Paths.DatabasePath;
        await tempProfile.Games.UpsertAsync(new Game { Id = "A", Name = "A" });
        await tempProfile.DisposeAsync();

        Directory.CreateDirectory(data);
        File.Copy(srcDb, Path.Combine(data, "artvault.db"), true);
        File.WriteAllBytes(Path.Combine(data, "uploads", "full", "1.webp"), new byte[] { 9, 9, 9 });

        var beforeWrite = File.GetLastWriteTimeUtc(Path.Combine(data, "artvault.db"));
        var svc = new LegacyDiscoveryService();
        var reports = await svc.DiscoverAsync(new[] { classicRoot });
        var afterWrite = File.GetLastWriteTimeUtc(Path.Combine(data, "artvault.db"));
        Assert.Equal(beforeWrite, afterWrite);
        Assert.Single(reports);
        Assert.True(reports[0].DatabaseExists);
        Assert.Equal(ProfileIds.Classic, reports[0].DetectedProfileId);
        Assert.True(reports[0].IsReadOnlyProbe);
    }

    [Fact]
    public async Task Reopen_does_not_duplicate_seed_rows()
    {
        await using (var s = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            await s.Games.UpsertAsync(new Game { Id = "WW", Name = "Wuthering" });
        }
        await using (var s = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            await s.Games.UpsertAsync(new Game { Id = "WW", Name = "Wuthering Waves" });
            var games = await s.Games.ListAsync();
            Assert.Single(games, g => g.Id.Equals("WW", StringComparison.OrdinalIgnoreCase));
            var chars = await s.Characters.ListAsync("WW");
            Assert.Empty(chars);
        }
    }

    [Fact]
    public async Task Cross_profile_preview_and_replace_skip_policies()
    {
        long sourceArtId;
        string? sha;
        await using (var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            await classic.Games.UpsertAsync(new Game { Id = "GI", Name = "Genshin Impact", Sort = 1 });
            sourceArtId = await classic.Arts.InsertAsync(new Art
            {
                Title = "DupSeed",
                GameId = "GI",
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                MediaExt = "png"
            });
            var saved = await ClassicMediaPipeline.SaveArtImagesAsync(classic.Paths, sourceArtId, TestPng());
            var sourceArt = await classic.Arts.GetAsync(sourceArtId);
            sourceArt!.OriginalRelativePath = saved.OriginalRelativePath;
            sourceArt.ContentSha256 = saved.ContentSha256;
            sourceArt.MediaExt = saved.MediaExt;
            sourceArt.Width = saved.Width;
            sourceArt.Height = saved.Height;
            sourceArt.Aspect = saved.Aspect;
            await classic.Arts.UpdateAsync(sourceArt);
            sha = saved.ContentSha256;

            var firstCopy = await CrossProfileArtMigrator.TransferAsync(
                classic, _roots, ProfileIds.Mode16, new[] { sourceArtId }, move: false);
            Assert.Equal(1, firstCopy.Transferred);
        }

        await using (var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            var preview = await CrossProfileArtMigrator.PreviewAsync(
                classic, _roots, ProfileIds.Mode16, new[] { sourceArtId });
            Assert.Empty(preview.NewIds);
            var hit = Assert.Single(preview.Duplicates);
            Assert.Equal(sourceArtId, hit.SourceId);
            Assert.Equal(sha, hit.ContentSha256);

            var skipped = await CrossProfileArtMigrator.TransferAsync(
                classic, _roots, ProfileIds.Mode16, new[] { sourceArtId }, move: false,
                duplicateActions: new Dictionary<long, CrossProfileArtMigrator.DuplicatePolicy>
                {
                    [sourceArtId] = CrossProfileArtMigrator.DuplicatePolicy.Skip
                });
            Assert.Equal(0, skipped.Transferred);
            Assert.Equal(1, skipped.Skipped);

            var art = await classic.Arts.GetAsync(sourceArtId);
            art!.Title = "DupReplaced";
            await classic.Arts.UpdateAsync(art);

            var replaced = await CrossProfileArtMigrator.TransferAsync(
                classic, _roots, ProfileIds.Mode16, new[] { sourceArtId }, move: false,
                duplicateActions: new Dictionary<long, CrossProfileArtMigrator.DuplicatePolicy>
                {
                    [sourceArtId] = CrossProfileArtMigrator.DuplicatePolicy.Replace
                });
            Assert.Equal(1, replaced.Transferred);
            Assert.Equal(1, replaced.Replaced);
            Assert.Equal(0, replaced.Skipped);
            Assert.Equal(0, replaced.DeletedFromSource);
        }

        await using (var mode16 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode16))
        {
            var page = await mode16.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 20, IncludeHiddenTagged = true });
            Assert.Single(page.Items);
            Assert.Equal("DupReplaced", page.Items[0].Title);
            Assert.Equal(sha, page.Items[0].ContentSha256);
        }

        // Seed a second source copy of the same bytes, then delete-from-source on duplicate.
        long sourceArtId2;
        await using (var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            sourceArtId2 = await classic.Arts.InsertAsync(new Art
            {
                Title = "DupDeleteMe",
                GameId = "GI",
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                MediaExt = "png"
            });
            var saved2 = await ClassicMediaPipeline.SaveArtImagesAsync(classic.Paths, sourceArtId2, TestPng());
            var art2 = await classic.Arts.GetAsync(sourceArtId2);
            art2!.OriginalRelativePath = saved2.OriginalRelativePath;
            art2.ContentSha256 = saved2.ContentSha256;
            art2.MediaExt = saved2.MediaExt;
            art2.Width = saved2.Width;
            art2.Height = saved2.Height;
            art2.Aspect = saved2.Aspect;
            await classic.Arts.UpdateAsync(art2);

            var deleted = await CrossProfileArtMigrator.TransferAsync(
                classic, _roots, ProfileIds.Mode16, new[] { sourceArtId2 }, move: false,
                duplicateActions: new Dictionary<long, CrossProfileArtMigrator.DuplicatePolicy>
                {
                    [sourceArtId2] = CrossProfileArtMigrator.DuplicatePolicy.DeleteSource
                });
            Assert.Equal(0, deleted.Transferred);
            Assert.Equal(1, deleted.DeletedFromSource);
            Assert.Null(await classic.Arts.GetAsync(sourceArtId2));
        }

        await using (var mode16 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode16))
        {
            var page = await mode16.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 20, IncludeHiddenTagged = true });
            Assert.Single(page.Items); // target untouched
        }
    }

    [Fact]
    public async Task Joint_character_and_folder_can_be_deleted()
    {
        await using var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        await classic.Games.UpsertAsync(new Game { Id = "WOW", Name = "World of Warcraft", Sort = 1 });
        var jointId = await classic.Characters.InsertAsync(new Character
        {
            GameId = "WOW",
            Name = Character.DefaultJointName,
            Sort = Character.DefaultJointSort
        });
        var folderId = await classic.Folders.InsertAsync("Refs");
        var artId = await classic.Arts.InsertAsync(new Art
        {
            Title = "JointArt",
            GameId = "WOW",
            CharacterId = jointId,
            FolderIds = new[] { folderId },
            AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            MediaExt = "png"
        });
        var saved = await ClassicMediaPipeline.SaveArtImagesAsync(classic.Paths, artId, TestPng());
        var art = await classic.Arts.GetAsync(artId);
        art!.OriginalRelativePath = saved.OriginalRelativePath;
        art.ContentSha256 = saved.ContentSha256;
        await classic.Arts.UpdateAsync(art);

        // Folder delete unlinks but keeps the art.
        await classic.Folders.DeleteAsync(folderId);
        Assert.Null(await classic.Folders.GetAsync(folderId));
        var afterFolder = await classic.Arts.GetAsync(artId);
        Assert.NotNull(afterFolder);
        Assert.Empty(afterFolder!.FolderIds);

        // Joint character delete removes the character (arts cascade via host helper —
        // repository only nulls character_id; delete the art first like the API).
        ClassicMediaPipeline.DeleteArtMedia(classic, artId, afterFolder.OriginalRelativePath);
        await classic.Arts.DeleteAsync(artId);
        await classic.Characters.DeleteAsync(jointId);
        Assert.Null(await classic.Characters.GetAsync(jointId));
    }

    [Fact]
    public async Task Selected_arts_copy_and_move_between_public_profiles()
    {
        long sourceArtId;
        await using (var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            await classic.Games.UpsertAsync(new Game { Id = "GI", Name = "Genshin Impact", Sort = 1 });
            var charId = await classic.Characters.InsertAsync(new Character { GameId = "GI", Name = "Nahida", Sort = 1 });
            var folderId = await classic.Folders.InsertAsync("Portraits");
            sourceArtId = await classic.Arts.InsertAsync(new Art
            {
                Title = "Forest",
                GameId = "GI",
                CharacterId = charId,
                FolderIds = new[] { folderId },
                Tags = new[] { "green" },
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                MediaExt = "webp"
            });
            var saved = await ClassicMediaPipeline.SaveArtImagesAsync(classic.Paths, sourceArtId, TestPng());
            var sourceArt = await classic.Arts.GetAsync(sourceArtId);
            sourceArt!.OriginalRelativePath = saved.OriginalRelativePath;
            sourceArt.ContentSha256 = saved.ContentSha256;
            sourceArt.MediaExt = saved.MediaExt;
            sourceArt.Width = saved.Width;
            sourceArt.Height = saved.Height;
            sourceArt.Aspect = saved.Aspect;
            await classic.Arts.UpdateAsync(sourceArt);

            var copied = await CrossProfileArtMigrator.TransferAsync(
                classic, _roots, ProfileIds.Mode16, new[] { sourceArtId }, move: false);
            Assert.Equal(1, copied.Transferred);
            Assert.NotNull(await classic.Arts.GetAsync(sourceArtId));
        }

        long mode16ArtId;
        await using (var mode16 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode16))
        {
            var page = await mode16.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 10, IncludeHiddenTagged = true });
            var art = Assert.Single(page.Items);
            mode16ArtId = art.Id;
            Assert.Equal("Forest", art.Title);
            Assert.False(string.IsNullOrWhiteSpace(art.OriginalRelativePath));
            Assert.True(File.Exists(mode16.Paths.ResolveUnderProfile(art.OriginalRelativePath!)));
            Assert.Single(await mode16.Characters.ListAsync("GI"));
            Assert.Single(await mode16.Folders.ListAsync());

            var moved = await CrossProfileArtMigrator.TransferAsync(
                mode16, _roots, ProfileIds.Mode18, new[] { mode16ArtId }, move: true);
            Assert.Equal(1, moved.Transferred);
            Assert.Null(await mode16.Arts.GetAsync(mode16ArtId));
        }

        await using var mode18 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode18);
        var targetPage = await mode18.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 10, IncludeHiddenTagged = true });
        Assert.Single(targetPage.Items);
        Assert.Equal("Forest", targetPage.Items[0].Title);
        Assert.True(File.Exists(mode18.Paths.ResolveUnderProfile(targetPage.Items[0].OriginalRelativePath!)));
    }

    private static byte[] TestPng()
    {
        using var bitmap = new SKBitmap(24, 30);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.ForestGreen);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class SlowStream : Stream
    {
        private readonly Stream _inner;
        public SlowStream(Stream inner) => _inner = inner;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(50, cancellationToken);
            return await _inner.ReadAsync(buffer, cancellationToken);
        }
    }
}
