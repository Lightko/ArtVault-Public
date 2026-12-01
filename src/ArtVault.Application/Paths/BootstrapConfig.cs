namespace ArtVault.Application.Paths;

using System.Text.Json;
using System.Text.Json.Serialization;
using ArtVault.Domain;

/// <summary>
/// Minimal bootstrap — never holds DB/media/WebView2.
/// ArtVault: %LocalAppData%\Lightko\ArtVault\bootstrap.json
/// </summary>
public sealed class BootstrapConfig
{
    public const int CurrentSchemaVersion = 2;

    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [JsonPropertyName("appKind")]
    public string AppKind { get; set; } = "artvault";

    [JsonPropertyName("installationId")]
    public string InstallationId { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Absolute collection data root (folder containing Profiles/), or null in legacy mode.</summary>
    [JsonPropertyName("dataRoot")]
    public string? DataRoot { get; set; }

    [JsonPropertyName("layoutMode")]
    public DataLayoutMode LayoutMode { get; set; } = DataLayoutMode.Unset;

    [JsonPropertyName("lastOpenedUtc")]
    public DateTimeOffset? LastOpenedUtc { get; set; }

    [JsonPropertyName("lastKnownValidRoot")]
    public string? LastKnownValidRoot { get; set; }

    [JsonPropertyName("migrationState")]
    public string MigrationState { get; set; } = "none";

    [JsonPropertyName("relocationJournalPath")]
    public string? RelocationJournalPath { get; set; }

    [JsonPropertyName("firstRunPromptCompleted")]
    public bool FirstRunPromptCompleted { get; set; }

    /// <summary>Conceptual install path hint (Programs\ArtVault) — not chosen by user.</summary>
    [JsonPropertyName("installPath")]
    public string? InstallPath { get; set; }

    public BootstrapConfig Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        AppKind = AppKind,
        InstallationId = InstallationId,
        DataRoot = DataRoot,
        LayoutMode = LayoutMode,
        LastOpenedUtc = LastOpenedUtc,
        LastKnownValidRoot = LastKnownValidRoot,
        MigrationState = MigrationState,
        RelocationJournalPath = RelocationJournalPath,
        FirstRunPromptCompleted = FirstRunPromptCompleted,
        InstallPath = InstallPath
    };
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DataLayoutMode
{
    Unset = 0,
    /// <summary>Stage 5 LocalAppData profiles (pre-relocation).</summary>
    LegacyLocalAppData = 1,
    /// <summary>User-chosen collection data folder (ArtVault Data).</summary>
    CollectionData = 2,
    /// <summary>Legacy alias for CollectionData (Stage 5.1 suite).</summary>
    Suite = 2,
    /// <summary>portable.flag → sibling Data folder for this app only.</summary>
    Portable = 3
}

public sealed class InstallerPathHints
{
    public string? InstallPath { get; init; }
    public string? DataPath { get; init; }
    public bool PreserveDataOnUninstall { get; init; } = true;
    public bool RequireExplicitCheckboxToDeleteData { get; init; } = true;

    public static string DefaultInstallPath(AppKind kind) => kind switch
    {
        AppKind.ArtVault => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "ArtVault"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
