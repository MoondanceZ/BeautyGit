namespace BeautyGit;

public sealed partial class MainPage
{
    PatchReader? visiblePatch;

    void OpenPatch(Revision revision, FullPatch patch, string? path)
    {
        var reader = new PatchReader(this, revision, patch, path);
        Show(Strings.FullPatch, reader.View, kind: DialogKind.FullPatch);
    }

    sealed partial class PatchReader(MainPage page, Revision revision, FullPatch patch, string? path)
    {
        static readonly SvgDocument WrapIcon = BranchIcon("M3 5h18M3 11h14a4 4 0 0 1 0 8h-5m3-3-3 3 3 3M3 17h4");
        readonly DiffState search = new();
        readonly Ref<Element> filterInput = new();
        readonly HashSet<int> folded = [];
        int current = Math.Max(0, Array.FindIndex(patch.Files, f => f.Path == path));
        int? pendingFile;
        bool raw,
            wrap;
        string filter = "";
        int limit = 100;

        void Navigate(int file)
        {
            if (folded.Remove(file))
                layout = null;
            pendingFile = file;
            page.Invalidate();
        }

        void Toggle(int file) =>
            page.Update(() =>
            {
                widest = 0;
                if (!folded.Add(file))
                    folded.Remove(file);
                layout = null;
                pendingFile = file;
            });

        void Mode(bool showRaw) =>
            page.Update(() =>
            {
                if (raw == showRaw)
                    return;
                raw = showRaw;
                widest = 0;
                layout = null;
                pendingFile = current;
                if (search.FindOpen)
                    Find(search.Query);
            });

        void Find(string query)
        {
            search.Query = query;
            search.Hits.Clear();
            search.MatchAt = 0;
            search.FindJump = null;
            if (query.Length == 0)
                return;
            foreach (var f in patch.Files)
                for (var i = raw ? f.Start : f.Body; i < f.End; i++)
                    ScanCode(search, patch.Text(i, raw), i, 0);
            if (search.Hits.Count > 0)
                search.FindJump = search.Hits[0].Row;
        }

        void OpenFind()
        {
            if (!search.FindOpen && page.Root!.FocusManager.FocusedElement is { } source)
                search.BeforeFind = new(source);
            search.FindOpen = true;
            Find(search.Query);
            page.Invalidate();
            page.Root!.RequestAfterLayout(() =>
            {
                if (search.Input.Current is InputElement input && input.Focus())
                    input.SelectAll();
            });
        }

        public bool Key(KeyEvent e)
        {
            if (e.Modifiers == KeyModifiers.Control && e.PhysicalKey == PhysicalKey.KeyF && patch.Files.Length > 0)
                OpenFind();
            else if (e.Key == "Escape" && search.FindOpen)
                page.CloseFind(search);
            else if (e.Key == "Escape" && page.dialogExpanded)
                page.Update(() => page.dialogExpanded = false);
            else if (e.Key == "F3" && search.FindOpen)
                page.StepFind(search, e.Modifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
            else
                return false;
            return true;
        }

        Node FilePicker()
        {
            var count = patch.Files.Length == 1 ? Strings.PatchOneFile : Strings.PatchFileCount(patch.Files.Length);
            var button = page.DropdownButton(Dropdown.PatchFile, "patchFilePicker", count, Icon(L.List, 15));
            if (page.dropdown != Dropdown.PatchFile)
            {
                filter = "";
                limit = 100;
            }
            return page.DropdownField(Dropdown.PatchFile, button, Options);

            Div Options()
            {
                var matches = Enumerable
                    .Range(0, patch.Files.Length)
                    .Where(i => patch.Files[i].Path.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    .Take(limit + 1)
                    .ToArray();
                var list = ListBox(
                    "scroll patchOptions",
                    matches
                        .Take(limit)
                        .Select(i =>
                        {
                            var name = patch.Files[i].Path;
                            return page.DropdownChoice(name, i == current, () => Navigate(i), FileIcon(name), "patchChoice");
                        })
                );
                list.Key = filter;
                if (matches.Length > limit)
                    page.GrowAtEnd(list, () => limit += 100);
                if (matches.Length == 0)
                    list.Children.Add(T(Strings.NoMatchingFiles, "tiny muted"));
                var input = new Input
                {
                    Ref = filterInput,
                    Class = "searchInput grow patchFilter",
                    Placeholder = Strings.FilterFilesOrPaths,
                    AriaLabel = Strings.FilterFilesOrPaths,
                    Value = filter,
                    OnInput = e =>
                        page.Update(() =>
                        {
                            filter = e.Value;
                            limit = 100;
                        }),
                    OnKeyDown = e =>
                    {
                        if (e.IsComposing || e.Key != "Enter" || matches.Length == 0)
                            return;
                        e.StopPropagation();
                        e.PreventDefault();
                        page.CloseDropdown();
                        Navigate(matches[0]);
                    },
                };
                if (filterInput.Current == null)
                    page.Root!.RequestAfterLayout(() => filterInput.Current?.Focus());
                return Box("column patchMenu", Box("line find", Icon(L.Search, 14, "muted"), input), list);
            }
        }

        static Node Stats(int added, int deleted) => Box("line patchStats", T("+" + added, "addedText mono"), T("−" + deleted, "deletedText mono"));

        Node Toolbar()
        {
            Node Choice(string label, bool isRaw) =>
                Hit("line opMethod patchMode " + (isRaw ? "patchRaw" : "patchGrouped") + (raw == isRaw ? " modeOn" : ""), () => Mode(isRaw), T(label, "small"));
            return Box(
                "line patchTools",
                FilePicker(),
                Stats(patch.Added, patch.Deleted),
                Gap(),
                LabeledTool(
                    WrapIcon,
                    Strings.PatchWrap,
                    () =>
                        page.Update(() =>
                        {
                            wrapAnchor = layout?.RowAt(search.Scroll.OffsetY);
                            wrap = !wrap;
                            layout = null;
                        }),
                    "patchWrap" + (wrap ? " activeWrap" : "")
                ),
                Box("vline"),
                Box("line opMethods", Choice(Strings.PatchByFile, false), Choice(Strings.PatchRaw, true))
            );
        }

        Div Header(int file, bool pinned)
        {
            var navigation = pinned && patch.Files.Length > 1;
            var f = patch.Files[file];
            var name = f.Path.Length == 0 ? Strings.FullPatch : f.Path;
            var label = Hit(
                "line patchName grow",
                () => Toggle(file),
                Icon(folded.Contains(file) ? L.ChevronRight : L.ChevronDown, 14, "muted"),
                FileIcon(f.Path),
                T(name, "small strong grow")
            );
            label.AriaLabel = name;
            return Box(
                "line patchFile" + (pinned ? " patchPinned" : ""),
                FileHint(name, label),
                Stats(f.Added, f.Deleted),
                navigation ? T($"{file + 1} / {patch.Files.Length}", "tiny muted patchPosition") : null,
                navigation ? Tool(L.ArrowUp, Strings.PreviousFile, () => Navigate((file + patch.Files.Length - 1) % patch.Files.Length), "patchPrev") : null,
                navigation ? Tool(L.ArrowDown, Strings.NextFile, () => Navigate((file + 1) % patch.Files.Length), "patchNext") : null
            );
        }

        public Node View()
        {
            page.visiblePatch = this;
            var empty = patch.Files.Length == 0;
            var panel = Box(
                "modal patchDialog" + (page.dialogExpanded ? " expandedDialog" : ""),
                Box(
                    "line patchTitle",
                    Icon(L.FileCode, 19, "accent"),
                    T(Strings.FullPatch, "headline"),
                    T(revision.Short, "mono patchHash"),
                    Hint(revision.Subject, T(revision.Subject, "small muted grow")),
                    empty ? null : Tool(L.Search, Strings.PatchSearch + " (Ctrl+F)", OpenFind, "patchFind"),
                    empty ? null : LabeledTool(L.Copy, Strings.PatchCopy, () => page.RunReadOnly(Strings.PatchCopy, () => page.CopyToClipboard(patch.Raw)), "patchCopy"),
                    Box("vline"),
                    Tool(
                        page.dialogExpanded ? RestoreCodeIcon : FocusCodeIcon,
                        page.dialogExpanded ? Strings.RestoreSize : Strings.Maximize,
                        () => page.Update(() => page.dialogExpanded = !page.dialogExpanded),
                        "modalExpand"
                    ),
                    Tool(L.X, Strings.Close, page.RequestDismiss, "modalClose")
                ),
                empty ? null : Toolbar(),
                search.FindOpen ? page.FindBar(search, Find) : null,
                empty ? Box("empty grow", T(Strings.NoDiffToDisplayForThisCommit, "muted wrap")) : Content()
            );
            panel.Ref = page.dialogFrame;
            panel.Role = Role.Dialog;
            panel.AriaLabel = Strings.FullPatch;
            panel.TabIndex = -1;
            return panel;
        }
    }
}
