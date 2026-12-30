using System.Net;
using System.Text.Json;

namespace BeautyGit.Core;

public sealed record ReleaseUpdate(string Tag, bool IsNewer, string? InstallerUrl, string? PortableUrl)
{
    public string ReleaseUrl => ReleaseChecker.ReleasesUrl + "/tag/" + Tag;
}

public sealed class ReleaseChecker(HttpClient? client = null)
{
    const string Project = "MoondanceZ/BeautyGit";
    public const string RepositoryUrl = "https://github.com/" + Project;
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    const string LatestUrl = "https://api.github.com/repos/" + Project + "/releases/latest";

    static readonly HttpClient GitHub = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 1024 * 1024,
    };

    // The release workflow accepts three or four numeric components. Treat a
    // missing revision as zero so that v1.2.3.0 and v1.2.3 compare equally.
    static Version NumericVersion(string number)
    {
        if (number.Any(c => !char.IsAsciiDigit(c) && c != '.') || !Version.TryParse(number, out var version) || version.Build < 0)
            throw new InvalidDataException("版本号格式无法识别，请查看发布页。");
        return new Version(version.Major, version.Minor, version.Build, Math.Max(0, version.Revision));
    }

    static string? Text(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public async Task<ReleaseUpdate?> Check(string installedVersion, CancellationToken token = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestUrl);
        request.Headers.UserAgent.ParseAdd("BeautyGit");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await (client ?? GitHub).SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
            throw new HttpRequestException("GitHub 暂时限制了访问，请稍后重试。", null, response.StatusCode);
        response.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        var release = json.RootElement;
        if (release.ValueKind != JsonValueKind.Object || !release.TryGetProperty("draft", out var draft) || !release.TryGetProperty("prerelease", out var preview))
            throw new InvalidDataException("GitHub 返回的版本信息不完整。");
        if (draft.ValueKind != JsonValueKind.False || preview.ValueKind != JsonValueKind.False)
            return null;
        var tag = Text(release, "tag_name");
        if (tag == null || !tag.StartsWith('v'))
            throw new InvalidDataException("无法识别发布标签，请查看发布页。");
        var number = tag[1..];
        var latest = NumericVersion(number);
        var local = installedVersion.Split('+', 2)[0].Split('-', 2);
        var current = NumericVersion(local[0].StartsWith('v') ? local[0][1..] : local[0]);
        var newer = latest > current || latest == current && local.Length == 2;

        // Only open the exact files produced by release-msi.yml for this tag.
        string? Asset(string extension)
        {
            if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return null;
            var name = $"BeautyGit-{number}-win-x64.{extension}";
            var url = $"{ReleasesUrl}/download/{tag}/{name}";
            foreach (var asset in assets.EnumerateArray())
                if (Text(asset, "name") == name && Text(asset, "state") == "uploaded" && Text(asset, "browser_download_url") == url)
                    return url;
            return null;
        }

        return new(tag, newer, Asset("msi"), Asset("zip"));
    }
}
