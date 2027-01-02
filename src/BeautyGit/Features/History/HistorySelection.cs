namespace BeautyGit;

public sealed partial class MainPage
{
    HashSet<string> selectedCommits = [];
    string? historyAnchor,
        revealCommit;
    CancellationTokenSource? singleRequest;
    PreviewBrowser? revisionBrowser;
    bool reversed;

    static HashSet<string> ExtendSelection(string[] visible, HashSet<string> current, string id, ref string? anchor, KeyModifiers modifiers)
    {
        var control = modifiers.HasFlag(KeyModifiers.Control);
        int start = Array.IndexOf(visible, anchor),
            end = Array.IndexOf(visible, id);
        var result = control ? new HashSet<string>(current) : [];
        if (start >= 0 && end >= 0 && modifiers.HasFlag(KeyModifiers.Shift))
        {
            for (var i = Math.Min(start, end); i <= Math.Max(start, end); i++)
                result.Add(visible[i]);
        }
        else
        {
            if (!result.Add(id))
                result.Remove(id);
            anchor = result.Contains(id) ? id : visible.FirstOrDefault(result.Contains);
        }
        return result;
    }

    void ResetSelection()
    {
        var previous = singleRequest;
        singleRequest = null;
        if (previous != null)
            _ = previous.CancelAsync();
        StopWarmup();
        revisionBrowser?.Cancel();
        revisionBrowser = null;
        selectedCommits.Clear();
        historyAnchor = revealCommit = null;
        reversed = false;
    }

    void ShowHistory()
    {
        page = "history";
        SaveNavigation();
        if (selected >= 0 || data == null)
            return;
        if (data.Worktrees.Length > 1 && data.Head != null && string.IsNullOrWhiteSpace(historyFilter))
        {
            LocateHead();
            return;
        }
        var visible = VisibleHistory(HistoryRows);
        if (visible.Count > 0)
            PickCommit(HistoryRows[visible[0]].Id, KeyModifiers.None, visible[0]);
    }

    void PickCommit(string id, KeyModifiers modifiers, int index = -1, bool selectAll = false)
    {
        if (MenuVisible || busy != "" || dialog != null)
            return;
        var rows = HistoryRows;
        if (index < 0 || index >= rows.Length || rows[index].Id != id)
            index = Array.FindIndex(rows, row => row.Id == id);
        if (index < 0 || VisibleHistory(rows).BinarySearch(index) < 0)
            return;
        // A pending branch jump or context menu must not override a newer click.
        if (branchLookup != null)
            _ = branchLookup.CancelAsync();
        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Shift)) == 0)
        {
            if (selectedCommits.Count == 0 && selected == index && (details != null || singleRequest != null))
                return;
            RecordCommit(id);
            var rapid = singleRequest != null;
            ClearInspector();
            locatedBranch = null;
            locatedTag = null;
            error = null;
            selected = index;
            revealCommit = id;
            ReadSingle(id, rapid);
            return;
        }
        var visible = VisibleHistory(rows).Select(i => rows[i].Id).ToArray();
        var anchor = historyAnchor;
        var current = selectedCommits;
        if (current.Count == 0 && selected >= 0 && visible.Contains(rows[selected].Id))
        {
            anchor = rows[selected].Id;
            current = [anchor];
        }
        if (selectAll)
            anchor = id;
        var chosen = selectAll ? visible.ToHashSet() : ExtendSelection(visible, current, id, ref anchor, modifiers);
        if (chosen.Count == 1 && selectedCommits.Count == 0 && selected >= 0 && chosen.Contains(rows[selected].Id) && details != null)
            return;
        ClearInspector();
        locatedBranch = null;
        locatedTag = null;
        error = null;
        if (chosen.Count == 0)
        {
            Invalidate();
            return;
        }
        selected = chosen.Contains(id) ? Array.FindIndex(rows, r => r.Id == id) : -1;
        if (selected < 0)
            selected = Array.FindIndex(rows, r => chosen.Contains(r.Id));
        revealCommit = rows[selected].Id;
        if (chosen.Count == 1)
        {
            ReadSingle(rows[selected].Id);
            return;
        }
        selectedCommits = chosen;
        historyAnchor = anchor;
        if (chosen.Count == 2)
            LoadRevisionPair();
        Invalidate();
    }

    async void ReadSingle(string id, bool rapid = false)
    {
        if (CurrentDetails?.Get(id) is { } cached)
        {
            performance.DetailHits++;
            details = cached;
            Invalidate();
            _ = WarmNeighbors(id);
            return;
        }
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        singleRequest = request;
        Invalidate();
        var source = repo!;
        bool Current() =>
            singleRequest == request
            && !request.IsCancellationRequested
            && repo == source
            && selected >= 0
            && selected < HistoryRows.Length
            && HistoryRows[selected].Id == id
            && selectedCommits.Count == 0;
        try
        {
            // Coalesce a burst only if it interrupted another unfinished click.
            if (rapid)
                await Task.Delay(36, request.Token);
            var info = await ReadDetail(source, id, request.Token);
            if (Current())
                details = info;
        }
        catch (Exception ex)
        {
            if (Current())
                error = ex.Message;
        }
        finally
        {
            if (singleRequest == request)
            {
                singleRequest = null;
                if (IsMounted && !request.IsCancellationRequested)
                {
                    Invalidate();
                    if (details != null)
                        _ = WarmNeighbors(id);
                }
            }
        }
    }

    Revision[] SelectedRows() => HistoryRows.Where(r => selectedCommits.Contains(r.Id)).ToArray();

    (Revision Left, Revision Right) ComparisonOrder()
    {
        var rows = SelectedRows();
        return reversed ? (rows[0], rows[^1]) : (rows[^1], rows[0]);
    }

    void LoadRevisionPair(string? prefer = null)
    {
        var (left, right) = ComparisonOrder();
        var repository = repo!;
        revisionBrowser?.Cancel();
        revisionBrowser = new(this);
        revisionBrowser.Load(
            async ct =>
            {
                var pair = await repository.CompareBranches(new ComparedRef(left.Subject, left.Id, left.Id), new ComparedRef(right.Subject, right.Id, right.Id), ct);
                return new(pair.Changes, (file, token) => repository.FileComparison(pair, file, token), pair);
            },
            prefer
        );
    }

    void FlipRevisionPair()
    {
        reversed = !reversed;
        LoadRevisionPair(revisionBrowser?.File?.Previous ?? revisionBrowser?.File?.Path);
    }

    void ExpandRevisionPair()
    {
        if (revisionBrowser?.Files?.Pair is { } pair)
            ShowComparison(pair, Strings.CompareCommits, revisionBrowser.File?.Path);
    }

    void SelectEndpoints()
    {
        var rows = SelectedRows();
        selectedCommits = [rows[0].Id, rows[^1].Id];
        historyAnchor = rows[0].Id;
        selected = Array.FindIndex(HistoryRows, r => r.Id == rows[0].Id);
        revealCommit = rows[0].Id;
        LoadRevisionPair();
    }

    void EndSelection() => PickCommit(HistoryRows[selected].Id, KeyModifiers.None);

    void CopySelection(bool subjects = false)
    {
        var lines = string.Join(Environment.NewLine, SelectedRows().Select(r => subjects ? r.Subject : r.Id));
        RunReadOnly(Strings.CopyCommit, () => CopyToClipboard(lines));
    }

    void SelectionMenu(MenuItems menu)
    {
        if (selectedCommits.Count == 2)
        {
            menu.Add("openPair", L.Maximize2, Strings.ExpandComparison, ExpandRevisionPair, enabled: revisionBrowser?.Files != null);
            menu.Add("reversePair", SwitchIcon, Strings.SwapComparisonSides, FlipRevisionPair);
        }
        else
            menu.Add("endpoints", SwitchIcon, Strings.CompareFirstAndLast, SelectEndpoints);
        menu.Divider();
        menu.Add("copyIds", HashIcon, Strings.CopySelectedCommitHashes, () => CopySelection(), "Ctrl+C");
        menu.Add("copyTitles", L.Copy, Strings.CopySelectedSubjects, () => CopySelection(true));
        menu.Divider();
        menu.Add("endSelection", L.X, Strings.ClearSelection, EndSelection, "Esc");
    }

    Node SelectionInspector()
    {
        if (selectedCommits.Count > 2)
            return Box(
                "detailHeader manyCommits",
                Icon(PickCommitIcon, 16, "accent"),
                T(Strings.SelectedCommits(selectedCommits.Count), "medium"),
                Gap(),
                Btn(Strings.CompareEndpoints, SelectEndpoints, SwitchIcon, "flat compareEnds"),
                Tool(L.Copy, Strings.CopySelectedCommitHashes, () => CopySelection()),
                Tool(L.X, Strings.ClearSelection, EndSelection)
            );
        var (left, right) = ComparisonOrder();
        Node Ref(Revision revision) => Hint(revision.Short + "  " + revision.Subject, Box("line pairRef", Icon(PickCommitIcon, 15), T(revision.Short, "mono medium")));
        return Box(
            "inspector pairInspector"
                + (
                    inspectorCollapsed ? " foldedInspector"
                    : expanded ? " tall"
                    : " extended"
                ),
            Box(
                "detailHeader pairHeader",
                T(Strings.HistorySelectionCompareCommits, "accent strong"),
                Ref(left),
                LabeledTool(SwitchIcon, Strings.Swap, FlipRevisionPair, "flipPair", Strings.SwapComparisonSides),
                Ref(right),
                Gap(),
                revisionBrowser?.Files == null ? null : Btn(Strings.HistorySelectionExpandComparison, ExpandRevisionPair, L.Maximize2, "flat expandPair"),
                InspectorToggle(),
                Tool(L.X, Strings.ClearSelection, EndSelection, "endPair")
            ),
            inspectorCollapsed ? null : BrowseFiles(revisionBrowser!, left.Id + right.Id, Strings.IdenticalFilesInBothCommits, true)
        );
    }
}
