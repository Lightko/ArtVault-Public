using ArtVault.Migration;

namespace ArtVault.Migration.Tests;

public class MigrationMarkerTests
{
    [Fact]
    public void Marker_documents_pending_stage()
    {
        Assert.Contains("Baseline", MigrationMarker.Phase);
    }
}
