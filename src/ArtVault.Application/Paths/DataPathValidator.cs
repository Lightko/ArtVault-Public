namespace ArtVault.Application.Paths;

using System.Runtime.InteropServices;
using System.Text;

/// <summary>Validates candidate data roots before accept / relocation.</summary>
public static class DataPathValidator
{
    private static readonly AsyncLocal<bool> AllowTempLocal = new();

    /// <summary>Test-only: allow roots under %TEMP% for unit tests.</summary>
    public static bool AllowTempRootsForTests
    {
        get => AllowTempLocal.Value;
        set => AllowTempLocal.Value = value;
    }

    public sealed class Result
    {
        public bool Ok { get; init; }
        public bool IsHardReject { get; init; }
        public string? Error { get; init; }
        public List<string> Warnings { get; init; } = new();
        public string? NormalizedPath { get; init; }
        public string? DriveType { get; init; }
        public string? FileSystem { get; init; }
        public long FreeBytes { get; init; }
        public long TotalBytes { get; init; }
    }

    public static Result Validate(
        string? candidateParent,
        string? sourceRootToAvoid = null,
        long requiredFreeBytes = 0)
    {
        if (string.IsNullOrWhiteSpace(candidateParent))
            return Fail("Путь пуст.", hard: true);

        string full;
        try { full = Path.GetFullPath(candidateParent.Trim()); }
        catch (Exception ex) { return Fail("Некорректный путь: " + ex.Message, hard: true); }

        if (!Path.IsPathRooted(full))
            return Fail("Требуется абсолютный локальный путь.", hard: true);

        if (full.StartsWith(@"\\", StringComparison.Ordinal) || IsUnc(full))
            return Fail("UNC/network share запрещены для рабочей SQLite DB.", hard: true);

        // Refuse bare drive root like C:\ without a subfolder.
        var root = Path.GetPathRoot(full);
        if (string.Equals(full.TrimEnd('\\', '/'), root?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return Fail("Нельзя использовать корень диска без подпапки (например D:\\ArtVault\\Data).", hard: true);

        var disallowedSegments = new[] { "\\App\\", "\\bin\\", "\\obj\\", "\\AppData\\Local\\Temp\\", "\\Temp\\" };
        var check = "\\" + full.TrimEnd('\\') + "\\";
        foreach (var seg in disallowedSegments)
        {
            if (check.Contains(seg, StringComparison.OrdinalIgnoreCase) &&
                !check.Contains("\\Lightko\\ArtVault\\", StringComparison.OrdinalIgnoreCase))
            {
                // Allow Temp only as hard reject for data root
            }
        }
        if (full.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            full.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            full.EndsWith(Path.DirectorySeparatorChar + "bin", StringComparison.OrdinalIgnoreCase) ||
            full.EndsWith(Path.DirectorySeparatorChar + "obj", StringComparison.OrdinalIgnoreCase) ||
            full.EndsWith(Path.DirectorySeparatorChar + "App", StringComparison.OrdinalIgnoreCase) ||
            full.Contains(Path.Combine("App", ""), StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(Path.Combine(Path.GetDirectoryName(full) ?? full, "App")))
        {
            // Explicit App/bin/obj checks below
        }

        var name = Path.GetFileName(full.TrimEnd('\\', '/'));
        if (string.Equals(name, "App", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
            return Fail("Нельзя размещать Data внутри App/bin/obj.", hard: true);

        var temp = Path.GetTempPath();
        if (!AllowTempRootsForTests &&
            full.StartsWith(Path.GetFullPath(temp), StringComparison.OrdinalIgnoreCase))
            return Fail("Нельзя использовать временный каталог как data root.", hard: true);

        if (!string.IsNullOrWhiteSpace(sourceRootToAvoid))
        {
            var src = Path.GetFullPath(sourceRootToAvoid);
            if (PathsOverlap(full, src))
                return Fail("Целевой путь пересекается с источником.", hard: true);
        }

        DriveInfo? drive = null;
        try
        {
            drive = new DriveInfo(root!);
        }
        catch
        {
            return Fail("Диск недоступен.", hard: true);
        }

        if (!drive.IsReady)
            return Fail("Диск не готов.", hard: true);

        var warnings = new List<string>();
        var driveType = drive.DriveType.ToString();
        var fs = drive.DriveFormat;

        if (drive.DriveType == DriveType.Network)
            return Fail("Сетевой диск запрещён для SQLite.", hard: true);
        if (drive.DriveType == DriveType.Removable)
            warnings.Add("Съёмный диск: риск потери данных при извлечении.");
        if (drive.DriveType != DriveType.Fixed)
            warnings.Add($"Тип диска: {drive.DriveType}. Предпочтителен локальный fixed NTFS.");
        if (!string.Equals(fs, "NTFS", StringComparison.OrdinalIgnoreCase))
            warnings.Add($"Файловая система {fs}: для SQLite предпочтителен NTFS. exFAT/FAT могут быть менее надёжны.");

        // Cloud-synced heuristics
        if (full.Contains("OneDrive", StringComparison.OrdinalIgnoreCase) ||
            full.Contains("Dropbox", StringComparison.OrdinalIgnoreCase) ||
            full.Contains("Google Drive", StringComparison.OrdinalIgnoreCase))
            warnings.Add("Похоже на облачную синхронизацию — возможны конфликты SQLite.");

        // Writability probe
        try
        {
            Directory.CreateDirectory(full);
            var probe = Path.Combine(full, ".artvault-write-probe-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (UnauthorizedAccessException)
        {
            return Fail("Нет прав записи (read-only).", hard: true);
        }
        catch (Exception ex)
        {
            return Fail("Не удалось создать/записать файлы: " + ex.Message, hard: true);
        }

        if (requiredFreeBytes > 0 && drive.AvailableFreeSpace < requiredFreeBytes)
            return Fail(
                $"Недостаточно места: нужно ~{requiredFreeBytes:N0} байт, доступно {drive.AvailableFreeSpace:N0}.",
                hard: true);

        // Target already has suite data?
        var existingClassic = Path.Combine(full, "Main", "Profiles", "Classic", "database", "artvault.db");
        if (File.Exists(existingClassic))
            warnings.Add("В целевом data root уже есть профили Main — перенос потребует отдельного подтверждения.");

        return new Result
        {
            Ok = true,
            NormalizedPath = full,
            DriveType = driveType,
            FileSystem = fs,
            FreeBytes = drive.AvailableFreeSpace,
            TotalBytes = drive.TotalSize,
            Warnings = warnings
        };
    }

    /// <summary>Final data folder name depends on caller — ArtVault appends "ArtVault Data".</summary>
    public static string ResolveDataRootFromParentChoice(string parentFolder) =>
        ArtVaultCollectionDataRootProvider.ResolveFromParent(parentFolder);

    public static bool PathsOverlap(string a, string b)
    {
        var x = Path.GetFullPath(a).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var y = Path.GetFullPath(b).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return x.StartsWith(y, StringComparison.OrdinalIgnoreCase) ||
               y.StartsWith(x, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnc(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) ||
        path.StartsWith("//", StringComparison.Ordinal);

    private static Result Fail(string error, bool hard) => new()
    {
        Ok = false,
        IsHardReject = hard,
        Error = error
    };
}
