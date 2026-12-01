namespace ArtVault.Application.Settings;

using System.Text;
using System.Text.Json;
using ArtVault.Application.Paths;
using ArtVault.Domain;

/// <summary>Atomic store for global (non-profile) app settings next to bootstrap.json.</summary>
public static class GlobalAppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = null
    };

    public static string GetPath(AppKind kind) =>
        Path.Combine(BootstrapStore.GetDirectory(kind), "app-settings.json");

    public static GlobalAppSettings LoadOrCreate(AppKind kind = AppKind.ArtVault)
    {
        var path = GetPath(kind);
        if (!File.Exists(path))
        {
            var created = new GlobalAppSettings();
            SaveAtomic(kind, created);
            return created;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var cfg = JsonSerializer.Deserialize<GlobalAppSettings>(json, JsonOpts)
                      ?? new GlobalAppSettings();
            cfg.Language = GlobalAppSettings.NormalizeLanguage(cfg.Language);
            cfg.ColorTheme = GlobalAppSettings.NormalizeColorTheme(cfg.ColorTheme);
            if (string.IsNullOrWhiteSpace(cfg.StartupProfile))
                cfg.StartupProfile = "last";
            return cfg;
        }
        catch
        {
            return new GlobalAppSettings();
        }
    }

    public static void SaveAtomic(AppKind kind, GlobalAppSettings settings)
    {
        settings.SchemaVersion = GlobalAppSettings.CurrentSchemaVersion;
        settings.Language = GlobalAppSettings.NormalizeLanguage(settings.Language);
        settings.ColorTheme = GlobalAppSettings.NormalizeColorTheme(settings.ColorTheme);
        var path = GetPath(kind);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOpts), Encoding.UTF8);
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
}
