namespace BeautyGit.Core;

public sealed record SubmoduleInfo(string Path, string Target, string? Head, bool Conflict)
{
    public string Url { get; init; } = "";

    // Keep the real value for freshness checks, even when its credentials are hidden.
    internal string OriginalUrl { get; init; } = "";
    public string Branch { get; init; } = "";
    public bool Dirty { get; init; }
    public bool Broken { get; init; }
    public bool CanUpdate => !Conflict && !Broken && !Dirty && Url.Length > 0;
}

public enum ModuleAction
{
    SetUrl,
    SetBranch,
    Move,
    Deinit,
    Remove,
}

public sealed partial class Repository
{
    public async Task<SubmoduleInfo[]?> ReadModuleSummary(CancellationToken token)
    {
        try
        {
            return await Submodules(token);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException)
        {
            // A malformed .gitmodules must not prevent opening the parent repository.
            return null;
        }
    }

    async Task<Dictionary<string, (string Url, string Branch)>> ModuleConfig(CancellationToken token)
    {
        var result = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        if (!File.Exists(CheckedFile(".gitmodules")))
            return result;
        var config = await Run(["config", "--null", "--no-includes", "--file", ".gitmodules", "--get-regexp", @"^submodule\..*\.(path|url|branch)$"], ct: token, log: false);
        if (config.Code == 1)
            return result;
        // The section name may contain dots and can differ from the checkout path.
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in config.Require().Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = entry.IndexOf('\n');
            if (i > 0)
                values[entry[..i]] = entry[(i + 1)..];
        }
        foreach (var (key, value) in values)
            if (key.EndsWith(".path", StringComparison.Ordinal))
                result[value] = (values.GetValueOrDefault(key[..^4] + "url", ""), values.GetValueOrDefault(key[..^4] + "branch", ""));
        return result;
    }

    public async Task<SubmoduleInfo[]> Submodules(CancellationToken token = default)
    {
        var settings = await ModuleConfig(token);
        var entries = new Dictionary<string, SubmoduleInfo>(StringComparer.Ordinal);
        // Only retain gitlinks. Do not buffer a second copy of the entire index.
        void ReadEntry(ReadOnlySpan<char> line)
        {
            if (!line.StartsWith("160000 ", StringComparison.Ordinal))
                return;
            var split = line.IndexOf('\t');
            var path = line[(split + 1)..].ToString();
            settings.TryGetValue(path, out var config);
            entries.TryAdd(
                path,
                new(path, line[7..(split - 2)].ToString(), null, line[split - 1] != '0')
                {
                    Url = DisplayAddress(config.Url ?? ""),
                    OriginalUrl = config.Url ?? "",
                    Branch = config.Branch ?? "",
                }
            );
        }
        (await Run(["ls-files", "--stage", "-z"], ct: token, stdoutLine: ReadEntry, nulDelimited: true)).Require();
        var modules = entries.Values.ToArray();
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 3 };
        await Parallel.ForEachAsync(Enumerable.Range(0, modules.Length), options, async (i, ct) =>
        {
            var item = modules[i];
            if (item.Conflict)
                return;
            try
            {
                var folder = CheckedPath(item.Path);
                if (!Path.Exists(Path.Combine(folder, ".git")))
                {
                    if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                        modules[i] = item with { Broken = true };
                    return;
                }
                var child = new Repository(folder, preload: preload);
                var raw = (
                    await child.Run(["status", "--porcelain=v2", "-z", "--branch", "--no-ahead-behind", "--untracked-files=normal", "--ignore-submodules=none"], ct: ct, log: false)
                ).Require();
                var state = ParseWorkspace(raw, true);
                modules[i] = item with { Head = state.Head, Dirty = state.Changes.Length != 0, Broken = state.Head == null };
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException)
            {
                modules[i] = item with { Broken = true };
            }
        });
        return modules;
    }

    static string ModuleUrl(string url)
    {
        url = url.Trim();
        ValidateUrl(url);
        return url;
    }

    string NewModulePath(string path)
    {
        path = path.Trim().Replace('\\', '/');
        if (path.StartsWith('-') || path.Contains('\n') || path.Contains('\r') || Path.Exists(CheckedFile(path)))
            throw new ArgumentException(Strings.SpecifyANewFolderInsideTheRepository);
        return path;
    }

    async Task CheckModuleFile(CancellationToken token)
    {
        CheckedFile(".gitmodules");
        if ((await Run(["status", "--porcelain=v1", "-z", "--", ".gitmodules"], ct: token)).Require().Split('\0', StringSplitOptions.RemoveEmptyEntries).Any(row => row[1] != ' '))
            throw new InvalidOperationException(Strings.ResolveUnstagedChangesInGitmodulesFirst);
    }

    async Task CheckModuleBranch(string value, CancellationToken token)
    {
        if (value.StartsWith('-') || value == "HEAD")
            throw new ArgumentException(Strings.EnterAValidBranchName);
        if (value is not ("" or "."))
            (await Run(["check-ref-format", "refs/heads/" + value], ct: token)).Require();
    }

    public async Task AddSubmodule(string url, string path, CancellationToken token = default, string branch = "")
    {
        await CheckModuleFile(token);
        branch = branch.Trim();
        await CheckModuleBranch(branch, token);
        string[] options = branch.Length == 0 ? [] : ["--branch", branch];
        (await Run(["submodule", "add", .. options, "--", ModuleUrl(url), NewModulePath(path)], ct: token)).Require();
    }

    async Task CheckModules(IReadOnlyList<SubmoduleInfo> expected, CancellationToken token)
    {
        var current = (await Submodules(token)).ToHashSet();
        if (expected.Count == 0 || expected.Any(item => item.Conflict || item.Broken || !current.Contains(item)))
            throw new InvalidOperationException(Strings.SubmoduleUnavailableConflictedOrChangedRefreshAnd);
    }

    public Task UpdateSubmodule(SubmoduleInfo expected, bool sync, CancellationToken token = default) => UpdateSubmodules([expected], sync, token: token);

    public async Task UpdateSubmodules(IReadOnlyList<SubmoduleInfo> expected, bool sync = false, bool recursive = false, bool remote = false, CancellationToken token = default)
    {
        await CheckModules(expected, token);
        foreach (var item in expected)
        {
            if (item.Url.Length == 0 || sync && item.Head == null)
                throw new InvalidOperationException(Strings.CheckTheURLAndInitializationOf(item.Path));
            if (!sync && item.Dirty)
                throw new InvalidOperationException(Strings.HasUncommittedChangesResolveThemFirst(item.Path));
        }
        List<string> args = ["submodule", sync ? "sync" : "update"];
        if (!sync)
        {
            args.AddRange(["--init", "--checkout"]);
            if (remote)
                args.Add("--remote");
        }
        if (recursive)
            args.Add("--recursive");
        args.Add("--");
        args.AddRange(expected.Select(m => m.Path));
        (await Run([.. args], ct: token)).Require();
    }

    public async Task ManageSubmodule(SubmoduleInfo expected, ModuleAction action, string value = "", CancellationToken token = default)
    {
        await CheckModules([expected], token);
        var path = expected.Path;
        value = value.Trim();
        if (action == ModuleAction.SetUrl)
        {
            (await Run(["submodule", "set-url", "--", path, ModuleUrl(value)], ct: token)).Require();
            return;
        }
        if (action == ModuleAction.SetBranch)
        {
            await CheckModuleBranch(value, token);
            string[] branch = value == "" ? ["--default"] : ["--branch", value];
            (await Run(["submodule", "set-branch", .. branch, "--", path], ct: token)).Require();
            return;
        }

        if (action is ModuleAction.Remove or ModuleAction.Move)
            await CheckModuleFile(token);
        if (expected.Head != null)
        {
            var folder = CheckedPath(path);
            var child = await Open(folder, token);
            if (
                !Projects.Paths.Equals(child.Root, folder)
                || expected.Head != expected.Target
                || expected.Dirty
                || (await child.Run(["status", "--porcelain=v1", "-z", "--untracked-files=normal", "--ignored", "--ignore-submodules=none"], ct: token)).Require().Length != 0
            )
                throw new InvalidOperationException(Strings.ReviewTheSubmoduleVersionAndAnyChanges);
        }
        string[] command = action switch
        {
            ModuleAction.Move when expected.Head != null => ["mv", "--", path, NewModulePath(value)],
            ModuleAction.Deinit when expected.Head != null => ["submodule", "deinit", "--", path],
            ModuleAction.Remove => ["rm", "--", path],
            _ => throw new InvalidOperationException(Strings.ThisSubmoduleDoesNotSupportThisOperation),
        };
        (await Run(command, ct: token)).Require();
    }
}
