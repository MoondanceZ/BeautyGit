namespace BeautyGit;

public sealed partial class MainPage
{
    readonly Ref<Element> conflictRows = new();
    int currentConflict = -1;
    MergeSession? merge
    {
        get;
        set
        {
            field = value;
            currentConflict = -1;
        }
    }

    void JumpConflict(bool next)
    {
        if (merge is not { } session || conflictRows.Current is not { IsAttached: true } panel || (panel.ScrollController ?? panel.GetScrollContainer()) is not { } scroll)
            return;
        var ranges = session.Ranges;
        if (panel.Children.Count != ranges.Length)
            return;

        var view = panel.BoundingRect;
        var index = currentConflict;
        // After manual scrolling, resume from the first visible row.
        if (index < 0 || panel.Children[index].BoundingRect.Bottom <= view.Top || panel.Children[index].BoundingRect.Top >= view.Bottom)
        {
            index = 0;
            while (index < ranges.Length && panel.Children[index].BoundingRect.Bottom <= view.Top)
                index++;
            if (next)
                index--;
        }
        for (var i = 0; i < ranges.Length; i++)
        {
            index = (index + (next ? 1 : -1) + ranges.Length) % ranges.Length;
            if (ranges[index].Resolved)
                continue;
            var y = scroll.OffsetY + panel.Children[index].BoundingRect.Top - view.Top - Math.Min(66, view.Height / 4);
            scroll.JumpTo(0, Math.Clamp(y, 0, Math.Max(0, scroll.MaxOffset.Y)));
            Update(() => currentConflict = index);
            return;
        }
    }

    Node ConflictNavigation(int pending)
    {
        Node Arrow(bool next)
        {
            var label = next ? Strings.NextConflict : Strings.PreviousConflict;
            var css = "tool conflictJump " + (next ? "nextConflict" : "prevConflict");
            var icon = Icon(next ? L.ArrowDown : L.ArrowUp, 16);
            var button = pending > 0 ? Hit(css, () => JumpConflict(next), icon) : Box(css + " disabled", icon);
            button.AriaLabel = label;
            button.AriaDisabled = pending == 0;
            return pending > 0 ? ToolbarHint(label, button) : button;
        }
        return Box("line conflictNav", T(Strings.ConflictConflictsLeft(pending), pending > 0 ? "pendingConflicts" : "accent"), Arrow(false), Arrow(true), Box("vline"));
    }

    Node MergeView()
    {
        var m = merge!;
        var rebasing = data!.Rebase != null;
        Node Section(MergeRange r, int i)
        {
            if (!r.Conflict)
                return Box("mergeLine", T(r.Base.TrimEnd('\n'), "snippet"), T(r.Base.TrimEnd('\n'), "snippet"), T(r.Base.TrimEnd('\n'), "snippet"));

            void Change(MergeRange value) =>
                Update(() =>
                {
                    currentConflict = i;
                    m.Change(i, value);
                });

            Node Choice(bool left, bool take)
            {
                void Choose(KeyModifiers modifiers)
                {
                    var current = m.Ranges[i];
                    if ((left ? current.TakeLeft : current.TakeRight).HasValue)
                        return;
                    Change(current.Choose(left, take, take && modifiers.HasFlag(KeyModifiers.Control)));
                }

                var label = take ? Strings.Accept : Strings.Ignore;
                return Hint(
                    take ? Strings.AcceptThisSideHoldCtrlToIgnore : Strings.IgnoreThisSide,
                    new Div
                    {
                        Class = take ? "pick takeSide" : "pick ignoreSide",
                        TabIndex = 0,
                        AriaLabel = label + (left ? Strings.Left : Strings.Right),
                        Children = [Icon(take ? (left ? L.ChevronsRight : L.ChevronsLeft) : L.X, 16), T(label)],
                        OnClick = e => Choose(e.Modifiers),
                        OnKeyDown = e =>
                        {
                            if (e.Key is "Enter" or " ")
                            {
                                e.StopPropagation();
                                Choose(e.Modifiers);
                            }
                        },
                    }
                );
            }

            Node Side(bool left)
            {
                var choice = left ? r.TakeLeft : r.TakeRight;
                var label = T(left ? (rebasing ? Strings.RebaseTarget : Strings.CurrentChanges) : (rebasing ? Strings.Replaying : Strings.IncomingChanges), "small");
                var actions = choice switch
                {
                    true => Box("line", Icon(L.Check, 15), T(Strings.Accepted, "small medium")),
                    false => Box("line muted", Icon(L.Minus, 15), T(Strings.Ignored, "small")),
                    null when left => Box("line", Choice(left, take: false), Choice(left, take: true)),
                    null => Box("line", Choice(left, take: true), Choice(left, take: false)),
                };
                return Box(left ? "mergeSide local" : "mergeSide incoming", left ? label : actions, Gap(), left ? actions : label);
            }

            var result = EditorContent(
                "resultCell",
                new TextArea
                {
                    Key = "resolution" + i,
                    Class = "editorText result",
                    AriaLabel = Strings.MergeResult,
                    Value = r.Result,
                    OnInput = e => Change(m.Ranges[i] with { Result = e.Value, Manual = true }),
                }
            );
            return Box(
                "column",
                Box(
                    "mergeLine",
                    Side(true),
                    Box(
                        i == currentConflict && !r.Resolved ? "mergeSide middle activeConflict" : "mergeSide middle",
                        T(r.Resolved ? Strings.Resolved : Strings.MergeResult, "medium"),
                        Gap(),
                        LabeledTool(L.RotateCcw, Strings.ResetHunk, () => Change(r.Reset()), "resetRange")
                    ),
                    Side(false)
                ),
                Box("mergeLine", T(r.Left!.TrimEnd('\n'), "snippet local"), result, T(r.Right!.TrimEnd('\n'), "snippet incoming"))
            );
        }
        var rows = ListBox("scroll grow editorScroll", m.Ranges.Select(Section));
        rows.Ref = conflictRows;
        return Box(
            "column grow",
            Box(
                "sectionTitle",
                Tool(L.ArrowLeft, Strings.BackToWorkingTree, () =>
                    Show(
                        Strings.ExitMergeEditor,
                        () => T(Strings.DiscardTheseEditsAndKeepTheOriginal),
                        Strings.Exit,
                        () =>
                        {
                            merge = null;
                            return Task.CompletedTask;
                        },
                        destructive: true
                    )
                ),
                T(Strings.ResolveConflicts, "headline"),
                T(m.PathName, "small muted grow"),
                ConflictNavigation(m.Pending),
                Tool(L.Undo2, Strings.Undo, () => Update(m.Undo)),
                Tool(L.Redo2, Strings.Redo, () => Update(m.Redo))
            ),
            Box(
                "mergeLine",
                T(rebasing ? Strings.RebaseTargetAndReplayedCommits : data.Branch + Strings.ConflictCurrentBranch, "mergeLabel"),
                T(Strings.MergeResultEditable, "mergeLabel"),
                T(rebasing ? data.Branch + Strings.CommitBeingReplayed : Strings.IncomingChanges, "mergeLabel")
            ),
            rows,
            Box(
                "sectionTitle",
                Btn(Strings.UseLeftForRest, () => Update(() => m.ChooseRest(true)), L.ChevronsRight),
                Btn(Strings.UseRightForRest, () => Update(() => m.ChooseRest(false)), L.ChevronsLeft),
                Gap(),
                T(Strings.IgnoringBothSidesKeepsTheBaseVersion, "small muted"),
                Btn(
                    Strings.ApplyAndStage,
                    () =>
                    {
                        if (WriteBlocked(repo!.Root) || AwaitingReferences())
                            return;
                        var mRoot = repo.Root;
                        merge = null;
                        _ = ChangeRepository(Strings.SaveMergeResult, async () =>
                        {
                            try
                            {
                                await m.Apply();
                            }
                            catch
                            {
                                if (IsActiveTab(mRoot) && merge == null)
                                    merge = m;
                                throw;
                            }
                        });
                    },
                    L.Check,
                    "primary applyResolution"
                )
            )
        );
    }
}
