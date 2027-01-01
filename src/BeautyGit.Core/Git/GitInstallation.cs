namespace BeautyGit.Core;

/// <summary>One Git installation for all BeautyGit operations, including cloning and conflict previews.</summary>
public static class GitInstallation
{
    static string FileName => OperatingSystem.IsWindows() ? "git.exe" : "git";
    public static string Executable { get; private set; } = Discover();

    public static string Discover()
    {
        foreach (var item in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var directory = item.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory))
                continue;
            var path = Path.Combine(directory, FileName);
            if (File.Exists(path))
                return path;
        }
        return FileName;
    }

    public static string Resolve(string path)
    {
        path = path.Trim().Trim('"');
        if (path.Length == 0)
            return Discover();
        if (!Path.IsPathFullyQualified(path) || !Path.GetFileName(path).Equals(FileName, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new ArgumentException(Strings.EnterAValidAbsolutePathToOr(FileName));
        return Path.GetFullPath(path);
    }

    public static void Use(string path) => Executable = Resolve(path);

    public static async Task<string> Version(string path, CancellationToken ct = default)
    {
        var result = await Runner.Run(Environment.CurrentDirectory, Resolve(path), ["--version"], ct: ct, timeoutSeconds: 10);
        var text = result.Require().Trim();
        if (!text.StartsWith("git version ", StringComparison.Ordinal))
            throw new InvalidOperationException(Strings.NoValidGitVersionDetected);
        return text[12..];
    }
}
