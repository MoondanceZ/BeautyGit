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
            var label = next ? "下一个冲突" : "上一个冲突";
            var css = "tool conflictJump " + (next ? "nextConflict" : "prevConflict");
            var icon = Icon(next ? L.ArrowDown : L.ArrowUp, 16);
            var button = pending > 0 ? Hit(css, () => JumpConflict(next), icon) : Box(css + " disabled", icon);
            button.AriaLabel = label;
            button.AriaDisabled = pending == 0;
            return pending > 0 ? ToolbarHint(label, button) : button;
        }
        return Box("line conflictNav", T($"剩余 {pending} 处冲突", pending > 0 ? "pendingConflicts" : "accent"), Arrow(false), Arrow(true), Box("vline"));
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

                var label = take ? "采用" : "忽略";
                return Hint(
                    take ? "采用此侧，按 Ctrl 同时忽略另一侧" : "忽略此侧",
                    new Div
                    {
                        Class = take ? "pick takeSide" : "pick ignoreSide",
                        TabIndex = 0,
                        AriaLabel = label + (left ? "左侧" : "右侧"),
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
                var label = T(left ? (rebasing ? "变基目标侧" : "当前更改") : (rebasing ? "正在重放" : "传入更改"), "small");
                var actions = choice switch
                {
                    true => Box("line", Icon(L.Check, 15), T("已采用", "small medium")),
                    false => Box("line muted", Icon(L.Minus, 15), T("已忽略", "small")),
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
                    AriaLabel = "合并结果",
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
                        T(r.Resolved ? "已处理" : "合并结果", "medium"),
                        Gap(),
                        LabeledTool(L.RotateCcw, "重置此块", () => Change(r.Reset()), "resetRange")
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
                Tool(L.ArrowLeft, "返回工作区", () =>
                    Show(
                        "退出冲突编辑",
                        () => T("丢弃本次编辑，保留工作区原文件。"),
                        "退出",
                        () =>
                        {
                            merge = null;
                            return Task.CompletedTask;
                        }
                    )
                ),
                T("解决冲突", "headline"),
                T(m.PathName, "small muted grow"),
                ConflictNavigation(m.Pending),
                Tool(L.Undo2, "撤销", () => Update(m.Undo)),
                Tool(L.Redo2, "重做", () => Update(m.Redo))
            ),
            Box(
                "mergeLine",
                T(rebasing ? "变基目标与已重放的提交" : data.Branch + "   当前分支", "mergeLabel"),
                T("合并结果   可编辑", "mergeLabel"),
                T(rebasing ? data.Branch + "   正在重放的提交" : "传入更改", "mergeLabel")
            ),
            rows,
            Box(
                "sectionTitle",
                Btn("其余采用左侧", () => Update(() => m.ChooseRest(true)), L.ChevronsRight),
                Btn("其余采用右侧", () => Update(() => m.ChooseRest(false)), L.ChevronsLeft),
                Gap(),
                T("两边都忽略时保留共同版本", "small muted"),
                Btn(
                    "应用并暂存",
                    () =>
                    {
                        if (WriteBlocked(repo!.Root) || AwaitingReferences())
                            return;
                        var mRoot = repo.Root;
                        merge = null;
                        _ = ChangeRepository("写入合并结果", async () =>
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
