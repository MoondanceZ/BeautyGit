using System.Globalization;

namespace BeautyGit.Core;

/// <summary>Display language is independent of Git's process environment and data formats.</summary>
public static class UiLocale
{
    public const string SystemDefault = "system",
        English = "en",
        Simplified = "zh-Hans",
        Traditional = "zh-Hant";

    public static string NativeName(string language) =>
        language switch
        {
            Simplified => "简体中文",
            Traditional => "繁體中文",
            _ => "English",
        };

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
    static readonly AsyncLocal<string?> pinned = new();
    public static string Current => pinned.Value ?? active;

    // A background prompt can span Git commands and a sensitive-file review.
    // A simultaneous language preview must not mix languages within that request.
    internal static IDisposable Pin(string language)
    {
        var scope = new LanguageScope(pinned.Value);
        pinned.Value = language;
        return scope;
    }

    sealed class LanguageScope(string? previous) : IDisposable
    {
        public void Dispose() => pinned.Value = previous;
    }

    public static void Use(string? preference) => active = Resolve(preference, CultureInfo.CurrentUICulture.Name);

    internal static string Text(string english, string simplified, string traditional) =>
        Current switch
        {
            Simplified => simplified,
            Traditional => traditional,
            _ => english,
        };
}
