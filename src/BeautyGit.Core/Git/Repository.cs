using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BeautyGit.Core;

public sealed record GitCommandEntry(string Root, DateTime CompletedAt, TimeSpan Duration, int ExitCode, string Name, string Options);

public sealed partial class Repository
{
    public string Root { get; }
    public string Name => Path.GetFileName(Root);
    public Action<string>? Record { get; set; }
    public event Action<GitCommandEntry>? CommandLogged;
    public bool IgnoreCrAtEol { get; set; }

    // Only display commands use PreviewFlags. Histogram diff produces valid exact patches so partial staging shares it.
    internal const string DiffAlgorithmFlag = "--diff-algorithm=histogram";
    string[] PreviewFlags => IgnoreCrAtEol ? ["--ignore-cr-at-eol"] : [];
    readonly string gitDirectory;
    public string CommonDirectory { get; }
    internal bool IsLinkedWorktree => File.Exists(Path.Combine(gitDirectory, "commondir"));
    readonly bool preload;

    private Repository(string root, string? metadata = null, bool preload = false, string? commonDirectory = null)
    {
        this.preload = preload;
        Root = root;
        gitDirectory = metadata ?? Path.Combine(root, ".git");
        CommonDirectory = commonDirectory ?? gitDirectory;
    }

    public static async Task<Repository> Open(string path, CancellationToken ct = default)
    {
        var dir = Path.GetFullPath(path.Trim().Trim('"'));
        if (!Directory.Exists(dir))
            throw new DirectoryNotFoundException(Strings.FolderNotFound(dir));
        var paths = Lines((await new Repository(dir).Run(["rev-parse", "--show-toplevel", "--absolute-git-dir", "--git-common-dir"], ct: ct)).Require());
        return new Repository(Path.GetFullPath(paths[0]), Path.GetFullPath(paths[1]), commonDirectory: Path.GetFullPath(paths[2], dir));
    }

    public static async Task<Repository> Init(string path)
    {
        var dir = Directory.CreateDirectory(Path.GetFullPath(path)).FullName;
        if (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")))
            throw new InvalidOperationException(Strings.RepositoryAlreadyExistsOpenItDirectly);
        await new Repository(dir).Git("init", "--initial-branch=main");
        return await Open(dir);
    }

    public static async Task<Repository> Clone(string url, string destination, CancellationToken ct, string? branch = null)
    {
        var dir = Path.GetFullPath(destination);
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException(Strings.EnterARepositoryURL);
        string[] selection = string.IsNullOrWhiteSpace(branch) ? [] : ["--branch", branch.Trim()];
        (
            await Runner.Run(
                Environment.CurrentDirectory,
                GitInstallation.Executable,
                ["clone", .. selection, "--", url.Trim(), dir],
                ct: ct,
                timeoutSeconds: 900,
                invariantOutput: true
            )
        ).Require();
        return await Open(dir, ct);
    }

    internal async Task<CommandResult> Run(
        string[] args,
        string? stdin = null,
        CancellationToken ct = default,
        string? todo = null,
        string? indexFile = null,
        bool literalPaths = true,
        bool log = true,
        bool background = false,
        Action<ReadOnlySpan<char>>? stdoutLine = null,
        bool nulDelimited = false
    )
    {
        string[] paths = literalPaths ? ["--literal-pathspecs"] : [];
        var started = Stopwatch.GetTimestamp();
        var read =
            args
                is ["status" or "rev-parse" or "rev-list" or "ls-tree" or "ls-files" or "for-each-ref" or "cat-file", ..]
                    or ["config", "--show-scope", "--null", "--get-regexp", ..]
                    or ["remote"]
                    or ["worktree", "list", ..]
                    or ["stash", "list", ..]
            || args is ["log" or "show" or "diff", ..] && !Array.Exists(args, a => a.StartsWith("--output", StringComparison.Ordinal));
        var r = await Runner.Run(
            Root,
            GitInstallation.Executable,
            ["--no-pager", .. paths, "-c", "core.quotepath=false", "-c", "color.ui=false", .. args],
            stdin,
            ct,
            300,
            keepCommitMessage: args is ["rebase", "--continue"] or ["rebase", "--skip"] || todo != null,
            rebaseTodoFile: todo,
            indexFile: indexFile,
            invariantOutput: args is ["push", "--porcelain", ..] or ["pull", ..],
            background: preload || background,
            localOnly: preload || background && args[0] is "show" or "log" or "commit-graph",
            stdoutSpan: stdoutLine,
            repositoryRead: read,
            nulDelimited: nulDelimited
        );
        if (log && (CommandLogged != null || Record != null))
        {
            var elapsed = Stopwatch.GetElapsedTime(started);
            var now = DateTime.Now;
            // Keep positional values, pathspecs, stdin and command output out of the log.
            var options = string.Join(' ', args.Skip(1).TakeWhile(x => x != "--").Where(x => x.StartsWith('-')));
            CommandLogged?.Invoke(new(Root, now, elapsed, r.Code, args[0], options));
            Record?.Invoke($"{now:HH:mm:ss}   {r.Code, 3}   git {args[0]} {options}");
        }
        return r;
    }

    internal async Task<string> Git(params string[] args) => (await Run(args)).Require();

    private async Task<string?> Optional(params string[] args)
    {
        var result = await Run(args);
        return result.Code == 0 ? result.Output.TrimEnd('\r', '\n') : null;
    }

    private static string[] Lines(string s) => s.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    public WorkspaceWatch WatchWorkspace() => new(Root, gitDirectory);

    public async Task<Change[]> ReadChanges(CancellationToken ct = default, bool log = true) =>
        ParseStatus((await Run(["status", "--porcelain=v1", "-z", "--untracked-files=all"], ct: ct, log: log)).Require());

    // Use a separate command context so speculative reads never prompt for
    // credentials, fetch missing objects or change how foreground commands run.
    public Task<Snapshot> Preload(CancellationToken ct) => new Repository(Root, gitDirectory, preload: true, commonDirectory: CommonDirectory).Load(ct);

    public Repository LocalReader(bool ignoreCrAtEol) => new(Root, gitDirectory, preload: true) { IgnoreCrAtEol = ignoreCrAtEol };

    public Task<Snapshot> Load() => Load(CancellationToken.None);

    public Task<Snapshot> Load(CancellationToken ct) => ReadSnapshot(null, ct);

    // Only for a watcher-confirmed change to heads, tags or remote refs. A
    // background read is local-only, including in a partial clone.
    public Task<Snapshot> ReloadReferences(Snapshot previous, CancellationToken ct = default, bool background = false) =>
        (background ? new Repository(Root, gitDirectory, preload: true, commonDirectory: CommonDirectory) : this).ReadSnapshot(previous, ct);

    async Task<Snapshot> ReadSnapshot(Snapshot? previous, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // History can walk many references before yielding its first page.
        var history = History(ct: ct);
        var status = ReadWorkspace(ct, lightweight: false);
        var remote = previous == null ? ReadRemoteNames(ct) : Task.FromResult(previous.Remotes);
        var refs = Run(
            [
                "for-each-ref",
                "--format=%(refname)%09%(symref)%09%(objectname)%09%(upstream)%09%(upstream:remotename)%09%(upstream:remoteref)%09%(upstream:trackshort)%09%(worktreepath)",
                "refs/heads",
                "refs/tags",
                "refs/remotes",
                "refs/stash",
            ],
            ct: ct
        );
        // The reflog is just a hint for parallelism. Always check Git's ref
        // listing as well, including packed refs, worktrees and reftable.
        var stashes =
            previous != null ? Task.FromResult(previous.Stashes)
            : File.Exists(Path.Combine(gitDirectory, "logs", "refs", "stash")) ? ReadStashes(ct)
            : null;
        var modules =
            File.Exists(Path.Combine(Root, ".gitmodules")) || Directory.Exists(Path.Combine(gitDirectory, "modules")) || previous?.Submodules is { Length: > 0 }
                ? ReadModuleSummary(ct)
                : null;
        var trees = Directory.Exists(Path.Combine(gitDirectory, "worktrees")) || IsLinkedWorktree ? ReadWorktreeSummary(ct) : null;
        var config = previous == null ? ReadConfiguration(ct) : Task.FromResult((previous.LocalConfig, previous.InheritedConfig, previous.EffectiveConfig, previous.Tools));
        await Task.WhenAll((Task)status, remote, refs, stashes ?? Task.CompletedTask, config, history, trees ?? Task.CompletedTask, modules ?? Task.CompletedTask);
        var (localConfig, inherited, effective, tools) = await config;
        var locals = new Dictionary<string, LocalRef>(StringComparer.Ordinal);
        var remotes = await remote;
        var remoteRefs = new List<(string Name, string Tip)>();
        List<string> tags = [];
        var references = (await refs).Require();
        Span<Range> fields = stackalloc Range[8];
        foreach (var line in references.AsSpan().EnumerateLines())
        {
            if (line.IsEmpty)
                continue;
            var count = line.Split(fields, '\t');
            var name = line[fields[0]];
            if (name is "refs/stash")
            {
                stashes ??= ReadStashes(ct);
                continue;
            }
            if (name.StartsWith("refs/tags/"))
                tags.Add(name[10..].ToString());
            else if (count >= 3 && name.StartsWith("refs/remotes/"))
            {
                if (line[fields[1]].IsEmpty)
                    remoteRefs.Add((name[13..].ToString(), line[fields[2]].ToString()));
            }
            else if (count == 8 && name.StartsWith("refs/heads/"))
                locals.Add(
                    name[11..].ToString(),
                    new(
                        line[fields[3]].ToString(),
                        line[fields[4]].ToString(),
                        line[fields[5]].ToString(),
                        line[fields[6]] is "<",
                        line[fields[7]].ToString(),
                        line[fields[2]].ToString()
                    )
                );
        }
        // Compare digit runs numerically (v1.10 before v1.9), without reordering branches.
        tags.Sort(
            static (left, right) =>
            {
                var order = CultureInfo.InvariantCulture.CompareInfo.Compare(right, left, CompareOptions.NumericOrdering);
                return order != 0 ? order : string.CompareOrdinal(right, left);
            }
        );
        var state = await status;
        var rebase = ReadRebase();
        var current = state.Branch ?? rebase?.Branch ?? "HEAD";
        // includeIf.onbranch can change the effective settings on checkout.
        if (previous != null && current != previous.Branch)
            return await Load(ct);
        return new Snapshot(
            current,
            state.Head,
            state.Upstream,
            state.Ahead,
            state.Behind,
            state.Changes,
            [.. locals.Keys],
            remotes,
            [.. tags],
            stashes == null ? [] : await stashes,
            await history,
            File.Exists(Path.Combine(gitDirectory, "MERGE_HEAD")),
            effective.UserName ?? "",
            effective.Email ?? "",
            rebase
        )
        {
            LocalConfig = localConfig,
            InheritedConfig = inherited,
            EffectiveConfig = effective,
            StagedVersion = state.StagedVersion,
            Tools = tools,
            LocalRefs = locals,
            RemoteTrees = RemoteTree.Build(remotes, remoteRefs),
            Submodules = modules == null ? [] : await modules,
            Worktrees = trees == null ? [new(Root, state.Branch ?? "", state.Head ?? "", true, true, false, false)] : await trees,
            Pending = ReadPendingCommit(),
        };
    }

    async Task<string[]> ReadRemoteNames(CancellationToken ct) => Lines((await Run(["remote"], ct: ct)).Require());

    public static Change[] ParseStatus(string raw)
    {
        var text = raw.AsSpan();
        var records = text.Split('\0');
        List<Change> result = [];
        while (records.MoveNext())
        {
            var row = text[records.Current];
            if (row.Length < 4)
                continue;
            string? orig = null;
            if (row[0] is 'R' or 'C' || row[1] is 'R' or 'C')
            {
                if (!records.MoveNext() || text[records.Current].IsEmpty)
                    throw new InvalidDataException(Strings.IncompleteGitFileStatus);
                orig = text[records.Current].ToString();
            }
            result.Add(new(row[3..].ToString(), row[0], row[1], orig));
        }
        return result.ToArray();
    }

    public const int HistoryPageSize = 75;
    static readonly string[] HistoryFormat =
    [
        "--decorate=full",
        "--decorate-refs-exclude=refs/remotes/*/HEAD",
        "--no-show-signature",
        "--format=%H%x00%P%x00%an%x00%ae%x00%at%x00%D%x00%s",
    ];
    static readonly string[] HistoryArgs = ["log", "--exclude=refs/stash", "--all", "--date-order", .. HistoryFormat];

    static Revision ReadRevision(ReadOnlySpan<char> text, ReadOnlySpan<Range> fields)
    {
        var parents = text[fields[1]];
        var ids =
            parents.IsEmpty ? []
            : parents.Contains(' ') ? parents.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : [parents.ToString()];
        var when = DateTimeOffset.FromUnixTimeSeconds(long.Parse(text[fields[4]], CultureInfo.InvariantCulture)).ToLocalTime();
        return new(text[fields[0]].ToString(), ids, text[fields[2]].ToString(), text[fields[3]].ToString(), when, text[fields[5]].ToString(), text[fields[6]].ToString());
    }

    public async Task<Revision[]> History(int skip = 0, string? path = null, string? query = null, int count = HistoryPageSize, CancellationToken ct = default, bool follow = true)
    {
        List<string> args = [.. HistoryArgs, "-z", "-n", count.ToString(), $"--skip={skip}"];
        if (!string.IsNullOrEmpty(query))
            args.AddRange(["--fixed-strings", "-i", "--grep=" + query]);
        if (path != null)
            args.AddRange(follow ? ["--follow", "--", path] : ["--", path]);
        return ParseHistory((await Run([.. args], ct: ct)).Require());
    }

    // Stop blame at HEAD. Its original line number maps an editor row past local insertions/deletions
    // without walking history twice or writing the unsaved buffer to the working tree.
    public async Task<int?> CommittedLine(string head, string path, int line, string contents, CancellationToken ct = default)
    {
        WorkPath(path);
        CommitId(head);
        if (line < 1)
            throw new ArgumentOutOfRangeException(nameof(line));
        if (contents.Length == 0 || contents.EndsWith('\n') && line == contents.AsSpan().Count('\n') + 1)
            return null;
        var result = await Run(["blame", "--incremental", "--contents", "-", "-L", $"{line},{line}", "^" + head, "--", path], contents, ct, log: false);
        var output = result.Require();
        var end = output.IndexOf('\n');
        var header = output.AsSpan(0, end < 0 ? output.Length : end);
        Span<Range> fields = stackalloc Range[4];
        if (header.Split(fields, ' ') != 4 || !int.TryParse(header[fields[1]], out var original))
            throw new InvalidOperationException(Strings.CannotLocateTheCommitForThisLine);
        var id = header[fields[0]];
        if (id.IndexOfAnyExcept('0') < 0)
            return null;
        if (!id.SequenceEqual(head))
            throw new InvalidOperationException(Strings.CurrentCommitChangedRefreshAndTryAgain);
        return original;
    }

    public async Task<Revision[]> LineHistory(string head, string path, int line, int skip = 0, int count = HistoryPageSize, CancellationToken ct = default)
    {
        WorkPath(path);
        if (line < 1)
            throw new ArgumentOutOfRangeException(nameof(line));
        var result = await Run(
            [
                "log",
                "--no-patch",
                "--no-ext-diff",
                "--no-textconv",
                .. HistoryFormat,
                "-z",
                "-n",
                count.ToString(),
                $"--skip={skip}",
                "-L",
                $"{line},{line}:{path}",
                CommitId(head),
                "--",
            ],
            ct: ct
        );
        return ParseHistory(result.Require());
    }

    static Revision[] ParseHistory(ReadOnlySpan<char> text)
    {
        Span<Range> fields = stackalloc Range[7];
        var field = 0;
        List<Revision> log = [];
        foreach (var range in text.Split('\0'))
        {
            fields[field++] = range;
            if (field != fields.Length)
                continue;
            log.Add(ReadRevision(text, fields));
            field = 0;
        }
        return log.ToArray();
    }

    public async Task<Revision[]> AdjacentHistory(int offset, Revision[] loaded, bool newer, CancellationToken ct = default, int pages = 1)
    {
        if (loaded.Length == 0 || newer && offset == 0)
            return [];
        var count = HistoryPageSize * Math.Clamp(pages, 1, 8);
        if (newer)
            count = Math.Min(count, offset);
        // Verify the shared row before joining two pages. The refs may have moved outside the app.
        var skip = newer ? offset - count : offset + loaded.Length - 1;
        var page = await History(skip, count: count + 1, ct: ct);
        if (newer ? page.Length != count + 1 || page[^1].Id != loaded[0].Id : page.Length == 0 || page[0].Id != loaded[^1].Id)
            throw new InvalidOperationException(Strings.HistoryChangedPressF5ToRefresh);
        return newer ? page[..^1] : page[1..];
    }

    public static string BranchReference(string name, bool remote) => (remote ? "refs/remotes/" : "refs/heads/") + name;

    public async Task<(Revision[] Items, int Offset, int Index)> LocateBranch(string name, Revision[] loaded, int offset, CancellationToken ct = default, bool remote = false)
    {
        var tip = (await Run(["rev-parse", "--verify", BranchReference(name, remote) + "^{commit}"], ct: ct)).Require().Trim();
        return await LocateCommit(tip, loaded, offset, ct);
    }

    public async Task<(Revision[] Items, int Offset, int Index)> LocateCommit(string tip, Revision[] loaded, int offset, CancellationToken ct = default)
    {
        CommitId(tip);
        var local = Array.FindIndex(loaded, r => r.Id == tip);
        if (local >= 0)
            return (loaded, offset, local);
        // One ordered walk for the IDs. A fixed-size ring retains just the
        // target page, including the rows before a hit at a batch boundary.
        var window = new char[HistoryPageSize * tip.Length];
        int seen = 0,
            start = -1,
            found = -1;
        void Accept(ReadOnlySpan<char> line)
        {
            if (line.IsEmpty || start >= 0 && seen - start == HistoryPageSize)
                return;
            if (line.Length != tip.Length)
                throw new InvalidDataException(Strings.GitReturnedAnInvalidCommitID);
            line.CopyTo(window.AsSpan(seen % HistoryPageSize * tip.Length));
            if (found < 0 && line.SequenceEqual(tip))
            {
                found = seen;
                start = Math.Max(0, seen - HistoryPageSize / 2);
            }
            seen++;
        }
        // Bound speculative output on very large repositories. Materializing
        // the selected IDs with --no-walk avoids traversing --skip a second time.
        for (var batch = 131072; ; batch = 524288)
        {
            var prior = seen;
            (await Run(["rev-list", "--exclude=refs/stash", "--all", "--date-order", "-n", batch.ToString(), $"--skip={prior}"], ct: ct, stdoutLine: Accept)).Require();
            if (seen - prior < batch || found >= 0 && seen - start == HistoryPageSize)
                break;
        }
        if (found >= 0)
        {
            var ids = new string[seen - start];
            for (var i = 0; i < ids.Length; i++)
                ids[i] = CommitId(new string(window, (start + i) % HistoryPageSize * tip.Length, tip.Length));
            var page = ParseHistory((await Run(["log", "--no-walk=unsorted", .. HistoryFormat, "-z", .. ids, "--"], ct: ct)).Require());
            if (page.Length == ids.Length && page.Select(row => row.Id).SequenceEqual(ids))
                return (page, start, found - start);
        }
        throw new InvalidOperationException(Strings.CommitNotFoundRefreshAndTryAgain);
    }

    static string[] DetailArguments(string format, string[] hashes) =>
        [
            "show",
            "--no-walk=unsorted",
            "--no-ext-diff",
            "--no-textconv",
            "--no-notes",
            "--no-show-signature",
            "--format=" + format,
            "--diff-merges=first-parent",
            "--raw",
            "--numstat",
            "-z",
            "-M",
            .. hashes,
            "--",
        ];

    public async Task<CommitDetail> Detail(string hash, CancellationToken ct = default) => CommitDetail.Parse((await Run(DetailArguments("%b%x00", [hash]), ct: ct)).Require());

    // One local Git process for a small group of neighboring commits. Keep association
    // by full object ID even if Git changes the output order or skips a duplicate.
    public async Task<Dictionary<string, CommitDetail>> NeighborDetails(string[] hashes, CancellationToken ct = default)
    {
        if (hashes.Length == 0)
            return [];
        if (hashes.Length > 8)
            throw new ArgumentOutOfRangeException(nameof(hashes));
        var ids = hashes.Select(CommitId).Distinct(StringComparer.Ordinal).ToArray();
        ct.ThrowIfCancellationRequested();
        // Paths and bodies may contain arbitrary punctuation, tabs and line breaks.
        var boundary = Guid.NewGuid().ToString("N");
        var format = "%x00" + boundary + "%x00%H%x00%b%x00";
        var raw = (await Run(DetailArguments(format, ids), ct: ct, log: false, background: true)).Require();
        var result = new Dictionary<string, CommitDetail>();
        var text = raw.AsSpan();
        foreach (var range in text.Split("\0" + boundary + "\0"))
        {
            ct.ThrowIfCancellationRequested();
            var record = text[range];
            if (record.IsEmpty)
                continue;
            var end = record.IndexOf('\0');
            var id = end < 0 ? null : record[..end].ToString();
            if (id == null || !ids.Contains(id))
                throw new InvalidDataException(Strings.CommitDetailsDoNotMatchTheRequest);
            result[id] = CommitDetail.Parse(record[(end + 1)..]);
        }
        return result;
    }

    public async Task<string> Patch(string hash, FileDelta? file = null, CancellationToken ct = default)
    {
        List<string> args = ["show", DiffAlgorithmFlag, "--no-ext-diff", "--no-textconv", "--no-show-signature", "--format=", "--diff-merges=first-parent", "-M", hash, "--"];
        if (file != null)
            args.InsertRange(1, PreviewFlags);
        if (file?.Previous != null)
            args.Add(file.Previous);
        if (file != null)
            args.Add(file.Path);
        return (await Run([.. args], ct: ct)).Require();
    }

    public Task<string> TagInfo(string tag) => Git("show", "-s", "--no-show-signature", "--format=%h  %an  %as%n%s", "refs/tags/" + tag, "--");

    public async Task<string> PreviewFile(string hash, string file, CancellationToken ct = default)
    {
        var preview = await ReadFile(new(file, hash), ct);
        return preview.Message ?? preview.Text;
    }

    public async Task<string[]> Files(string hash, CancellationToken ct = default) =>
        (await Run(["ls-tree", "-r", "--name-only", "-z", hash], ct: ct)).Require().Split('\0', StringSplitOptions.RemoveEmptyEntries);

    public Task<string> FileAt(string hash, string file) => Git("cat-file", "blob", hash + ":" + file);

    public Task<string> Blame(string file) => Git("blame", "--date=short", "--", file);

    public Task<string> Compare(string name) => Git(["diff", DiffAlgorithmFlag, .. PreviewFlags, "--no-ext-diff", "--no-textconv", "HEAD", "refs/heads/" + name, "--"]);

    public async Task<bool> HasLocalChanges() => (await Git("status", "--porcelain=v1", "-z", "--untracked-files=normal")).Length > 0;

    public async Task EditBranch(string action, string branch, string name = "", bool remote = false)
    {
        name = name.Trim();
        if (action != "delete" && (name.Length == 0 || name.StartsWith('-') || name.Contains('\n')))
            throw new ArgumentException(Strings.EnterAValidName);
        if (remote && action is not ("new" or "tag"))
            throw new ArgumentException(Strings.SelectALocalBranch);
        var source = BranchReference(branch, remote);
        switch (action)
        {
            case "new":
                await Git("branch", "--no-track", "--", name, source);
                break;
            case "tag":
                await Git("tag", "--", name, source);
                break;
            case "rename":
                await Git("branch", "-m", "--", branch, name);
                break;
            case "delete":
                await DeleteLocal(await PrepareDelete(branch));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    public Task<string> StagedPatch() => Git("diff", "--cached", "--no-ext-diff", "--no-textconv", "--");

    public async Task<string> Diff(Change file, bool staged, CancellationToken ct = default, bool log = true, bool exact = false)
    {
        if (file.Index == '?')
        {
            var r = await Run(["diff", "--no-index", "--no-ext-diff", "--no-textconv", "--", "/dev/null", file.Path], ct: ct, log: log);
            return r.Code == 1 ? r.Output : r.Require();
        }
        List<string> args = ["diff", DiffAlgorithmFlag, "--no-ext-diff", "--no-textconv", "--src-prefix=a/", "--dst-prefix=b/", "--no-color"];
        if (!exact)
            args.AddRange(PreviewFlags);
        if (staged)
            args.Add("--cached");
        args.Add("--");
        args.Add(file.Path);
        if (file.From != null)
            args.Add(file.From);
        return (await Run([.. args], ct: ct, log: log)).Require();
    }

    public async Task StageHunk(Change file, bool reverse, string displayed, int index)
    {
        var fresh = await Diff(file, reverse, exact: true);
        if (IgnoreCrAtEol && fresh != displayed)
            throw new InvalidOperationException(Strings.FullDiffDiffersFromPreviewShowLine);
        if (fresh != displayed)
            throw new InvalidOperationException(Strings.FileChangedRefreshAndSelectTheHunk);
        var patch = PatchView.Parse(fresh);
        if (file.Conflict || (reverse ? file.Index : file.Tree) != 'M' || !patch.SupportsPartial || index < 0 || index >= patch.Hunks.Length)
            throw new InvalidOperationException(Strings.HunkStagingIsUnavailableForThisFile);
        List<string> args = ["apply", "--cached", "--whitespace=nowarn"];
        if (reverse)
            args.Add("--reverse");
        (await Run([.. args, "-"], string.Concat(patch.Header.AsSpan(), patch.Hunks[index].Content.Span))).Require();
    }

    public async Task<string> HeadMessage() => (await Git("log", "-1", "--format=%B", "HEAD", "--")).TrimEnd('\r', '\n');

    public async Task Stage(Change? file)
    {
        if (file == null)
        {
            if ((await Git("ls-files", "-u", "-z")).Length > 0)
                throw new InvalidOperationException(Strings.ResolveConflictsFirst);
            await Git("add", "-A", "--", ".");
            return;
        }
        if (file.Conflict)
            throw new InvalidOperationException(Strings.UseTheConflictEditorForThisFile);
        await Git("add", "--", file.Path);
    }

    public async Task Unstage(Change? file)
    {
        string[] paths =
            file == null ? ["."]
            : file.From == null ? [file.Path]
            : [file.From, file.Path];
        if (await Optional("rev-parse", "--verify", "HEAD") != null)
            await Git(["restore", "--staged", "--", .. paths]);
        else
            await Git(["rm", "--cached", "-r", "--", .. paths]);
    }

    public async Task Commit(string message, bool amend = false)
    {
        if (string.IsNullOrWhiteSpace(message))
            throw new InvalidOperationException(Strings.EnterACommitMessage);
        string[] args = amend ? ["commit", "--amend", "-F", "-"] : ["commit", "-F", "-"];
        (await Run(args, message.Trim() + "\n")).Require();
    }

    public async Task SetIdentity(string name, string email)
    {
        if (string.IsNullOrWhiteSpace(name) || !email.Contains('@'))
            throw new ArgumentException(Strings.EnterYourNameAndEmail);
        await Git("config", "--local", "user.name", name.Trim());
        await Git("config", "--local", "user.email", email.Trim());
    }

    public async Task<string> Execute(string op, string value = "", CancellationToken ct = default)
    {
        value = value.Trim();
        if (value.StartsWith('-') || value.Contains('\n'))
            throw new ArgumentException(Strings.InvalidArguments);
        string[] args = op switch
        {
            "fetch" => ["fetch", "--all", "--prune"],
            "pull" => ["pull", "--ff-only"],
            "push" => ["push"],
            "upstream" => ["push", "-u", "origin", "HEAD"],
            "branch" => ["switch", "-c", value],
            "switch" => ["switch", "--no-guess", value],
            "merge" => ["merge", "--no-edit", "refs/heads/" + value],
            "abort" => ["merge", "--abort"],
            "tag" => ["tag", "--", value],
            "pick" => ["cherry-pick", value],
            "revert" => ["revert", "--no-edit", value],
            "cherry-pick-continue" => ["cherry-pick", "--continue"],
            "revert-continue" => ["revert", "--continue"],
            "remotes" => ["remote", "-v"],
            "worktrees" => ["worktree", "list"],
            "modules" => ["submodule", "status"],
            "lfs" => ["lfs", "ls-files"],
            _ => throw new ArgumentOutOfRangeException(nameof(op)),
        };
        var r = await Run(args, ct: ct);
        return r.Require().Trim();
    }
}
