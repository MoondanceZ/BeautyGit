using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    (Revision Revision, FileDelta File)? commitFileMenu;
    (Revision Revision, string Path, bool Folder)? treeEntryMenu;

    void AttachCommitFileMenu(Div row, Revision revision, FileDelta file)
    {
        var onKey = row.OnKeyDown;
        row.OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Right || MenuVisible || dialog != null || busy != "")
                return;
            e.PreventDefault();
            e.StopPropagation();
            e.CurrentTarget?.Focus();
            OpenCommitFileMenu(revision, file, e.Position);
        };
        row.OnKeyDown = e =>
        {
            if (dialog != null || MenuVisible || busy != "")
            {
                onKey?.Invoke(e);
                return;
            }
            if (e.Key == "ContextMenu" || e.Key == "F10" && e.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                e.PreventDefault();
                e.StopPropagation();
                OpenCommitFileMenu(revision, file, e.CurrentTarget!.BoundingRect.Center);
            }
            else if (!CommitFileShortcut(e, revision, file, false))
                onKey?.Invoke(e);
        };
    }

    void OpenCommitFileMenu(Revision revision, FileDelta file, Point point)
    {
        OpenActions(point, menu => PopulateCommitFileMenu(revision, file, menu));
        if (actionMenu != null)
            commitFileMenu = (revision, file);
    }

    bool CommitFileShortcut(KeyEvent e, Revision revision, FileDelta file, bool inMenu)
    {
        if (!e.HasPrimaryModifier)
            return false;
        var shift = e.Modifiers.HasFlag(KeyModifiers.Shift);
        var key = e.Key.ToUpperInvariant();
        Action? run = null;
        if (key == "C")
            run = () => CopyCommitFilePath(file, shift);
        else if (key == "D" && shift && data?.Tools.Diff is { Length: > 0 } tool)
            run = () => ExternalCommitFile(revision, file, tool);
        if (run == null)
            return false;
        e.PreventDefault();
        e.StopPropagation();
        if (inMenu)
            CloseBranchMenu();
        run();
        return true;
    }

    void PopulateCommitFileMenu(Revision revision, FileDelta file, MenuItems menu)
    {
        var s = data!;
        var fullPath = repo!.WorkPath(file.Path);
        var exists = File.Exists(fullPath);
        var hasConflict = s.Changes.Any(c => c.Conflict);
        var canRestore = s.Head != null && !hasConflict;
        var canRestoreParent = canRestore && (revision.Parents.Length > 0 || file.Status == 'A');

        if (exists)
        {
            menu.Sub("openCommitFile", L.ExternalLink, Strings.Open, (add, _) =>
            {
                add("openDefault", L.ExternalLink, Strings.OpenWithDefaultApp, () => OpenCommitWorkFile(file.Path, defaultApp: true));
                add("openNotepad", L.SquarePen, Strings.OpenInNotepad, () => OpenCommitWorkFile(file.Path, defaultApp: false));
            });
        }
        if (!string.IsNullOrWhiteSpace(s.Tools.Diff))
            menu.Add("commitExternalDiff", SwitchIcon, Strings.ViewInExternalDiffTool, () => ExternalCommitFile(revision, file, s.Tools.Diff), "Ctrl+Shift+D");
        menu.Add("commitRevealFile", L.FolderOpen, Strings.CommitFileMenuShowInFileExplorer, () => RevealCommitWorkFile(file.Path));
        menu.Divider();

        menu.Add("commitFileHistory", L.Clock, Strings.FileHistory, () => FileHistory(file.Path));
        if (!file.Binary)
        {
            if (file.Status != 'D')
                menu.Add("commitFileBlame", BlameIcon, Strings.CommitFileMenuBlame, () => BlameView(revision.Id, file.Path, revision.Short));
            else if (revision.Parents.Length > 0)
            {
                var parent = revision.Parents[0];
                menu.Add("commitFileBlame", BlameIcon, Strings.BlamePreviousVersion, () => BlameView(parent, file.Previous ?? file.Path, parent[..Math.Min(8, parent.Length)]));
            }
        }
        menu.Add("commitSavePatch", L.Save, Strings.SaveAsPatch, () => ExportCommitFile(revision, file));

        if (canRestore)
        {
            menu.Divider();
            menu.Add("restoreThisVersion", L.RotateCcw, Strings.RestoreThisVersion, () => ConfirmRestoreCommitFile(revision, file, false));
            if (canRestoreParent)
                menu.Add("restoreParentVersion", L.Undo2, Strings.RestorePreviousVersion, () => ConfirmRestoreCommitFile(revision, file, true));
        }

        menu.Divider();
        menu.Add("commitCopyPath", L.Copy, Strings.CopyPath, () => CopyCommitFilePath(file, false), "Ctrl+C");
        menu.Add("commitCopyFull", FullPathIcon, Strings.CopyFullPath, () => CopyCommitFilePath(file, true), "Ctrl+Shift+C");
    }

    void CopyCommitFilePath(FileDelta file, bool full) => RunReadOnly(Strings.CopyPath, async () =>
        {
            await CopyToClipboard(full ? repo!.WorkPath(file.Path) : file.Path);
            Notify(ToastKind.Success, full ? Strings.FullPathCopied : Strings.RelativePathCopied);
        });

    void OpenCommitWorkFile(string relativePath, bool defaultApp) => RunReadOnly(Strings.OpenFile, () =>
        {
            var path = repo!.WorkPath(relativePath);
            if (!File.Exists(path))
                throw new FileNotFoundException(Strings.FileMissingFromTheCurrentWorkingTree);
            if (defaultApp)
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
                return Task.CompletedTask;
            }
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var start = new ProcessStartInfo(Path.Combine(folder, "notepad.exe")) { UseShellExecute = false };
            start.ArgumentList.Add(path);
            Process.Start(start)?.Dispose();
            return Task.CompletedTask;
        });

    void RevealCommitWorkFile(string relativePath) => RunReadOnly(Strings.LocateFile, () =>
        {
            var path = repo!.WorkPath(relativePath);
            var exists = File.Exists(path) || Directory.Exists(path);
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var start = new ProcessStartInfo(Path.Combine(folder, "explorer.exe")) { UseShellExecute = false };
            if (exists)
                start.ArgumentList.Add("/select,");
            else
                while (!Directory.Exists(path))
                    path = Path.GetDirectoryName(path) ?? throw new DirectoryNotFoundException(Strings.CommitFileMenuFolderNotFound);
            start.ArgumentList.Add(path);
            Process.Start(start)?.Dispose();
            return Task.CompletedTask;
        });

    void ExportCommitFile(Revision revision, FileDelta file) => Run(Strings.ExportFilePatch, async () =>
        {
            var baseName = Path.GetFileName(file.Path);
            var saved = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = Strings.SaveAsPatch,
                    SuggestedFileName = $"{baseName}-{revision.Short}.patch",
                    DefaultExtension = "patch",
                }
            );
            if (saved?.Path is not { Length: > 0 } path)
                return;
            ExportRepository(path, () => repo!.ExportCommitFilePatch(revision, file, path, lifetime.Token));
        });

    void ExternalCommitFile(Revision revision, FileDelta file, string tool)
    {
        Show(
            Strings.UseExternalDiffTool,
            () =>
                Box(
                    "form opForm",
                    Box("line", FileIcon(file.Path), T(file.Path, "small strong grow wrap"), T(revision.Short, "tiny mono accent")),
                    T(Strings.CompareThisFileAtThisCommitWith(tool), "small wrap")
                ),
            Strings.OpenTool,
            () => repo!.ExternalCommitFileDiff(revision, file, tool, lifetime.Token)
        );
    }

    void ConfirmRestoreCommitFile(Revision revision, FileDelta file, bool parentVersion)
    {
        var dialogTitle = parentVersion ? Strings.RestorePreviousVersion : Strings.RestoreThisVersion;
        var parentShort = revision.Parents.Length > 0 ? revision.Parents[0][..Math.Min(8, revision.Parents[0].Length)] : "";
        var description = !parentVersion
            ? file.Status == 'D'
                ? Strings.CommitDeletedThisFileRemoveItFrom(revision.Short)
                : Strings.RestoreThisFileFromUncommittedChangesWill(revision.Short)
            : revision.Parents.Length == 0 || file.Status == 'A'
                ? Strings.ThisFileWasAddedInRemoveIt(revision.Short)
                : file.Status == 'R' && file.Previous != null
                    ? Strings.ThisCommitRenamedToRestoreFromAnd(file.Previous, file.Path, parentShort, file.Previous, file.Path)
                    : Strings.RestoreThePreviousVersionUncommittedChangesWill(parentShort);
        Show(
            dialogTitle,
            () =>
                Box(
                    "form opForm",
                    Box(
                        "line",
                        FileIcon(file.Path),
                        T(file.Path, "small strong grow wrap"),
                        T(parentVersion && parentShort.Length > 0 ? parentShort : revision.Short, "tiny mono accent")
                    ),
                    T(description, "small wrap")
                ),
            Strings.RestoreFile,
            () =>
                ChangeRepository(
                    Strings.RestoreFile,
                    () => repo!.RestoreFileFromCommit(revision, file, parentVersion, lifetime.Token),
                    success: parentVersion ? Strings.RestoredPreviousVersionOf(Path.GetFileName(file.Path)) : Strings.RestoredFrom(Path.GetFileName(file.Path), revision.Short)
                )
        );
    }

    void AttachTreeEntryMenu(Div row, Revision revision, string rawPath, bool folder)
    {
        var path = rawPath.TrimEnd('/');
        if (path.Length == 0)
            return;
        var onKey = row.OnKeyDown;
        row.OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Right || MenuVisible || dialog != null || busy != "")
                return;
            e.PreventDefault();
            e.StopPropagation();
            e.CurrentTarget?.Focus();
            OpenTreeEntryMenu(revision, path, folder, e.Position);
        };
        row.OnKeyDown = e =>
        {
            if (dialog != null || MenuVisible || busy != "")
            {
                onKey?.Invoke(e);
                return;
            }
            if (e.Key == "ContextMenu" || e.Key == "F10" && e.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                e.PreventDefault();
                e.StopPropagation();
                OpenTreeEntryMenu(revision, path, folder, e.CurrentTarget!.BoundingRect.Center);
            }
            else if (!TreeEntryShortcut(e, path, false))
                onKey?.Invoke(e);
        };
    }

    void OpenTreeEntryMenu(Revision revision, string path, bool folder, Point point)
    {
        OpenActions(point, menu => PopulateTreeEntryMenu(revision, path, folder, menu));
        if (actionMenu != null)
            treeEntryMenu = (revision, path, folder);
    }

    bool TreeEntryShortcut(KeyEvent e, string path, bool inMenu)
    {
        if (!e.HasPrimaryModifier || e.Key.ToUpperInvariant() != "C")
            return false;
        var shift = e.Modifiers.HasFlag(KeyModifiers.Shift);
        e.PreventDefault();
        e.StopPropagation();
        if (inMenu)
            CloseBranchMenu();
        CopyRepoPath(path, shift);
        return true;
    }

    void PopulateTreeEntryMenu(Revision revision, string path, bool folder, MenuItems menu)
    {
        var s = data!;
        if (folder)
        {
            menu.Add("treeRevealFolder", L.FolderOpen, Strings.CommitFileMenuShowInFileExplorer, () => RevealCommitWorkFile(path));
            menu.Divider();
            menu.Add("treeFolderHistory", L.Clock, Strings.FolderHistory, () => FileHistory(path, directory: true));
            menu.Divider();
            menu.Add("treeCopyPath", L.Copy, Strings.CopyPath, () => CopyRepoPath(path, false), "Ctrl+C");
            menu.Add("treeCopyFull", FullPathIcon, Strings.CopyFullPath, () => CopyRepoPath(path, true), "Ctrl+Shift+C");
            return;
        }

        var fullPath = repo!.WorkPath(path);
        var exists = File.Exists(fullPath);
        var canRestore = s.Head != null && !s.Changes.Any(c => c.Conflict);

        if (exists)
        {
            menu.Sub("openTreeFile", L.ExternalLink, Strings.Open, (add, _) =>
            {
                add("openDefault", L.ExternalLink, Strings.OpenWithDefaultApp, () => OpenCommitWorkFile(path, defaultApp: true));
                add("openNotepad", L.SquarePen, Strings.OpenInNotepad, () => OpenCommitWorkFile(path, defaultApp: false));
            });
        }
        menu.Add("treeSaveAs", L.Save, Strings.SaveAs, () => ExportTreeFileAs(revision, path));
        menu.Add("treeRevealFile", L.FolderOpen, Strings.CommitFileMenuShowInFileExplorer, () => RevealCommitWorkFile(path));
        menu.Divider();

        menu.Add("treeFileHistory", L.Clock, Strings.FileHistory, () => FileHistory(path));
        menu.Add("treeFileBlame", BlameIcon, Strings.CommitFileMenuBlame, () => BlameView(revision.Id, path, revision.Short));

        if (canRestore)
        {
            menu.Divider();
            menu.Add("treeRestoreFile", L.RotateCcw, Strings.RestoreThisVersion, () => ConfirmRestoreCommitFile(revision, new FileDelta(path, null, 'M', 0, 0, false), false));
        }

        menu.Divider();
        menu.Add("treeCopyPath", L.Copy, Strings.CopyPath, () => CopyRepoPath(path, false), "Ctrl+C");
        menu.Add("treeCopyFull", FullPathIcon, Strings.CopyFullPath, () => CopyRepoPath(path, true), "Ctrl+Shift+C");
    }

    void CopyRepoPath(string relativePath, bool full) => RunReadOnly(Strings.CopyPath, async () =>
        {
            await CopyToClipboard(full ? repo!.WorkPath(relativePath) : relativePath);
            Notify(ToastKind.Success, full ? Strings.FullPathCopied : Strings.RelativePathCopied);
        });

    void ExportTreeFileAs(Revision revision, string relativePath) => Run(Strings.SaveAs, async () =>
        {
            var fileName = Path.GetFileName(relativePath);
            var ext = Path.GetExtension(fileName).TrimStart('.');
            var saved = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = Strings.SaveAs,
                    SuggestedFileName = fileName,
                    DefaultExtension = ext.Length > 0 ? ext : null,
                }
            );
            if (saved?.Path is not { Length: > 0 } path)
                return;
            ExportRepository(path, () => repo!.ExportCommitFileAs(revision, relativePath, path, lifetime.Token));
        });
}
