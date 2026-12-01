using System.Text.Json;

namespace ArtVault.Infrastructure.Tests;

public sealed class HybridWindowMessageTests
{
    [Theory]
    [InlineData("{\"type\":\"window.maximizeToggle\"}", "window.maximizeToggle")]
    [InlineData("{\"type\":\"window.minimize\"}", "window.minimize")]
    [InlineData("{\"type\":\"window.close\"}", "window.close")]
    [InlineData("\"window.restore\"", "window.restore")]
    public void Parses_webview_window_messages(string json, string expected)
    {
        Assert.True(TryParseType(json, out var type));
        Assert.Equal(expected, type);
    }

    [Fact]
    public void Rejects_unknown_payload()
    {
        Assert.False(TryParseType("{\"foo\":1}", out _));
        Assert.False(TryParseType("null", out _));
    }

    /// <summary>Mirrors HybridMainWindow.TryReadMessageType JSON branch (no WebView2 args needed).</summary>
    private static bool TryParseType(string webMessageAsJson, out string? type)
    {
        type = null;
        try
        {
            using var doc = JsonDocument.Parse(webMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.String)
            {
                type = root.GetString();
                return !string.IsNullOrWhiteSpace(type);
            }

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("type", out var typeEl) &&
                typeEl.ValueKind == JsonValueKind.String)
            {
                type = typeEl.GetString();
                return !string.IsNullOrWhiteSpace(type);
            }
        }
        catch
        {
            return false;
        }

        return false;
    }
}
