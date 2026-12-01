namespace ArtVault.Presentation.Helpers;

using System.Windows.Media;

public static class MediaColorHelper
{
    public static Brush ParseGameColor(string? color, Brush fallback)
    {
        if (string.IsNullOrWhiteSpace(color)) return fallback;
        color = color.Trim();
        if (color.StartsWith('#') && color.Length is 7 or 9)
        {
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(color)!;
                return new SolidColorBrush(c);
            }
            catch
            {
                return fallback;
            }
        }

        return fallback;
    }
}
