namespace ArtVault.Desktop;

/// <summary>Stage timings for a single profile switch (milliseconds).</summary>
public sealed class ProfileSwitchTiming
{
    public bool ColdOpen { get; set; }
    public long PrepareMs { get; set; }
    public long SaveMs { get; set; }
    public long SessionMs { get; set; }
    public long AttachMs { get; set; }
    public long NotifyMs { get; set; }
    public long TotalMs { get; set; }
}
