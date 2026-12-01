namespace ArtVault.Application.Paths;

using System.Text;
using System.Text.Json;
using ArtVault.Domain;

/// <summary>ArtVault atomic bootstrap store.</summary>
public static class BootstrapStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = null
    };

    private static readonly AsyncLocal<string?> OverrideRootLocal = new();

    /// <summary>Test hook — root that contains ArtVault/ bootstrap dir.</summary>
    public static string? OverrideBootstrapRoot
    {
        get => OverrideRootLocal.Value;
        set => OverrideRootLocal.Value = value;
    }

    /// <summary>Obsolete: sets OverrideBootstrapRoot to the parent of the given ArtVault bootstrap dir.</summary>
    public static string? OverrideBootstrapDirectory
    {
        get => OverrideBootstrapRoot is null ? null : GetDirectory(AppKind.ArtVault);
        set
        {
            if (value is null) { OverrideBootstrapRoot = null; return; }
            var name = Path.GetFileName(value.TrimEnd('\\', '/'));
            OverrideBootstrapRoot = string.Equals(name, "ArtVault", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(value.TrimEnd('\\', '/'))
                : value;
        }
    }

    public static string GetDirectory(AppKind kind)
    {
        _ = kind;
        if (OverrideBootstrapRoot is not null)
            return Path.Combine(OverrideBootstrapRoot, "ArtVault");

        var environmentRoot = ArtVaultIsolationRoots.TryGetConfigRoot();
        if (!string.IsNullOrWhiteSpace(environmentRoot))
            return ArtVaultIsolationRoots.ConfigDirectory(kind, environmentRoot);

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Lightko",
            "ArtVault");
    }

    public static string GetPath(AppKind kind) => Path.Combine(GetDirectory(kind), "bootstrap.json");

    public static string BootstrapDirectory => GetDirectory(AppKind.ArtVault);
    public static string BootstrapPath => GetPath(AppKind.ArtVault);

    public static BootstrapConfig LoadOrCreate(AppKind kind)
    {
        MigrateStage51SharedBootstrapIfNeeded(kind);

        var path = GetPath(kind);
        if (!File.Exists(path))
        {
            var created = new BootstrapConfig
            {
                AppKind = "artvault",
                InstallPath = InstallerPathHints.DefaultInstallPath(kind)
            };
            SaveAtomic(kind, created);
            return created;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var cfg = JsonSerializer.Deserialize<BootstrapConfig>(json, JsonOpts);
            if (cfg is null || cfg.SchemaVersion <= 0)
                throw new InvalidDataException("bootstrap schema invalid");
            if (cfg.LayoutMode == DataLayoutMode.Suite)
                cfg.LayoutMode = DataLayoutMode.CollectionData;
            return cfg;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Damaged bootstrap at {path}: {ex.Message}", ex);
        }
    }

    public static BootstrapConfig? TryLoad(AppKind kind)
    {
        try
        {
            if (!File.Exists(GetPath(kind))) return null;
            return LoadOrCreate(kind);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveAtomic(AppKind kind, BootstrapConfig config)
    {
        config.AppKind = "artvault";
        config.SchemaVersion = BootstrapConfig.CurrentSchemaVersion;
        var dir = GetDirectory(kind);
        Directory.CreateDirectory(dir);
        var path = GetPath(kind);
        var tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        var json = JsonSerializer.Serialize(config, JsonOpts);
        File.WriteAllText(tmp, json, Encoding.UTF8);
        if (File.Exists(path))
            File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
        else
        {
            try { File.Move(tmp, path); }
            catch (IOException)
            {
                File.Copy(tmp, path, overwrite: true);
                try { File.Delete(tmp); } catch { /* ignore */ }
            }
        }
        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
    }

    public static BootstrapConfig LoadOrCreate() => LoadOrCreate(AppKind.ArtVault);
    public static BootstrapConfig? TryLoad() => TryLoad(AppKind.ArtVault);
    public static void SaveAtomic(BootstrapConfig config) => SaveAtomic(AppKind.ArtVault, config);

    public static bool IsDamaged(AppKind kind)
    {
        var path = GetPath(kind);
        if (!File.Exists(path)) return false;
        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var cfg = JsonSerializer.Deserialize<BootstrapConfig>(json, JsonOpts);
            return cfg is null || cfg.SchemaVersion <= 0;
        }
        catch
        {
            return true;
        }
    }

    public static bool IsDamaged() => IsDamaged(AppKind.ArtVault);

    /// <summary>
    /// If Stage 5.1 left a shared ArtVault bootstrap with Suite/Main layout,
    /// migrate Main into ArtVault bootstrap only (do not write companion bootstrap).
    /// </summary>
    public static void MigrateStage51SharedBootstrapIfNeeded(AppKind kind)
    {
        if (kind != AppKind.ArtVault) return;

        try
        {
            var artvaultPath = GetPath(AppKind.ArtVault);
            if (!File.Exists(artvaultPath)) return;

            var json = File.ReadAllText(artvaultPath, Encoding.UTF8);
            var cfg = JsonSerializer.Deserialize<BootstrapConfig>(json, JsonOpts);
            if (cfg is null) return;

            if (cfg.SchemaVersion >= 2 &&
                !string.IsNullOrEmpty(cfg.AppKind) &&
                cfg.LayoutMode is not (DataLayoutMode.Suite or DataLayoutMode.CollectionData))
                return;

            if (string.IsNullOrWhiteSpace(cfg.DataRoot) || !Directory.Exists(cfg.DataRoot))
                return;

            var main = Path.Combine(cfg.DataRoot, "Main");
            var hasMain = Directory.Exists(Path.Combine(main, "Profiles", "Classic"));

            if (!hasMain)
                return;

            var bak = artvaultPath + ".stage51-shared.bak";
            if (!File.Exists(bak))
                File.Copy(artvaultPath, bak, overwrite: false);

            cfg.SchemaVersion = 2;
            cfg.AppKind = "artvault";
            cfg.DataRoot = main;
            cfg.LastKnownValidRoot = main;
            cfg.LayoutMode = DataLayoutMode.CollectionData;
            WriteRaw(AppKind.ArtVault, cfg);
        }
        catch
        {
            // best effort — do not block startup
        }
    }

    private static void WriteRaw(AppKind kind, BootstrapConfig config)
    {
        var dir = GetDirectory(kind);
        Directory.CreateDirectory(dir);
        var path = GetPath(kind);
        var tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, JsonOpts), Encoding.UTF8);
        if (File.Exists(path))
            File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
        else
            File.Move(tmp, path);
    }
}
