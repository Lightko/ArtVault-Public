namespace ArtVault.Domain;

/// <summary>
/// Profile within unified ArtVault.
/// Numeric values are fixed for persisted / backward-compatible callers.
/// </summary>
public enum CollectionProfile
{
    Classic = 0,
    // Keep the existing numeric value for persisted/backward-compatible callers.
    Mode18 = 1,
    Mode16 = 2
}
