namespace ArtVault.Infrastructure.Package;

/// <summary>Zip Slip / path traversal / ADS guards for package entries.</summary>
public static class PackagePathSafety
{
    public static string NormalizeAndValidateEntryName(string name, string? requiredPrefix = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("empty zip entry name");

        var n = name.Replace('\\', '/').Trim();
        if (n.Length == 0)
            throw new InvalidDataException("empty zip entry name");

        // Absolute / rooted / UNC
        if (n[0] == '/' || n[0] == '\\' || (n.Length >= 2 && n[1] == ':'))
            throw new InvalidDataException("absolute zip entry path rejected: " + name);

        // Windows ADS / drive / invalid
        if (n.Contains(':', StringComparison.Ordinal) || n.Contains('\0'))
            throw new InvalidDataException("illegal character in zip entry: " + name);

        var segments = n.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            throw new InvalidDataException("empty zip entry path");

        foreach (var seg in segments)
        {
            if (seg is "." or "..")
                throw new InvalidDataException("path traversal rejected: " + name);
            if (seg.EndsWith(".", StringComparison.Ordinal) || seg.EndsWith(" ", StringComparison.Ordinal))
                throw new InvalidDataException("illegal segment in zip entry: " + name);
        }

        var normalized = string.Join('/', segments);
        if (requiredPrefix is not null &&
            !normalized.StartsWith(requiredPrefix, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(normalized, requiredPrefix.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
        {
            // allow exact known metadata names without prefix
            if (!IsKnownMetaEntry(normalized))
                throw new InvalidDataException("unexpected entry path: " + name);
        }

        return normalized;
    }

    public static bool IsKnownMetaEntry(string normalized) =>
        string.Equals(normalized, ArtVaultPackageFormat.ManifestEntry, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(normalized, ArtVaultPackageFormat.EntitiesEntry, StringComparison.OrdinalIgnoreCase);

    public static string ResolveUnderStaging(string stagingRoot, string relativeEntry)
    {
        var normalized = NormalizeAndValidateEntryName(relativeEntry);
        var combined = Path.GetFullPath(Path.Combine(stagingRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
        var rootFull = Path.GetFullPath(stagingRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Path.GetFullPath(stagingRoot), combined, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("zip slip blocked: " + relativeEntry);
        return combined;
    }
}
