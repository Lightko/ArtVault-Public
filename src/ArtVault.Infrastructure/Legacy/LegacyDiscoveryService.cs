namespace ArtVault.Infrastructure.Legacy;

using ArtVault.Application.Abstractions;

/// <summary>Back-compat wrapper over <see cref="LegacyStorageScout"/>.</summary>
public sealed class LegacyDiscoveryService : ILegacyDiscoveryService
{
    private readonly LegacyStorageScout _scout = new();

    public async Task<IReadOnlyList<LegacyVaultReport>> DiscoverAsync(
        IEnumerable<string> candidateRoots, CancellationToken ct = default)
    {
        var options = new LegacyScoutOptions();
        var list = new List<LegacyVaultReport>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in candidateRoots)
        {
            ct.ThrowIfCancellationRequested();
            var report = await _scout.ProbeFolderAsync(root, options, ct).ConfigureAwait(false);
            if (report is null) continue;
            if (!seen.Add(report.DatabasePath)) continue;
            list.Add(report);
        }
        return list;
    }
}
