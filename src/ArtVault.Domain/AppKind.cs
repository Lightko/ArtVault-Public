namespace ArtVault.Domain;

/// <summary>
/// Product identity for the unified ArtVault executable.
/// Companion products use their own support assemblies and must not share this enum.
/// </summary>
public enum AppKind
{
    ArtVault = 0
}
