namespace ArtVault.Infrastructure.Storage;

using System.Security.Cryptography;
using System.Text.Json;
using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;

public sealed class JsonAtomicStore : IJsonAtomicStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task SaveAsync<T>(string path, T value, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(fs, value, Options, ct).ConfigureAwait(false);
            await fs.FlushAsync(ct).ConfigureAwait(false);
        }

        if (File.Exists(path))
        {
            var bak = path + ".bak";
            File.Copy(path, bak, overwrite: true);
        }

        File.Move(tmp, path, overwrite: true);
    }

    public async Task<T> LoadOrDefaultAsync<T>(string path, Func<T> factory, CancellationToken ct = default)
    {
        if (!File.Exists(path))
            return factory();

        try
        {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
            var value = await JsonSerializer.DeserializeAsync<T>(fs, Options, ct).ConfigureAwait(false);
            return value ?? factory();
        }
        catch
        {
            var corrupt = path + ".corrupt-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            try { File.Copy(path, corrupt, overwrite: true); } catch { /* ignore */ }
            return factory();
        }
    }
}

public sealed class FileStorageService : IFileStorageService
{
    private readonly ProfilePaths _paths;
    private readonly List<string> _tempFiles = new();
    private readonly object _gate = new();

    public FileStorageService(ProfilePaths paths) => _paths = paths;

    public async Task<StoredFileResult> StoreOriginalAsync(Stream content, string suggestedFileName, string? expectedSha256 = null, CancellationToken ct = default)
    {
        var ext = NormalizeExt(Path.GetExtension(suggestedFileName));
        var relative = Path.Combine("media", "originals", Guid.NewGuid().ToString("N") + ext);
        var absolute = _paths.ResolveUnderProfile(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        var tmp = absolute + ".partial";
        lock (_gate) _tempFiles.Add(tmp);

        try
        {
            await using var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[64 * 1024];
            long total = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var read = await content.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
                if (read == 0) break;
                await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                sha.AppendData(buffer, 0, read);
                total += read;
            }
            await fs.FlushAsync(ct).ConfigureAwait(false);
            var hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (expectedSha256 is not null && !string.Equals(expectedSha256, hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("SHA-256 mismatch.");

            if (File.Exists(absolute))
                throw new InvalidOperationException("Refusing to overwrite existing original without explicit decision.");

            File.Move(tmp, absolute);
            lock (_gate) _tempFiles.Remove(tmp);
            return new StoredFileResult
            {
                RelativePath = relative.Replace('\\', '/'),
                Sha256 = hash,
                ByteLength = total,
                Extension = ext.TrimStart('.')
            };
        }
        catch
        {
            TryDelete(tmp);
            lock (_gate) _tempFiles.Remove(tmp);
            throw;
        }
    }

    public Task CancelCleanupAsync(CancellationToken ct = default)
    {
        List<string> copy;
        lock (_gate) copy = _tempFiles.ToList();
        foreach (var f in copy)
        {
            ct.ThrowIfCancellationRequested();
            TryDelete(f);
        }
        lock (_gate) _tempFiles.Clear();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> FindOrphansAsync(IReadOnlyCollection<string> knownRelativePaths, CancellationToken ct = default)
    {
        var known = new HashSet<string>(knownRelativePaths.Select(p => p.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
        var orphans = new List<string>();
        if (!Directory.Exists(_paths.OriginalsDir))
            return Task.FromResult((IReadOnlyList<string>)orphans);

        foreach (var file in Directory.EnumerateFiles(_paths.OriginalsDir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(_paths.ProfileRoot, file).Replace('\\', '/');
            if (!known.Contains(rel))
                orphans.Add(rel);
        }
        return Task.FromResult((IReadOnlyList<string>)orphans);
    }

    public string GetAbsolutePath(string relativePath) => _paths.ResolveUnderProfile(relativePath);

    private static string NormalizeExt(string? ext)
    {
        ext = (ext ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(ext)) return ".bin";
        if (!ext.StartsWith('.')) ext = "." + ext;
        foreach (var c in ext)
        {
            if (!(char.IsLetterOrDigit(c) || c == '.'))
                throw new InvalidOperationException("Invalid extension.");
        }
        return ext;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}
