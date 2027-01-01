using System.Globalization;

namespace BeautyGit.Core;

/// <summary>Display language is independent of Git's process environment, data formats and AI output language.</summary>
public static class UiLocale
{
    public const string SystemDefault = "system",
        English = "en",
        Simplified = "zh-Hans",
        Traditional = "zh-Hant";

    public static string Normalize(string? value) =>
        value switch
        {
            SystemDefault or null or "" => SystemDefault,
            English or Simplified or Traditional => value,
            _ => English,
        };

    public static string Resolve(string? preference, string? culture)
    {
        var mode = Normalize(preference);
        if (mode != SystemDefault)
            return mode;
        if (string.IsNullOrEmpty(culture))
            return English;
        var tags = culture.Split('-', '_');
        if (!tags[0].Equals("zh", StringComparison.OrdinalIgnoreCase))
            return English;
        foreach (var tag in tags.Skip(1))
        {
            if (tag.Length == 1)
                break;
            switch (tag.ToUpperInvariant())
            {
                case "HANT":
                case "CHT":
                case "TW":
                case "HK":
                case "MO":
                    return Traditional;
                case "HANS":
                case "CHS":
                case "CN":
                case "SG":
                    return Simplified;
            }
        }
        return Simplified;
    }

    static volatile string active = Resolve(SystemDefault, CultureInfo.CurrentUICulture.Name);
    public static string Current => active;

    public static void Use(string? preference) => active = Resolve(preference, CultureInfo.CurrentUICulture.Name);

    internal static string Text(string english, string simplified, string traditional) =>
        active switch
        {
            Simplified => simplified,
            Traditional => traditional,
            _ => english,
        };
}
