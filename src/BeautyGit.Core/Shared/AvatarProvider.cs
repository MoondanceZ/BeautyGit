using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BeautyGit.Core;

public enum AvatarSource
{
    None,
    Default,
    Custom,
}

public enum AvatarStyle
{
    Initials,
    MonsterId,
    Wavatar,
    Identicon,
    Retro,
    Robohash,
}

public sealed record AvatarProvider(AvatarSource Source, AvatarStyle Style = AvatarStyle.Initials, string CustomUrls = "")
{
    static readonly Regex Placeholders = new(@"\{([a-zA-Z0-9]+)\}");
    const string GitHubMail = "@users.noreply.github.com";

    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static void Validate(string templates) => Custom(templates, "Sample Author", "author@example.invalid");

    static Uri[] Custom(string templates, string name, string mail)
    {
        var urls = templates.Split([';', '\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (urls.Length == 0)
            throw new ArgumentException(Strings.EnterACustomAvatarURL);
        string Expand(Match match) =>
            match.Groups[1].Value.ToLowerInvariant() switch
            {
                "name" => Uri.EscapeDataString(name),
                "email" => Uri.EscapeDataString(mail),
                "sha256" => Hash(mail),
                // Legacy avatar providers use these formats as lookup keys.
                "sha1" => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(mail))),
                "md5" => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(mail))),
                "imagesize" => "96",
                _ => throw new ArgumentException(Strings.UnsupportedAvatarVariable + match.Value),
            };
        var result = new List<Uri>();
        foreach (var template in urls)
        {
            // The server is selected by the user. A commit may only supply data in the path or query.
            if (
                !template.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || template.Contains('\\')
                || template.Split(['/', '?'], StringSplitOptions.None)[2].Contains('{')
            )
                throw new ArgumentException(Strings.UseHTTPSVariablesAreAllowedOnlyIn);
            var expanded = Placeholders.Replace(template, Expand);
            if (
                expanded.Contains('{')
                || expanded.Contains('}')
                || !Uri.TryCreate(expanded, UriKind.Absolute, out var url)
                || url.Scheme != Uri.UriSchemeHttps
                || url.Host.Length == 0
                || url.UserInfo.Length != 0
                || url.Fragment.Length != 0
            )
                throw new ArgumentException(Strings.CheckTheAvatarURLRemoveCredentialsAnd);
            result.Add(url);
        }
        return result.ToArray();
    }

    public Uri[] Addresses(string name, string mail)
    {
        if (Source == AvatarSource.None)
            return [];
        var address = mail.Trim().ToLowerInvariant();
        var at = address.IndexOf('@');
        if (at <= 0 || at == address.Length - 1 || at != address.LastIndexOf('@') || address.Any(char.IsWhiteSpace))
            return [];
        if (Source == AvatarSource.Custom)
            return Custom(CustomUrls, name, address);
        if (address.EndsWith(GitHubMail, StringComparison.Ordinal))
        {
            var login = address[..at];
            var plus = login.IndexOf('+');
            if (plus > 0 && login[..plus].All(char.IsAsciiDigit))
                return [new Uri($"https://avatars.githubusercontent.com/u/{login[..plus]}?s=96")];
            if (login.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                return [new Uri($"https://avatars.githubusercontent.com/{login}?s=96")];
        }
        var fallback = Style == AvatarStyle.Initials ? "404" : Style.ToString().ToLowerInvariant();
        return [new Uri($"https://gravatar.com/avatar/{Hash(address)}?s=96&d={fallback}&r=g")];
    }
}
