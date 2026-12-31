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

    Step? Begin(string command, bool network = false, string? details = null)
    {
        lock (running)
        {
            if (closed)
                return null;
            var step = new Step(this, command, network, details ?? command);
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
                    trace.Append($"退出码 {ExitCode} · {Command}");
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
            + "--no-guess --force --delete --no-tags --ff --verify --list --include-untracked --untracked-files --unset-upstream -A -a -D -d -m -u"
        ).Split(' ')
    );

    internal static Step? Api(string? model = null) => Ambient.Value?.Begin(model == null ? "GET /models" : $"POST /chat/completions · {Model(model)}");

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

        // Never echo arbitrary arguments, config values, URLs, paths or stdin.
        List<string> parts = ["git", verb];
        for (var i = index + 1; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                if (verb is "push" or "fetch" or "pull" && i + 1 < args.Count && SafeName(args[i + 1]))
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
            else if (verb == "commit" && arg == "-F" && i + 1 < args.Count && args[i + 1] == "-")
                parts.Add("-F -");
            else if (verb == "switch" && (arg == "-c" || SafeName(arg) && !arg.StartsWith('-')))
                parts.Add(arg);
        }
        var forceProgress = network && !args.Contains("--progress") && !args.Contains("--no-progress");
        var display = string.Join(' ', parts);
        if (forceProgress)
            parts.Insert(2, "--progress");
        var step = trace.Begin(display, network, string.Join(' ', parts));
        // Git normally suppresses progress when stderr is a pipe.
        if (step != null && forceProgress)
            args.Insert(index + 1, "--progress");
        return step;
    }

    [GeneratedRegex(
        @"^(?:remote: *)?(?:Counting objects|Enumerating objects|Compressing objects|Writing objects|Receiving objects|Resolving deltas|Updating files|Checking out files|Finding sources|Checking connectivity|Updating the index): +(?:[0-9]{1,3}% +\([0-9]+/[0-9]+\)|[0-9]+)(?=,|\s|$)"
    )]
    private static partial Regex GitProgress();

    internal static bool ProgressLine(Step step, string line)
    {
        var match = GitProgress().Match(line);
        if (!match.Success)
            return false;
        step.Report(match.Value, match.Value[..match.Value.LastIndexOf(':')]);
        return true;
    }
}
