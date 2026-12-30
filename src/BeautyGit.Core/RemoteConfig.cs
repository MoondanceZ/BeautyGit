namespace BeautyGit.Core;

public sealed record RemoteConfig
{
    public required string Name { get; init; }
    public required string Url { get; init; }
    public required string PushUrl { get; init; }
    public bool Multiple { get; init; }
    internal string OriginalUrls { get; init; } = "";
    internal string OriginalPush { get; init; } = "";
}

public sealed partial class Repository
{
    static string DisplayAddress(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "ssh" or "git"))
            return url;
        if (uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0)
            return url;
        return new UriBuilder(uri)
        {
            UserName = uri.Scheme == "ssh" ? uri.UserInfo.Split(':')[0] : "",
            Password = "",
            Query = "",
            Fragment = "",
        }
            .Uri
            .AbsoluteUri;
    }

    public async Task<RemoteConfig> GetRemote(string name)
    {
        var urls = await Git("config", "--local", "--null", "--get-all", "remote." + name + ".url");
        var push = await Optional("config", "--local", "--null", "--get-all", "remote." + name + ".pushurl") ?? "";
        var sources = urls.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var destinations = push.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return new()
        {
            Name = name,
            Url = DisplayAddress(sources.FirstOrDefault() ?? ""),
            PushUrl = DisplayAddress(destinations.FirstOrDefault() ?? ""),
            OriginalUrls = urls,
            OriginalPush = push,
            Multiple = sources.Length > 1 || destinations.Length > 1,
        };
    }

    public static string? RemoteAddressIssue(string url)
    {
        if (url.Length == 0 || url.StartsWith('-') || url.Any(char.IsControl) || System.Text.RegularExpressions.Regex.IsMatch(url, @"^[\w+.-]+::"))
            return "请填写有效的 Git 地址或本地仓库路径。";
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && url.Contains("://"))
        {
            if (uri.Scheme is not ("https" or "ssh" or "git" or "file" or "http"))
                return "请选择 HTTPS、SSH、Git 或本地文件地址。";
            if (url != DisplayAddress(url))
                return "请移除地址中的凭据或查询参数，使用本机 Git 的认证配置。";
        }
        return null;
    }

    static void ValidateUrl(string url)
    {
        if (RemoteAddressIssue(url) is { } issue)
            throw new ArgumentException(issue);
    }

    public async Task SaveRemote(RemoteConfig? original, string name, string url, string pushUrl = "", CancellationToken ct = default)
    {
        name = name.Trim();
        url = url.Trim();
        pushUrl = pushUrl.Trim();
        if (name.Length == 0 || name == "." || name.StartsWith('-') || (await Run(["check-ref-format", "refs/remotes/" + name + "/test"], ct: ct)).Code != 0)
            throw new ArgumentException("远程名称无效。");
        if (original != null && await GetRemote(original.Name) != original)
            throw new InvalidOperationException("远程仓库配置已变化，请重新打开窗口。");
        var changeUrl = original?.Url != url;
        var changePush = (original?.PushUrl ?? "") != pushUrl;
        if (original?.Multiple == true && (changeUrl || changePush))
            throw new InvalidOperationException("该远程仓库包含多个地址，请用 Git 分别维护。");
        if (changeUrl)
            ValidateUrl(url);
        if (changePush && pushUrl.Length > 0)
            ValidateUrl(pushUrl);
        if (name != original?.Name && Lines(await Git("remote")).Contains(name))
            throw new ArgumentException("远程仓库名称已存在。");
        if (original == null)
            await Git("remote", "add", "--", name, url);
        else
        {
            if (name != original.Name)
                await Git("remote", "rename", "--", original.Name, name);
            if (changeUrl)
                await Git("remote", "set-url", "--", name, url);
        }
        if (changePush)
        {
            if (pushUrl.Length > 0)
                await Git("remote", "set-url", "--push", "--", name, pushUrl);
            else
                await Git("config", "--local", "--unset-all", "remote." + name + ".pushurl");
        }
    }

    public async Task RemoveRemote(RemoteConfig expected, CancellationToken ct = default)
    {
        if (await GetRemote(expected.Name) != expected)
            throw new InvalidOperationException("远程仓库配置已变化，请重新确认。");
        (await Run(["remote", "remove", "--", expected.Name], ct: ct)).Require();
    }
}
