namespace BeautyGit;

public sealed partial class MainPage
{
    Node MergeView()
    {
        var m = merge!;
        var rebasing = data!.Rebase != null;
        Node Section(MergeRange r, int i)
        {
            if (!r.Conflict)
                return Box("mergeLine", T(r.Base.TrimEnd('\n'), "snippet"), T(r.Base.TrimEnd('\n'), "snippet"), T(r.Base.TrimEnd('\n'), "snippet"));

            Node Choice(bool left, bool take)
            {
                void Choose(KeyModifiers modifiers)
                {
                    var current = m.Ranges[i];
                    if ((left ? current.TakeLeft : current.TakeRight).HasValue)
                        return;
                    Update(() => m.Change(i, current.Choose(left, take, take && modifiers.HasFlag(KeyModifiers.Control))));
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
                    OnInput = e => Update(() => m.Change(i, m.Ranges[i] with { Result = e.Value, Manual = true })),
                }
            );
            return Box(
                "column",
                Box(
                    "mergeLine",
                    Side(true),
                    Box(
                        "mergeSide middle",
                        T(r.Resolved ? "已处理" : "合并结果", "medium"),
                        Gap(),
                        LabeledTool(L.RotateCcw, "重置此块", () => Update(() => m.Change(i, r.Reset())), "resetRange")
                    ),
                    Side(false)
                ),
                Box("mergeLine", T(r.Left!.TrimEnd('\n'), "snippet local"), result, T(r.Right!.TrimEnd('\n'), "snippet incoming"))
            );
        }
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
                T($"剩余 {m.Pending} 处冲突", "accent"),
                Tool(L.Undo2, "撤销", () => Update(m.Undo)),
                Tool(L.Redo2, "重做", () => Update(m.Redo))
            ),
            Box(
                "mergeLine",
                T(rebasing ? "变基目标与已重放的提交" : data.Branch + "   当前分支", "mergeLabel"),
                T("合并结果   可编辑", "mergeLabel"),
                T(rebasing ? data.Branch + "   正在重放的提交" : "传入更改", "mergeLabel")
            ),
            ListBox("scroll grow editorScroll", m.Ranges.Select(Section)),
            Box(
                "sectionTitle",
                Btn("其余采用左侧", () => Update(() => m.ChooseRest(true)), L.ChevronsRight),
                Btn("其余采用右侧", () => Update(() => m.ChooseRest(false)), L.ChevronsLeft),
                Gap(),
                T("两边都忽略时保留共同版本", "small muted"),
                Btn("应用并暂存", () => Run("写入合并结果", async () =>
                        {
                            await m.Apply();
                            merge = null;
                            await Refresh();
                        }), L.Check, "primary applyResolution")
            )
        );
    }
}
