namespace BeautyGit;

public sealed partial class MainPage
{
    Node MergeView()
    {
        var m = merge!;
        bool rebasing = data!.Rebase != null;
        Node Section(MergeRange r, int i)
        {
            if (!r.Conflict)
                return Box("mergeLine", T(r.Base.TrimEnd('\n'), "snippet"), T(r.Base.TrimEnd('\n'), "snippet"), T(r.Base.TrimEnd('\n'), "snippet"));
            var controls = Box(
                "mergeLine",
                Box(
                    "mergeSide local",
                    T(
                        r.TakeLeft switch
                        {
                            true => "已采用",
                            false => "已忽略",
                            _ => rebasing ? "变基目标侧" : "当前更改",
                        },
                        "small"
                    ),
                    Gap(),
                    Choice(true, false),
                    Choice(true, true)
                ),
                Box("mergeSide middle", T(r.Resolved ? "已处理" : "合并结果", "medium"), Gap(), LabeledTool(L.RotateCcw, "重置此块", () => Update(() => m.Change(i, r.Reset())))),
                Box(
                    "mergeSide incoming",
                    Choice(false, true),
                    Choice(false, false),
                    Gap(),
                    T(
                        r.TakeRight switch
                        {
                            true => "已采用",
                            false => "已忽略",
                            _ => rebasing ? "正在重放" : "传入更改",
                        },
                        "small"
                    )
                )
            );
            Node Choice(bool left, bool take)
            {
                var chosen = left ? r.TakeLeft : r.TakeRight;
                return Hint(
                    take ? "采用此侧，按 Ctrl 同时忽略另一侧" : "忽略此侧",
                    new Div
                    {
                        Class = "pick " + (chosen == take ? "on" : ""),
                        Children = [Icon(take ? (left ? L.ChevronsRight : L.ChevronsLeft) : L.X, 16), T(take ? "采用" : "忽略")],
                        OnClick = e =>
                            Update(() =>
                            {
                                if (chosen != null)
                                    return;
                                m.Change(i, r.Choose(left, take, e.Modifiers.ToString().Contains("Control")));
                            }),
                    }
                );
            }
            return Box(
                "column",
                controls,
                Box(
                    "mergeLine",
                    T(r.Left!.TrimEnd('\n'), "snippet local"),
                    new TextArea
                    {
                        Key = "resolution" + i,
                        Class = "result",
                        Value = r.Result,
                        OnInput = e =>
                        {
                            var current = m.Ranges[i];
                            m.Change(i, current with { Result = e.Value, Manual = true });
                        },
                    },
                    T(r.Right!.TrimEnd('\n'), "snippet incoming")
                )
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
            ListBox("scroll grow", m.Ranges.Select(Section)),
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
