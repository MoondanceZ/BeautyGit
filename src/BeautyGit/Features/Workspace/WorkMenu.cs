namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument IgnoreFileIcon = BranchIcon("M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18M5.6 5.6l12.8 12.8");
    static readonly SvgDocument BlameIcon = BranchIcon("M4 5h4m4 0h8M4 10h4m4 0h8M4 15h4m4 0h8M4 20h4m4 0h8");
    static readonly SvgDocument FullPathIcon = BranchIcon("M5 15H3V4a1 1 0 0 1 1-1h11v2M8 9a1 1 0 0 1 1-1h11a1 1 0 0 1 1 1v11a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1Zm4 4h5v5m0-5-5 5");
    bool selectionConflict;

    sealed record FileTarget(Change[] Files, bool Staged)
    {
        public bool Conflict => Files[0].Conflict;
        public bool Single => Files.Length == 1;
    }

    FileTarget? workMenu;

    FileTarget TargetFiles(Change file, Change[] group, bool index) =>
        new(
            selectionConflict == file.Conflict && selectionIndex == index && workSelection.Contains(file.Path)
                ? group.Where(c => workSelection.Contains(c.Path)).ToArray()
                : [file],
            index
        );

    void EnableFileSelection(Div row, Change file, WorkGroup section, bool index)
    {
        var group = section.Visible;
        row.AriaLabel = file.Path;
        row.OnClick = e =>
        {
            e.StopPropagation();
            if (MenuVisible || e.Button is PointerButtons.Right or PointerButtons.Middle)
                return;
            if (selectionIndex != index || selectionConflict != file.Conflict)
                ClearFileSelection();
            selectionConflict = file.Conflict;
            selectionIndex = index;
            if (file.Conflict && !e.Modifiers.HasFlag(KeyModifiers.Control) && !e.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                ClearFileSelection();
                QueryRepository(token => PreviewChange(file, token: token));
                return;
            }
            if (workSelection.Count == 0 && !file.Conflict && picked != null && index == stagedSide)
            {
                workSelection.Add(picked.Path);
                workAnchor = picked.Path;
            }
            workSelection = ExtendSelection(group.Select(c => c.Path).ToArray(), workSelection, file.Path, ref workAnchor, e.Modifiers);
            var focus = workSelection.Contains(file.Path) ? file : group.FirstOrDefault(c => workSelection.Contains(c.Path));
            if (focus == null || file.Conflict)
            {
                Invalidate();
                return;
            }
            ViewChange(focus, index);
        };
        row.OnKeyDown = e =>
        {
            if (dialog != null || busy != "" || MenuVisible)
                return;
            if (ListKey(e, out var all))
                MoveFile(e, file, section, index, all);
            else
                FileShortcut(e, TargetFiles(file, group, index), false);
        };
        AttachActions(row, menu => BuildFileMenu(menu, TargetFiles(file, group, index)));
    }

    bool FileShortcut(KeyEvent e, FileTarget target, bool inMenu)
    {
        var key = e.Key.ToUpperInvariant();
        var shift = e.Modifiers.HasFlag(KeyModifiers.Shift);
        Action? run = null;
        if (e.HasPrimaryModifier && key == "C")
            run = () => CopyFilePaths(target.Files, shift);
        else if (
            e.HasPrimaryModifier
            && shift
            && key == "D"
            && target.Single
            && target.Files[0].Index != '?'
            && (target.Conflict ? data!.Tools.Merge : data!.Tools.Diff) is { Length: > 0 } tool
        )
            run = () => ExternalWork(target.Files[0], target.Staged, tool);
        else if (inMenu && key is not ("DELETE" or "BACKSPACE") && !(key == " " && menuIndex < 0 && openChild == null))
            return false;
        else if (!e.HasPrimaryModifier && key is "ENTER" or " ")
        {
            if (!target.Conflict)
                run = () => StageTarget(target);
            else if (target.Single)
                run = () => QueryRepository(token => PreviewChange(target.Files[0], token: token));
        }
        else if (!target.Staged && !target.Conflict && !e.HasPrimaryModifier && key is "DELETE" or "BACKSPACE")
            run = () => ReviewFiles(target.Files, WorkAction.Discard);
        else if (key == "ESCAPE" && workSelection.Count > 0)
            run = () => Update(ClearFileSelection);
        if (run == null)
            return false;
        e.PreventDefault();
        e.StopPropagation();
        if (inMenu)
            CloseBranchMenu();
        run();
        return true;
    }

    void StageTarget(FileTarget target) =>
        ChangeFiles(target.Staged ? Strings.Unstage : Strings.StageFiles, source => source.StageFiles(target.Files, target.Staged, lifetime.Token));

    void BuildFileMenu(MenuItems menu, FileTarget target)
    {
        workMenu = target;
        var s = data!;
        var files = target.Files;
        var file = files[0];
        bool staged = target.Staged,
            single = target.Single,
            conflict = target.Conflict;
        var exists = single && File.Exists(repo!.WorkPath(file.Path));
        if (single)
        {
            ClearFileSelection();
            workSelection.Add(file.Path);
            workAnchor = file.Path;
            selectionIndex = staged;
            selectionConflict = conflict;
            if (!conflict && (file != picked || stagedSide != staged))
                ViewChange(file, staged);
        }
        string Count(string verb) => single ? verb : Strings.WorkMenuFiles(verb, files.Length);
        if (single)
        {
            if (!conflict)
                menu.Add("viewDiff", L.FileCode, Strings.WorkMenuExpandDiff, () => ViewChange(file, staged, true));
            if (exists)
                menu.Add("editFile", L.SquarePen, Strings.OpenInNotepad, () => OpenWorkFile(file, false));
            menu.Add("revealFile", L.FolderOpen, Strings.ShowInFileExplorer, () => OpenWorkFile(file, true));
            var tool = conflict ? s.Tools.Merge : s.Tools.Diff;
            if (!string.IsNullOrWhiteSpace(tool) && file.Index != '?')
                menu.Add(
                    "externalDiff",
                    SwitchIcon,
                    conflict ? Strings.UseExternalMergeTool : Strings.WorkMenuUseExternalDiffTool,
                    () => ExternalWork(file, staged, tool),
                    "Ctrl+Shift+D"
                );
            menu.Divider();
        }
        if (conflict)
        {
            if (single && exists && file.Index != 'D' && file.Tree != 'D')
                menu.Add("resolve", MergeIcon, Strings.OpenConflictEditor, () => QueryRepository(token => PreviewChange(file, token: token)), "Enter");
            menu.Add("ours", L.ArrowLeft, SideCaption(true), () => ReviewFiles(files, WorkAction.Ours));
            menu.Add("theirs", L.ChevronsRight, SideCaption(false), () => ReviewFiles(files, WorkAction.Theirs));
            menu.Add("resolved", L.CircleCheck, Count(Strings.MarkResolvedAndStage), () => ReviewFiles(files, WorkAction.MarkResolved));
        }
        else
        {
            menu.Add("stageFile", staged ? L.Minus : L.Plus, Count(staged ? Strings.Unstage : Strings.Stage), () => StageTarget(target), "Space");
            if (!staged)
                menu.Add(
                    "discardFile",
                    L.Undo2,
                    Count(files.All(f => f.Index == '?') ? Strings.Recycle : Strings.FileExplorerDiscardChanges),
                    () => ReviewFiles(files, WorkAction.Discard),
                    "Delete"
                );
            if (s.Head != null && !s.Merging && s.Pending == null && s.Rebase == null && !s.Changes.Any(x => x.Conflict))
                menu.Add("stashFiles", StashIcon, single ? Strings.StashFile : Strings.StashSelectedFiles(files.Length), () => StashDialog(files));
            menu.Add("saveFilePatch", L.Save, Strings.SaveAsPatch, () => ExportFiles(target));
            if (staged)
                menu.Add("fileAI", L.Sparkles, Strings.GenerateMessageForSelectedFiles, () => GenerateMessage(files));
            if (!staged && files.All(f => f.Index == '?'))
                menu.Sub("ignoreFiles", IgnoreFileIcon, Strings.AddToGitignore, (add, divider) => IgnoreMenu(files, add, divider));
            if (!staged && files.All(c => c is { Index: ' ', Tree: 'M' }))
                menu.Add("assume", IgnoreFileIcon, Strings.IgnoreLocalChangesTemporarily, () => AssumeFiles(files));
            if (single && exists && s.Tools.Lfs && (!staged || s.Remotes.Length > 0) && file.Path != ".gitattributes")
                menu.Sub("fileLfs", L.Package, "Git LFS", (add, divider) => LfsMenu(file, staged, add, divider));
        }
        if (single && s.Head != null && file.Index is not ('?' or 'A' or 'C') && !conflict)
        {
            menu.Divider();
            var path = file.Index == 'R' ? file.From ?? file.Path : file.Path;
            menu.Add("fileHistory", L.Clock, Strings.FileHistory, () => FileHistory(path));
            menu.Add("fileBlame", BlameIcon, Strings.BlameHEAD, () => BlameView(s.Head, path));
        }
        menu.Divider();
        menu.Add("copyPath", L.Copy, Strings.CopyRelativePath, () => CopyFilePaths(files, false), "Ctrl+C");
        menu.Add("copyFull", FullPathIcon, Strings.CopyFullPath, () => CopyFilePaths(files, true), "Ctrl+Shift+C");
    }

    void CopyFilePaths(Change[] files, bool full) => RunReadOnly(Strings.CopyPath, async () =>
        {
            var paths = string.Join(Environment.NewLine, files.Select(c => full ? repo!.WorkPath(c.Path) : c.Path));
            await CopyToClipboard(paths);
        });

    void OpenWorkFile(Change file, bool reveal, bool defaultApp = false) => RunReadOnly(reveal ? Strings.LocateFile : Strings.OpenFile, () =>
        {
            var path = repo!.WorkPath(file.Path);
            var exists = File.Exists(path) || Directory.Exists(path);
            if (!exists && !reveal)
                throw new FileNotFoundException(Strings.FileMissingRefreshTheWorkingTree);
            if (defaultApp && !reveal)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
                return Task.CompletedTask;
            }
            var folder = Environment.GetFolderPath(reveal ? Environment.SpecialFolder.Windows : Environment.SpecialFolder.System);
            var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(folder, reveal ? "explorer.exe" : "notepad.exe")) { UseShellExecute = false };
            if (reveal && exists)
                start.ArgumentList.Add("/select,");
            if (reveal && !exists)
                while (!Directory.Exists(path))
                    path = Path.GetDirectoryName(path) ?? throw new DirectoryNotFoundException(Strings.CommitFileMenuFolderNotFound);
            start.ArgumentList.Add(path);
            System.Diagnostics.Process.Start(start)?.Dispose();
            return Task.CompletedTask;
        });

    void ExportFiles(FileTarget target) => Run(Strings.ExportSelectedFiles, async () =>
        {
            var file = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = Strings.SaveAsPatch,
                    SuggestedFileName = (target.Single ? target.Files[0].Name : repo!.Name) + (target.Staged ? "-staged" : "-work") + ".patch",
                    DefaultExtension = "patch",
                }
            );
            if (file?.Path is { Length: > 0 } path)
                ExportRepository(path, () => repo!.ExportWorkPatch(target.Files, target.Staged, path, lifetime.Token));
        });
}
