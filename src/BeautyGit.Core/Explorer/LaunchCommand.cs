using System.Security.Cryptography;
using System.Text;

namespace BeautyGit.Core;

public enum LaunchAction
{
    Activate,
    Open,
    Clone,
}

public sealed record LaunchCommand(LaunchAction Action, string Path)
{
    public static LaunchCommand ActivateOnly { get; } = new(LaunchAction.Activate, "");

    public static LaunchCommand? Parse(string[] args)
    {
        if (args.Length == 0)
            return null;
        if (args.Length >= 2)
        {
            var verb = args[0].Trim();
            if (verb.Equals("open", StringComparison.OrdinalIgnoreCase))
                return NormalizePath(args[1]) is { } openPath ? new(LaunchAction.Open, openPath) : null;
            if (verb.Equals("clone", StringComparison.OrdinalIgnoreCase))
                return NormalizePath(args[1]) is { } clonePath ? new(LaunchAction.Clone, clonePath) : null;
            return null;
        }
        return NormalizePath(args[0]) is { } dir && Directory.Exists(dir) ? new(LaunchAction.Open, dir) : null;
    }

    public static string? NormalizePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var cleaned = raw.Trim().Trim('"').Trim();
        if (cleaned.Length == 0)
            return null;
        // Explorer passes "\"D:\\\"" for a drive root, which CommandLineToArgvW turns into "D:\"".
        if (cleaned.Length == 2 && char.IsAsciiLetter(cleaned[0]) && cleaned[1] == ':')
            cleaned += System.IO.Path.DirectorySeparatorChar;
        try
        {
            var full = System.IO.Path.GetFullPath(cleaned);
            var root = System.IO.Path.GetPathRoot(full);
            if (root != null && full.Equals(root, StringComparison.OrdinalIgnoreCase))
                return full;
            return System.IO.Path.TrimEndingDirectorySeparator(full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    static string InstanceKey(string settingsPath)
    {
        var normalized = System.IO.Path.GetFullPath(settingsPath);
        var identity = $"{Environment.UserName}\n{normalized.ToLowerInvariant()}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant();
    }

    public static string PipeNameFor(string settingsPath) => "BeautyGit.Instance." + InstanceKey(settingsPath);

    public static string MutexNameFor(string settingsPath)
    {
        var key = InstanceKey(settingsPath);
        return OperatingSystem.IsWindows() ? @"Local\BeautyGit.Mutex." + key : "BeautyGit.Mutex." + key;
    }

    public static string? InferCloneFolderName(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        var text = url.Trim().Trim('"');
        var query = text.IndexOfAny(['?', '#']);
        if (query >= 0)
            text = text[..query];
        text = text.TrimEnd('/', '\\');
        if (text.Length == 0)
            return null;
        var split = text.LastIndexOfAny(['/', '\\', ':']);
        var name = split >= 0 ? text[(split + 1)..] : text;
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        name = name.Trim();
        if (name.Length == 0 || name is "." or "..")
            return null;
        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
            return null;
        return name;
    }

    public string Serialize() =>
        Action switch
        {
            LaunchAction.Activate => "activate\n\n",
            LaunchAction.Clone => $"clone\n{Path}\n",
            _ => $"open\n{Path}\n",
        };

    public static LaunchCommand? Deserialize(string? actionLine, string? pathLine)
    {
        if (string.IsNullOrWhiteSpace(actionLine))
            return null;
        var verb = actionLine.Trim().ToLowerInvariant();
        if (verb == "activate")
            return ActivateOnly;
        if (string.IsNullOrWhiteSpace(pathLine))
            return null;
        var action = verb switch
        {
            "open" => LaunchAction.Open,
            "clone" => LaunchAction.Clone,
            _ => (LaunchAction?)null,
        };
        if (action is not { } kind)
            return null;
        var normalized = NormalizePath(pathLine);
        return normalized == null ? null : new(kind, normalized);
    }
}
