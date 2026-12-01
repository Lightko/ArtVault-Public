namespace ArtVault.Application.Localization;

/// <summary>RU/EN plural forms for counts — mirrors Web Intl.PluralRules categories.</summary>
public static class CountPlural
{
    public static string Category(string language, long count)
    {
        var n = Math.Abs(count);
        if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase))
            return n == 1 ? "one" : "other";

        var mod10 = n % 10;
        var mod100 = n % 100;
        if (mod10 == 1 && mod100 != 11) return "one";
        if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14) return "few";
        return "many";
    }

    public static string Format(string language, string kind, long count)
    {
        var cat = Category(language, count);
        var key = $"plural.{kind}.{cat}";
        var other = $"plural.{kind}.other";
        var template = NativeUiStrings.T(key, language);
        if (template == key)
            template = NativeUiStrings.T(other, language);
        return template.Replace("{count}", count.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
