namespace ArtVault.Application.Settings;

using System.Text.Json.Serialization;

/// <summary>Global ArtVault app settings (not per-profile).</summary>
public sealed class GlobalAppSettings
{
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>"ru" or "en".</summary>
    [JsonPropertyName("language")]
    public string Language { get; set; } = "ru";

    [JsonPropertyName("colorTheme")]
    public string ColorTheme { get; set; } = "profile";

    /// <summary>"last" | "artvault.classic" | "artvault.16" | "artvault.18".</summary>
    [JsonPropertyName("startupProfile")]
    public string StartupProfile { get; set; } = "last";

    [JsonPropertyName("reducedMotion")]
    public bool ReducedMotion { get; set; }

    [JsonPropertyName("confirmDelete")]
    public bool ConfirmDelete { get; set; } = true;

    [JsonPropertyName("confirmCrossProfileMove")]
    public bool ConfirmCrossProfileMove { get; set; } = true;

    public GlobalAppSettings Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        Language = Language,
        ColorTheme = ColorTheme,
        StartupProfile = StartupProfile,
        ReducedMotion = ReducedMotion,
        ConfirmDelete = ConfirmDelete,
        ConfirmCrossProfileMove = ConfirmCrossProfileMove
    };

    public static string NormalizeLanguage(string? lang) =>
        string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ru";

    public static string NormalizeColorTheme(string? theme) => theme?.Trim().ToLowerInvariant() switch
    {
        "ash" => "ash",
        "forest" => "forest",
        "midnight" => "midnight",
        _ => "profile"
    };
}
