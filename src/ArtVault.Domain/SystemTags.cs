namespace ArtVault.Domain;

/// <summary>Stable system tag keys — never matched by display name alone.</summary>
public static class SystemTags
{
    public const string SpoilerKey = "spoiler";
    public const string SpoilerDisplayName = "Спойлер";

    public static bool IsSpoilerKey(string? systemKey) =>
        string.Equals(systemKey, SpoilerKey, StringComparison.Ordinal);

    public static bool IsKnownKey(string? systemKey) =>
        IsSpoilerKey(systemKey);
}
