namespace BeautyGit;

public sealed partial class MainPage
{
    enum Panel
    {
        Branches,
        Projects,
        Details,
        Message,
        WorkFiles,
        HistoryFiles,
        Tree,
        DiffSplit,
    }

    const int MinInspector = 174;
    int panelWindowWidth,
        sidebarWidth,
        projectsWidth,
        diffSplitTotal;
    PanelDrag? panelDrag;

    sealed class PanelDrag(Panel panel, PointerEvent down, int size, (int Min, int Max) range)
    {
        public readonly Panel Panel = panel;
        public readonly Element Source = down.CurrentTarget!;
        public readonly long Pointer = down.PointerId;
        public readonly Point Start = down.Position;
        public readonly int Initial = size;

        // Keep both directions available if the opposite panel grows into released space.
        public readonly (int Min, int Max) Range = range;
        public int Size = size;
    }

    void CheckPanelWidth(UIRoot root)
    {
        if (!IsMounted)
            return;
        if (panelDrag is { } drag && !drag.Source.HasPointerCapture(drag.Pointer))
            EndPanelDrag(false);
        if (!home && page == "history" && detailTab != 0)
            FollowFileRow();
        if (panelWindowWidth != (int)HostWindow!.ClientSize.Width)
            Invalidate();
    }

    bool NarrowWindow => panelWindowWidth <= 1250;
    int ExtraFontSize => Math.Max(0, prefs.Fonts.UiSize - 14);
    int MinSidebar => (NarrowWindow ? 168 : 188) + 6 * ExtraFontSize;
    int MinProjects => 218 + 12 * ExtraFontSize;

    // The history, diff toolbar and settings form have different minimum usable widths.
    int SideBudget
    {
        get
        {
            int center =
                InPreferences ? (NarrowWindow ? 800 : 900)
                : home ? 690
                : !RailVisible ? (NarrowWindow ? 680 : 805)
                : InFileView
                    ? (
                        NarrowWindow ? 596
                        : panelWindowWidth <= 1400 ? 690
                        : 830
                    )
                : NarrowWindow ? 550
                : 710;
            int minimum = MinSidebar + (RailVisible && !InPreferences ? MinProjects : 0);
            return Math.Max(minimum, panelWindowWidth - center);
        }
    }
    int SidebarLimit => Math.Clamp(SideBudget - projectsWidth, MinSidebar, 460);

    int ProjectsLimit(int left) => Math.Clamp(SideBudget - (home ? 0 : left), MinProjects, 560);

    void MeasurePanels()
    {
        panelWindowWidth = (int)HostWindow!.ClientSize.Width;
        // A smaller window only constrains the view. Keep the saved sizes for when it grows.
        int defaultLeft = NarrowWindow ? 196 : 224;
        int right = panelDrag is { Panel: Panel.Projects } r ? r.Size : prefs.ProjectsWidth ?? (NarrowWindow ? 266 : 302);
        int left = panelDrag is { Panel: Panel.Branches } l ? l.Size : prefs.SidebarWidth ?? defaultLeft;
        projectsWidth = RailVisible && !InPreferences ? Math.Clamp(right, MinProjects, ProjectsLimit(Math.Clamp(left, MinSidebar, defaultLeft))) : 0;
        sidebarWidth = Math.Clamp(left, MinSidebar, SidebarLimit);
    }

    void SizeInspector(Div pane)
    {
        int? height =
            panelDrag is { Panel: Panel.Details } drag ? drag.Size
            : expanded ? null
            : prefs.InspectorHeight;
        if (height != null)
            pane.Style = $"height:{height}px;min-height:{MinInspector}px;max-height:73%;";
    }

    // Keep the split proportional as the sidebars move, leaving both columns readable.
    int HistoryWidth => Math.Max(1, panelWindowWidth - sidebarWidth - projectsWidth);
    (int Min, int Max) MessageRange
    {
        get
        {
            int minimum = Math.Min(HistoryWidth * 48 / 100, (NarrowWindow ? 260 : 284) + 12 * ExtraFontSize);
            return (minimum, HistoryWidth - minimum);
        }
    }

    int MessageWidth
    {
        get
        {
            int width = panelDrag is { Panel: Panel.Message } drag ? drag.Size : (int)Math.Round(HistoryWidth * (prefs.CommitMessageRatio ?? (NarrowWindow ? 0.49 : 0.46)));
            var (min, max) = MessageRange;
            return Math.Clamp(width, min, max);
        }
    }

    void SizeMessage(Div pane) => pane.Style = $"width:{MessageWidth}px;";

    static (int Min, int Max) DiffSplitRange(int total)
    {
        int width = Math.Max(1, total);
        int minimum = Math.Min(width * 45 / 100, Math.Max(140, width * 18 / 100));
        return (minimum, Math.Max(minimum, width - minimum));
    }

    int DiffSplitWidth(int total)
    {
        int width = Math.Max(1, total);
        int current = panelDrag is { Panel: Panel.DiffSplit } drag ? drag.Size : (int)Math.Round(width * (prefs.DiffSplitRatio ?? 0.5));
        var (min, max) = DiffSplitRange(width);
        return Math.Clamp(current, min, max);
    }

    int DiffStageWidth(Element handle)
    {
        if (handle.Parent is { } stage)
        {
            var scroller = stage.Children.FirstOrDefault(e => e.HasClass("codeScroll"))?.ScrollController;
            int viewport = scroller != null ? (int)Math.Round(scroller.ViewportSize.Width) : 0;
            if (viewport > 0)
                return viewport;
            int measured = (int)Math.Round(stage.BoundingRect.Width);
            if (measured > 0)
                return measured;
        }
        return Math.Max(1, visibleDiff?.Width ?? HistoryWidth);
    }

    (int Min, int Max) FilesRange(Panel panel)
    {
        bool work = panel == Panel.WorkFiles;
        int min = work ? 232 + 10 * ExtraFontSize : 164 + 6 * ExtraFontSize;
        int code = sideBySide ? Math.Clamp(HistoryWidth / 2, 338, 520) : 330;
        return (min, Math.Max(min, Math.Min(work ? 620 : 760, HistoryWidth - code)));
    }

    int FilesWidth(Panel panel)
    {
        int preferred = panel switch
        {
            Panel.WorkFiles => prefs.WorkFilesWidth ?? (NarrowWindow ? 286 : 330),
            Panel.HistoryFiles => prefs.HistoryFilesWidth ?? HistoryWidth * 34 / 100,
            _ => prefs.TreeWidth ?? HistoryWidth * 34 / 100,
        };
        if (panelDrag is { } drag && drag.Panel == panel)
            preferred = drag.Size;
        var (min, max) = FilesRange(panel);
        // Reduce the initial list width before squeezing two columns of code.
        if (panelDrag?.Panel != panel && sideBySide && panel == Panel.WorkFiles && prefs.WorkFilesWidth == null)
            preferred = Math.Min(preferred, HistoryWidth - 520);
        return Math.Clamp(preferred, min, max);
    }

    int PanelSize(Panel panel, Element handle) =>
        panel switch
        {
            Panel.Branches => sidebarWidth,
            Panel.Projects => projectsWidth,
            Panel.DiffSplit => DiffSplitWidth(diffSplitTotal = DiffStageWidth(handle)),
            Panel.Message or Panel.WorkFiles or Panel.HistoryFiles or Panel.Tree => (int)Math.Round(handle.PreviousSibling!.BoundingRect.Width),
            _ => (int)Math.Round(handle.NextSibling!.BoundingRect.Height),
        };

    (int Min, int Max) PanelRange(Panel panel, Element handle) =>
        panel switch
        {
            Panel.Branches => (MinSidebar, SidebarLimit),
            Panel.Projects => (MinProjects, ProjectsLimit(sidebarWidth)),
            Panel.Message => MessageRange,
            Panel.DiffSplit => DiffSplitRange(diffSplitTotal = DiffStageWidth(handle)),
            Panel.WorkFiles or Panel.HistoryFiles or Panel.Tree => FilesRange(panel),
            _ => (MinInspector, Math.Max(MinInspector, (int)(handle.Parent!.BoundingRect.Height * .73))),
        };

    void SavePanel(Panel panel, int? size)
    {
        switch (panel)
        {
            case Panel.Branches:
                prefs.SidebarWidth = size;
                break;
            case Panel.Projects:
                prefs.ProjectsWidth = size;
                break;
            case Panel.Details:
                prefs.InspectorHeight = size;
                expanded = false;
                break;
            case Panel.WorkFiles:
                prefs.WorkFilesWidth = size;
                break;
            case Panel.HistoryFiles:
                prefs.HistoryFilesWidth = size;
                break;
            case Panel.Tree:
                prefs.TreeWidth = size;
                break;
            case Panel.Message:
                prefs.CommitMessageRatio = size / (double)HistoryWidth;
                break;
            case Panel.DiffSplit:
                prefs.DiffSplitRatio = size is { } split && diffSplitTotal > 0 ? Math.Clamp(split / (double)diffSplitTotal, 0.15, 0.85) : null;
                break;
        }
        Save();
        Invalidate();
    }

    void EndPanelDrag(bool commit)
    {
        if (panelDrag is not { } drag)
            return;
        panelDrag = null;
        if (drag.Source.HasPointerCapture(drag.Pointer))
            drag.Source.ReleasePointerCapture(drag.Pointer);
        if (commit && drag.Size != drag.Initial)
            SavePanel(drag.Panel, drag.Size);
        else
            Invalidate();
    }

    Div Splitter(Panel panel)
    {
        var handle = Box("splitter split" + panel + (panelDrag?.Panel == panel ? " resizing" : ""), Box("splitLine"));
        handle.Role = Role.Separator;
        handle.TabIndex = 0;
        handle.AriaLabel =
            (
                panel switch
                {
                    Panel.Branches => "调整分支栏宽度",
                    Panel.Projects => "调整项目栏宽度",
                    Panel.WorkFiles => "调整工作区文件列表宽度",
                    Panel.HistoryFiles => "调整文件变更列表宽度",
                    Panel.Tree => "调整文件树宽度",
                    Panel.Message => "调整提交说明和文件变更列表的宽度",
                    Panel.DiffSplit => "调整并排对比左右栏宽度",
                    _ => "调整提交详情高度",
                }
            ) + "，方向键调整，双击或按 Home 恢复默认";
        handle.OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Left || busy != "" || panelDrag != null || tabPress != null)
                return;
            var source = e.CurrentTarget!;
            panelDrag = new(panel, e, PanelSize(panel, source), PanelRange(panel, source));
            source.SetPointerCapture(e.PointerId);
            e.StopPropagation();
            Invalidate();
        };
        void Move(PointerEvent e, bool finish)
        {
            if (panelDrag is not { } drag || drag.Pointer != e.PointerId || drag.Panel != panel)
                return;
            double delta = panel switch
            {
                Panel.Details => drag.Start.Y - e.Position.Y,
                Panel.Projects => drag.Start.X - e.Position.X,
                _ => e.Position.X - drag.Start.X,
            };
            int move = (int)Math.Round(delta);
            int next = move == 0 ? drag.Initial : Math.Clamp(drag.Initial + move, drag.Range.Min, drag.Range.Max);
            if (drag.Size != next)
            {
                drag.Size = next;
                Invalidate();
            }
            if (finish)
                EndPanelDrag(true);
            e.StopPropagation();
        }
        handle.OnPointerMove = e => Move(e, false);
        handle.OnPointerUp = e => Move(e, true);
        handle.OnPointerCancel = e =>
        {
            if (panelDrag?.Pointer == e.PointerId)
                EndPanelDrag(false);
        };
        handle.OnDoubleClick = e =>
        {
            if (e.Button == PointerButtons.Left && busy == "")
                SavePanel(panel, null);
        };
        handle.OnKeyDown = e =>
        {
            if (e.Key == "Home")
                SavePanel(panel, null);
            else
            {
                int delta =
                    panel == Panel.Details
                        ? e.Key switch
                        {
                            "ArrowUp" or "Up" => 10,
                            "ArrowDown" or "Down" => -10,
                            _ => 0,
                        }
                        : e.Key switch
                        {
                            "ArrowLeft" or "Left" => -10,
                            "ArrowRight" or "Right" => 10,
                            _ => 0,
                        };
                if (delta == 0)
                    return;
                var source = e.CurrentTarget!;
                int current = PanelSize(panel, source);
                var (min, max) = PanelRange(panel, source);
                int next = Math.Clamp(current + (panel == Panel.Projects ? -delta : delta), min, max);
                if (next != current)
                    SavePanel(panel, next);
            }
            e.PreventDefault();
            e.StopPropagation();
        };
        return handle;
    }
}
