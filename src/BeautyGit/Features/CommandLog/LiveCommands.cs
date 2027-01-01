namespace BeautyGit;

public sealed partial class MainPage
{
    ExecutionTrace? foregroundTrace,
        openingTrace,
        expandedTrace;
    ExecutionTrace? recentCommand;
    string? recentCommandRoot;

    // A local Git operation can finish between two samples. Keep its command
    // readable briefly, without a spinner or delaying subsequent operations.
    async Task RememberCommand(ExecutionTrace trace)
    {
        recentCommand = trace;
        recentCommandRoot = repo?.Root;
        await Task.Delay(2000);
        if (recentCommand == trace)
        {
            recentCommand = null;
            if (IsMounted)
                Invalidate();
        }
    }

    Node? RecentCommandStatus()
    {
        if (busy != "" || home || repo?.Root != recentCommandRoot || recentCommand is not { LastOperation: { } caption } trace)
            return null;
        var button = Hit(
            "line liveToggle recentCommand",
            () => Update(() => expandedTrace = expandedTrace == trace ? null : trace),
            Icon(L.Terminal, 14),
            T(caption, "tiny progressText")
        );
        button.AriaLabel = Strings.LastRun + caption + Strings.ViewExecutionLog;
        return Hint(Strings.LiveCommandsLastRun + caption, button);
    }

    ExecutionTrace TraceTask()
    {
        var trace = new ExecutionTrace();
        _ = WatchTrace(trace);
        return trace;
    }

    // Sample on the UI thread. Pipe readers can produce hundreds of records per second.
    async Task WatchTrace(ExecutionTrace trace)
    {
        var seen = 0;
        while (IsMounted && !trace.Closed)
        {
            await Task.Delay(160);
            if (!IsMounted || trace.Closed)
                break;
            var revision = trace.Revision;
            if (seen == revision)
                continue;
            seen = revision;
            if (trace == foregroundTrace && !showProgress)
            {
                if (trace.Current.Command.Length == 0)
                    continue;
                showProgress = true;
            }
            Invalidate();
        }
        if (expandedTrace == trace && recentCommand != trace)
        {
            expandedTrace = null;
            if (IsMounted)
                Invalidate();
        }
    }

    static string CommandCaption((string Command, string Progress) current, string fallback)
    {
        if (current.Command == "")
            return fallback;
        if (current.Progress == "")
            return current.Command;
        if (current.Command.StartsWith("git pull ", StringComparison.Ordinal) && current.Progress.StartsWith(Strings.LiveCommandsRebasing, StringComparison.Ordinal))
            return "git pull · " + current.Progress;
        if (current.Command.StartsWith("git ", StringComparison.Ordinal) && current.Progress.Contains("objects:", StringComparison.Ordinal))
            return current.Progress;
        return $"{current.Command} · {current.Progress}";
    }

    Node TaskStatus(ExecutionTrace? trace, string fallback, bool inDialog = false)
    {
        if (trace == null || trace.Closed || trace.Revision == 0)
            return ProgressCaption(fallback);
        var current = trace.Current;
        var caption = CommandCaption(current, fallback);
        void Toggle() => Update(() => expandedTrace = expandedTrace == trace ? null : trace);
        var button = inDialog
            ? Hit("line liveToggle", Toggle, Icon(L.Terminal, 14), T(caption, "tiny progressText"))
            : Hit("line liveToggle", Toggle, ProgressCaption(caption), Icon(L.Terminal, 13));
        button.AriaLabel = caption + Strings.ViewExecutionLog;
        return Hint(trace.Details is { Length: > 0 } command ? command : Strings.LiveCommandsViewExecutionLog, button);
    }

    // Remote diagnostics can echo a URL containing credentials or a signed query.
    static string SafeDiagnostic(string message) => System.Text.RegularExpressions.Regex.Replace(message, @"(?i)(?:https?|ssh|git)://[^\s'""<>]+", Strings.RemoteURL);

    static Node TraceLines(ExecutionTrace? trace, string? message = null)
    {
        var rows = Box("column scroll liveLines");
        if (!string.IsNullOrWhiteSpace(message))
            rows.Children.Add(T(SafeDiagnostic(message), "wrap liveLine syncMessage"));
        if (trace != null)
            foreach (var line in trace.Lines())
                rows.Children.Add(T(line, "wrap liveLine"));
        return rows;
    }

    Node? LivePanel()
    {
        if (expandedTrace is not { } trace)
            return null;
        return Box(
            "column livePanel",
            Box(
                "line liveHeading",
                Icon(L.Terminal, 16, "accent"),
                T(Strings.ExecutionLog, "small strong"),
                T(Strings.NewestFirstSensitiveArgumentsHidden, "tiny muted grow"),
                Tool(L.X, Strings.CollapseLog, () => Update(() => expandedTrace = null), "closeLive")
            ),
            TraceLines(trace)
        );
    }

    static bool InLiveControl(Element? target)
    {
        for (var el = target; el != null; el = el.Parent)
            if (el.HasClass("liveToggle") || el.HasClass("livePanel"))
                return true;
        return false;
    }
}
