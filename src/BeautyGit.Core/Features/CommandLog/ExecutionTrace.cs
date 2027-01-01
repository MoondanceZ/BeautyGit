using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BeautyGit.Core;

// A top-level user action owns its trace. Parallel repository jobs have separate
// execution contexts, while nested commands share the same bounded history.
public sealed partial class ExecutionTrace : IDisposable
{
    static readonly AsyncLocal<ExecutionTrace?> Ambient = new();
    ExecutionTrace? previous = Ambient.Value;
    readonly List<Step> running = [];
    readonly List<string> lines = [];
    Step? lastReporter;
    volatile bool closed;
    int revision;

    public ExecutionTrace() => Ambient.Value = this;

    public void Dispose()
    {
        if (closed)
            return;
        Ambient.Value = previous;
        previous = null;
        lock (running)
        {
            closed = true;
            running.Clear();
        }
    }

    public int Revision => Volatile.Read(ref revision);
    public bool Closed => closed;
    public string? LastOperation { get; private set; }
    public string Details
    {
        get
        {
            lock (running)
                return running.Count == 0 ? "" : running[^1].Details;
        }
    }

    public (string Command, string Progress) Current
    {
        get
        {
            lock (running)
                return running.Count == 0 ? ("", "") : (running[^1].Command, running[^1].Progress);
        }
    }

    public string[] Lines()
    {
        lock (running)
            return [.. Enumerable.Reverse(lines)];
    }

    void Append(string text, Step? reporter = null, bool replace = false)
    {
        var entry = $"{DateTime.Now:HH:mm:ss}  {text}";
        if (replace && lastReporter == reporter)
            lines[^1] = entry;
        else
        {
            if (lines.Count == 80)
                lines.RemoveAt(0);
            lines.Add(entry);
        }
        lastReporter = reporter;
        revision++;
    }

    Step? Begin(string command, bool network = false, string? details = null, bool integration = false, bool remember = false)
    {
        lock (running)
        {
            if (closed)
                return null;
            if (remember)
                LastOperation = command;
            var step = new Step(this, command, network, details ?? command) { Integration = integration };
            running.Add(step);
            Append("$ " + step.Details);
            return step;
        }
    }

    internal sealed class Step(ExecutionTrace trace, string command, bool network, string details) : IDisposable
    {
        public readonly string Command = command;
        public readonly string Details = details;
        public readonly bool Network = network;
        public bool Integration { get; init; }
        public string Progress = "";
        public int? ExitCode;
        string? lastPhase;

        public void Report(string text, string? phase = null)
        {
            lock (trace.running)
            {
                if (trace.closed || text == Progress || !trace.running.Contains(this))
                    return;
                Progress = text;
                // A carriage-return update replaces the preceding percentage for this phase.
                trace.Append(text, this, phase != null && phase == lastPhase);
                lastPhase = phase;
            }
        }

        public void Dispose()
        {
            lock (trace.running)
            {
                if (!trace.running.Remove(this))
                    return;
                if (ExitCode is not null and not 0)
                    trace.Append(Strings.ExecutionTraceExitCode(ExitCode, Command));
                trace.revision++;
            }
        }
    }

    static string Model(string value) => value.Length <= 120 && value.Split(':').All(SafeName) ? value : "…";

    static bool SafeName(string value) =>
        value.Length is > 0 and <= 120
        && !value.StartsWith('/')
        && !value.Contains("//")
        && !value.StartsWith("sk-", StringComparison.OrdinalIgnoreCase)
        && !value.StartsWith("ghp_", StringComparison.OrdinalIgnoreCase)
        && !value.StartsWith("github_pat_", StringComparison.OrdinalIgnoreCase)
        && value.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or '/');

    static readonly HashSet<string> VisibleFlags = new(
        (
            "--all --amend --cached --staged --prune --tags --ff-only --rebase --no-rebase --set-upstream --hard --mixed --soft --continue --abort --skip "
            + "--global --local --recursive --init --stat --short --autostash --no-autostash --squash --no-ff --no-commit --worktree --detach --index --no-track "
            + "--no-guess --force --delete --no-tags --ff --verify --list --include-untracked --untracked-files --unset-upstream -A -a -D -d -m -u "
            + "--interactive --root --no-update-refs --no-fork-point --no-autosquash --no-rebase-merges --no-edit --no-squash --commit --ours --theirs --no-sign"
        ).Split(' ')
    );

    // Follow-up status/log reads must not replace the user operation after a refresh.
    static readonly HashSet<string> Operations = new(
        "add restore rm mv apply clean commit switch checkout reset rebase merge cherry-pick revert tag push fetch pull clone branch stash worktree submodule remote archive".Split(
            ' '
        )
    );

    internal static Step? Api(string? model = null) => Ambient.Value?.Begin(model == null ? "GET /models" : $"POST /chat/completions · {Model(model)}");

    // Recognize only the argument shapes emitted by TagOperations. Empty source
    // in a push refspec is significant: it means delete the destination tag.
    static string TagRef(string name) => "refs/tags/" + (SafeName(name) ? name : "…");

    internal static Step? Start(ProcessStartInfo info, bool background, int? cli = null)
    {
        if (Ambient.Value is not { } trace || trace.closed)
            return null;
        var args = info.ArgumentList;
        if (cli != null)
        {
            var model = args.IndexOf("--model");
            if (model < 0 || model + 1 >= args.Count)
                return trace.Begin(cli == 1 ? "codex debug models" : "agy models");
            var name = Model(args[model + 1]);
            var flags = args.TakeWhile(arg => arg != "--model")
                .Where(arg =>
                    arg
                        is "exec"
                            or "--ephemeral"
                            or "--skip-git-repo-check"
                            or "--sandbox"
                            or "read-only"
                            or "--color"
                            or "never"
                            or "--output-last-message"
                            or "message.txt"
                            or "--input-format"
                            or "stream-json"
                            or "--output-format"
                            or "--mode"
                            or "plan"
                            or "--disable-slash-commands"
                );
            var details = (cli == 1 ? "codex " : "agy ") + string.Join(' ', flags) + " --model " + name + (cli == 1 ? " -" : "");
            return trace.Begin(cli == 1 ? $"codex exec --model {name} -" : $"agy --mode plan --model {name}", details: details);
        }
        if (info.FileName != GitInstallation.Executable && info.FileName is not ("git" or "git.exe"))
            return null;
        var index = 0;
        while (index < args.Count && args[index] is "--no-pager" or "--literal-pathspecs" or "-c")
            index += args[index] == "-c" ? 2 : 1;
        if (index >= args.Count)
            return null;
        var verb = args[index];
        var network = verb is "push" or "fetch" or "pull" or "clone";
        if (background && !network || !SafeName(verb))
            return null;

        if (
            verb == "update-ref"
            && args.Count == index + 5
            && args[index + 1] == "--no-deref"
            && args[index + 2] == "-d"
            && args[index + 3].StartsWith("refs/tags/", StringComparison.Ordinal)
        )
        {
            var target = TagRef(args[index + 3]["refs/tags/".Length..]);
            return trace.Begin($"git update-ref -d {target}", details: $"git update-ref --no-deref -d {target} …", remember: true);
        }
        if (verb == "push" && args.Count == index + 5 && args[index + 1] == "--no-follow-tags" && args[index + 2] == "--")
        {
            var spec = args[index + 4].Split(':', 2);
            if (
                spec.Length == 2
                && spec[1].StartsWith("refs/tags/", StringComparison.Ordinal)
                && (spec[0].Length == 0 || spec[0].Length is 40 or 64 && spec[0].All(Uri.IsHexDigit))
            )
            {
                var remote = SafeName(args[index + 3]) ? args[index + 3] : "…";
                var target = TagRef(spec[1]["refs/tags/".Length..]);
                var source = spec[0].Length == 0 ? "" : spec[0][..8];
                var push = trace.Begin($"git push {remote} {source}:{target}", true, $"git push --progress --no-follow-tags -- {remote} {spec[0]}:{target}", remember: true);
                if (push != null)
                    args.Insert(index + 1, "--progress");
                return push;
            }
        }

        // Never echo arbitrary arguments, config values, URLs, paths or stdin.
        List<string> parts = ["git", verb];
        for (var i = index + 1; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                if (verb == "tag" && i + 1 < args.Count && SafeName(args[i + 1]))
                    parts.Add(args[i + 1]);
                else if (verb is "push" or "fetch" or "pull" && i + 1 < args.Count && SafeName(args[i + 1]))
                {
                    parts.Add(args[i + 1]);
                    if (i + 2 < args.Count && args[i + 2].Split(':').All(SafeName))
                        parts.Add(args[i + 2]);
                }
                break;
            }
            if (VisibleFlags.Contains(arg))
                parts.Add(arg);
            else if (
                i == index + 1
                && verb is "stash" or "worktree" or "submodule" or "remote" or "commit-graph"
                && arg
                    is "list"
                        or "push"
                        or "apply"
                        or "pop"
                        or "drop"
                        or "show"
                        or "add"
                        or "update"
                        or "init"
                        or "deinit"
                        or "sync"
                        or "remove"
                        or "move"
                        or "prune"
                        or "lock"
                        or "unlock"
                        or "write"
                        or "rename"
                        or "set-url"
            )
                parts.Add(arg);
            else if (arg.StartsWith("--force-with-lease=", StringComparison.Ordinal))
                parts.Add("--force-with-lease=…");
            else if (verb is "commit" or "tag" && arg == "-F" && i + 1 < args.Count && args[i + 1] == "-")
                parts.Add("-F -");
            else if (verb == "switch" && (arg == "-c" || SafeName(arg) && !arg.StartsWith('-')))
                parts.Add(arg);
        }
        var forceProgress = network && !args.Contains("--progress") && !args.Contains("--no-progress");
        var integration = verb is "rebase" or "merge" or "pull" or "cherry-pick" or "revert";
        var targetIndex = verb == "reset" && args[^1] == "--" ? args.Count - 2 : args.Count - 1;
        string? targetRef = null;
        if ((integration && verb != "pull" || verb == "reset") && targetIndex > index)
        {
            var target = args[targetIndex];
            if (target.Length is 40 or 64 && target.All(Uri.IsHexDigit))
                targetRef = target[..8];
            else if (target.StartsWith("refs/", StringComparison.Ordinal) && SafeName(target))
                targetRef = target;
        }
        var display =
            integration && verb != "pull"
                ? string.Join(
                    ' ',
                    parts.Where(p => p is not ("--no-edit" or "--no-autostash" or "--no-update-refs" or "--no-fork-point" or "--no-autosquash" or "--no-rebase-merges"))
                )
                : string.Join(' ', parts);
        if (targetRef != null)
        {
            display += " " + targetRef;
            parts.Add(args[targetIndex]);
        }
        if (forceProgress)
            parts.Insert(2, "--progress");
        var remember =
            Operations.Contains(verb)
            && (
                verb switch
                {
                    "branch" => parts.Count > 2 && !parts.Contains("--list"),
                    "remote" or "worktree" or "stash" or "submodule" => parts.Count > 2 && parts[2] is not ("list" or "show"),
                    "tag" => args.Contains("--no-sign"),
                    _ => true,
                }
            );
        var step = trace.Begin(display, network, string.Join(' ', parts), integration, remember);
        // Git normally suppresses progress when stderr is a pipe.
        if (step != null && forceProgress)
            args.Insert(index + 1, "--progress");
        return step;
    }

    [GeneratedRegex(
        @"^(?:remote: *)?(?:Counting objects|Enumerating objects|Compressing objects|Writing objects|Receiving objects|Resolving deltas|Updating files|Checking out files|Finding sources|Checking connectivity|Updating the index): +(?:[0-9]{1,3}% +\([0-9]+/[0-9]+\)|[0-9]+)(?=,|\s|$)"
    )]
    private static partial Regex GitProgress();

    [GeneratedRegex(@"^(?:Rebasing|正在变基|变基中)\s*[（(]([0-9]{1,9})/([0-9]{1,9})[)）]")]
    private static partial Regex ReplayProgress();

    internal static bool ProgressLine(Step step, string line)
    {
        if (step.Integration)
        {
            var replay = ReplayProgress().Match(line);
            if (replay.Success)
            {
                step.Report(Strings.ExecutionTraceRebasing(replay.Groups[1].Value, replay.Groups[2].Value), "rebase");
                return true;
            }
            // Keep original diagnostics intact. Never copy file names, commit
            // messages, hook output or the contents of a conflict into the trace.
            if (line.StartsWith("Auto-merging ", StringComparison.Ordinal))
                step.Report(Strings.AutoMergingFiles);
            else if (line.StartsWith("CONFLICT (", StringComparison.Ordinal))
                step.Report(Strings.MergeConflictDetected);
            else if (line.StartsWith("Created autostash:", StringComparison.Ordinal))
                step.Report(Strings.LocalChangesAutoStashed);
            else if (line.StartsWith("Applied autostash.", StringComparison.Ordinal))
                step.Report(Strings.AutoStashRestored);
            else if (line == "Fast-forward")
                step.Report(Strings.FastForwarding);
        }
        var match = GitProgress().Match(line);
        if (!match.Success)
            return false;
        step.Report(match.Value, match.Value[..match.Value.LastIndexOf(':')]);
        return true;
    }
}
