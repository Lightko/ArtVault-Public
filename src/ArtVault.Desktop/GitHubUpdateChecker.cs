namespace ArtVault.Desktop;

using System.Net.Http;
using System.Text.Json;

internal static class GitHubUpdateChecker
{
    internal const string ReleasePage = "https://github.com/Lightko/ArtVault-Public/releases";
    private const string ReleaseEndpoint = "https://api.github.com/repos/Lightko/ArtVault-Public/releases/latest";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    internal enum Status { Unavailable, Current, Available }

    internal sealed record Result(Status State, Version? Version = null)
    {
        public string? UpdatePage => State == Status.Available ? $"{ReleasePage}/tag/v{Version}" : null;
    }

    internal static async Task<Result> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseEndpoint);
            request.Headers.UserAgent.ParseAdd("ArtVault");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new(Status.Unavailable);

            var installed = typeof(GitHubUpdateChecker).Assembly.GetName().Version!;
            return Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false), installed);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return new(Status.Unavailable); }
        catch (HttpRequestException) { return new(Status.Unavailable); }
    }

    internal static Result Parse(string json, Version installed)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var release = document.RootElement;
            var tag = release.GetProperty("tag_name").GetString();
            if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
                tag is null || !tag.StartsWith('v') ||
                !Version.TryParse(tag.AsSpan(1), out var latest) || latest.Build < 0 || latest.Revision != -1 ||
                tag != $"v{latest}")
                return new(Status.Unavailable);

            var installer = $"ArtVault-Setup-{latest}.exe";
            if (!release.GetProperty("assets").EnumerateArray().Any(asset =>
                    asset.GetProperty("name").GetString() == installer &&
                    asset.GetProperty("state").GetString() == "uploaded"))
                return new(Status.Unavailable);

            var current = new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
            return new(latest > current ? Status.Available : Status.Current, latest);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new(Status.Unavailable);
        }
    }
}
