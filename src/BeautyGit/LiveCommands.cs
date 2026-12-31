namespace BeautyGit;

public sealed partial class MainPage
{
    ExecutionTrace? foregroundTrace,
        openingTrace,
        fetchTrace,
        expandedTrace;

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
        if (expandedTrace == trace)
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
        return current.Command.StartsWith("git ", StringComparison.Ordinal) ? current.Progress : $"{current.Command} · {current.Progress}";
    }

    Node TaskStatus(ExecutionTrace? trace, string fallback)
    {
        if (trace == null || trace.Closed || trace.Revision == 0)
            return ProgressCaption(fallback);
        var current = trace.Current;
        var caption = CommandCaption(current, fallback);
        var button = Hit("line liveToggle", () => Update(() => expandedTrace = expandedTrace == trace ? null : trace), ProgressCaption(caption), Icon(L.Terminal, 13));
        button.AriaLabel = caption + "，查看执行日志";
        return Hint(trace.Details is { Length: > 0 } command ? command : "查看执行日志", button);
    }

    static Node TraceLines(ExecutionTrace? trace, string? message = null)
    {
        var rows = Box("column scroll liveLines");
        if (!string.IsNullOrWhiteSpace(message))
        {
            // Remote diagnostics can echo a URL containing credentials or a signed query.
            var safe = System.Text.RegularExpressions.Regex.Replace(message, @"(?i)(?:https?|ssh|git)://[^\s'""<>]+", "[远程地址]");
            rows.Children.Add(T(safe, "wrap liveLine syncMessage"));
        }
        if (trace != null)
            foreach (var line in trace.Lines())
                rows.Children.Add(T(line, "wrap liveLine"));
        return rows;
    }

    Node? LivePanel()
    {
        if (expandedTrace is not { Closed: false } trace)
            return null;
        return Box(
            "column livePanel",
            Box(
                "line liveHeading",
                Icon(L.Terminal, 16, "accent"),
                T("执行日志", "small strong"),
                T("最新在上 · 已隐藏敏感参数", "tiny muted grow"),
                Tool(L.X, "收起执行日志", () => Update(() => expandedTrace = null), "closeLive")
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
