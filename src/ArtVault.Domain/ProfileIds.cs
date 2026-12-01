namespace ArtVault.Domain;

/// <summary>
/// Stable profile identifiers. Never derived from display names or user input.
/// </summary>
public static class ProfileIds
{
    public const string Classic = "artvault.classic";
    public const string Mode16 = "artvault.16";
    public const string Mode18 = "artvault.18";

    public static readonly IReadOnlyList<string> ArtVaultProfiles =
        [Classic, Mode16, Mode18];

    public static string From(AppKind kind, CollectionProfile? profile) => kind switch
    {
        AppKind.ArtVault when profile == CollectionProfile.Classic => Classic,
        AppKind.ArtVault when profile == CollectionProfile.Mode16 => Mode16,
        AppKind.ArtVault when profile == CollectionProfile.Mode18 => Mode18,
        _ => throw new ArgumentOutOfRangeException(nameof(profile), "Invalid ArtVault profile.")
    };

    public static (AppKind Kind, CollectionProfile? Profile) Parse(string profileId) => profileId switch
    {
        Classic => (AppKind.ArtVault, CollectionProfile.Classic),
        Mode16 => (AppKind.ArtVault, CollectionProfile.Mode16),
        Mode18 => (AppKind.ArtVault, CollectionProfile.Mode18),
        _ => throw new ArgumentException($"Unknown profile id '{profileId}'.", nameof(profileId))
    };

    public static string DisplayName(string profileId) => profileId switch
    {
        Classic => "Classic",
        Mode16 => "16+",
        Mode18 => "18+",
        _ => profileId
    };
}
