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
            menu.Sub("openCommitFile", L.ExternalLink, "打开", (add, _) =>
            {
                add("openDefault", L.ExternalLink, "用默认程序打开", () => OpenCommitWorkFile(file.Path, defaultApp: true));
                add("openNotepad", L.SquarePen, "用记事本打开", () => OpenCommitWorkFile(file.Path, defaultApp: false));
            });
        }
        if (!string.IsNullOrWhiteSpace(s.Tools.Diff))
            menu.Add("commitExternalDiff", SwitchIcon, "使用外部对比工具查看", () => ExternalCommitFile(revision, file, s.Tools.Diff), "Ctrl+Shift+D");
        menu.Add("commitRevealFile", L.FolderOpen, "在文件资源管理器中查看", () => RevealCommitWorkFile(file.Path));
        menu.Divider();

        menu.Add("commitFileHistory", L.Clock, "文件历史", () => FileHistory(file.Path));
        if (!file.Binary)
        {
            if (file.Status != 'D')
                menu.Add("commitFileBlame", BlameIcon, "逐行追溯 (blame)", () => BlameView(revision.Id, file.Path, revision.Short));
            else if (revision.Parents.Length > 0)
            {
                var parent = revision.Parents[0];
                menu.Add("commitFileBlame", BlameIcon, "逐行追溯 (上一版本)", () => BlameView(parent, file.Previous ?? file.Path, parent[..Math.Min(8, parent.Length)]));
            }
        }
        menu.Add("commitSavePatch", L.Save, "另存为补丁…", () => ExportCommitFile(revision, file));

        if (canRestore)
        {
            menu.Divider();
            menu.Add("restoreThisVersion", L.RotateCcw, "重置文件到该版本", () => ConfirmRestoreCommitFile(revision, file, false));
            if (canRestoreParent)
                menu.Add("restoreParentVersion", L.Undo2, "重置文件到上一版本", () => ConfirmRestoreCommitFile(revision, file, true));
        }

        menu.Divider();
        menu.Add("commitCopyPath", L.Copy, "复制路径", () => CopyCommitFilePath(file, false), "Ctrl+C");
        menu.Add("commitCopyFull", FullPathIcon, "复制完整路径", () => CopyCommitFilePath(file, true), "Ctrl+Shift+C");
    }

    void CopyCommitFilePath(FileDelta file, bool full) => Run("复制路径", async () =>
        {
            await CopyToClipboard(full ? repo!.WorkPath(file.Path) : file.Path);
            Notify(ToastKind.Success, full ? "已复制完整路径" : "已复制相对路径");
        });

    void OpenCommitWorkFile(string relativePath, bool defaultApp) => Run("打开文件", () =>
        {
            var path = repo!.WorkPath(relativePath);
            if (!File.Exists(path))
                throw new FileNotFoundException("当前工作区中不存在该文件。");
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

    void RevealCommitWorkFile(string relativePath) => Run("定位文件", () =>
        {
            var path = repo!.WorkPath(relativePath);
            var exists = File.Exists(path) || Directory.Exists(path);
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var start = new ProcessStartInfo(Path.Combine(folder, "explorer.exe")) { UseShellExecute = false };
            if (exists)
                start.ArgumentList.Add("/select,");
            else
                while (!Directory.Exists(path))
                    path = Path.GetDirectoryName(path) ?? throw new DirectoryNotFoundException("找不到所在目录。");
            start.ArgumentList.Add(path);
            Process.Start(start)?.Dispose();
            return Task.CompletedTask;
        });

    void ExportCommitFile(Revision revision, FileDelta file) => Run("导出文件补丁", async () =>
        {
            var baseName = Path.GetFileName(file.Path);
            var saved = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = "另存为补丁",
                    SuggestedFileName = $"{baseName}-{revision.Short}.patch",
                    DefaultExtension = "patch",
                }
            );
            if (saved?.Path is not { Length: > 0 } path)
                return;
            await repo!.ExportCommitFilePatch(revision, file, path, lifetime.Token);
            Notify(ToastKind.Success, "已导出 " + Path.GetFileName(path));
        });

    void ExternalCommitFile(Revision revision, FileDelta file, string tool)
    {
        Show(
            "使用外部对比工具",
            () =>
                Box(
                    "form opForm",
                    Box("line", FileIcon(file.Path), T(file.Path, "small strong grow wrap"), T(revision.Short, "tiny mono accent")),
                    T($"将使用 Git 配置的外部工具 {tool} 对比此提交中的该文件。", "small wrap")
                ),
            "打开工具",
            () => repo!.ExternalCommitFileDiff(revision, file, tool, lifetime.Token)
        );
    }

    void ConfirmRestoreCommitFile(Revision revision, FileDelta file, bool parentVersion)
    {
        var dialogTitle = parentVersion ? "重置文件到上一版本" : "重置文件到该版本";
        var parentShort = revision.Parents.Length > 0 ? revision.Parents[0][..Math.Min(8, revision.Parents[0].Length)] : "";
        var description = !parentVersion
            ? file.Status == 'D'
                ? $"此提交（{revision.Short}）删除了该文件。确认后将从当前工作区移除此文件（不会自动暂存）。"
                : $"将当前工作区中的该文件恢复为提交 {revision.Short} 的版本，本地未提交的修改将被覆盖（不会自动暂存）。"
            : revision.Parents.Length == 0 || file.Status == 'A'
                ? $"该文件是在提交 {revision.Short} 中新增的。确认后将从当前工作区移除此文件（不会自动暂存）。"
                : file.Status == 'R' && file.Previous != null
                    ? $"此提交将 {file.Previous} 重命名为 {file.Path}。确认后将恢复上一版本（{parentShort}）的 {file.Previous}，并移除工作区中的 {file.Path}。"
                    : $"将当前工作区中的该文件恢复为上一版本（{parentShort}）的内容，本地未提交的修改将被覆盖（不会自动暂存）。";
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
            "重置文件",
            async () =>
            {
                await WithRefresh(() => repo!.RestoreFileFromCommit(revision, file, parentVersion, lifetime.Token));
                Notify(
                    ToastKind.Success,
                    parentVersion ? $"已将 {Path.GetFileName(file.Path)} 重置到上一版本" : $"已将 {Path.GetFileName(file.Path)} 重置到 {revision.Short} 版本"
                );
            }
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
            menu.Add("treeRevealFolder", L.FolderOpen, "在文件资源管理器中查看", () => RevealCommitWorkFile(path));
            menu.Divider();
            menu.Add("treeFolderHistory", L.Clock, "目录内容变更历史", () => FileHistory(path, directory: true));
            menu.Divider();
            menu.Add("treeCopyPath", L.Copy, "复制路径", () => CopyRepoPath(path, false), "Ctrl+C");
            menu.Add("treeCopyFull", FullPathIcon, "复制完整路径", () => CopyRepoPath(path, true), "Ctrl+Shift+C");
            return;
        }

        var fullPath = repo!.WorkPath(path);
        var exists = File.Exists(fullPath);
        var canRestore = s.Head != null && !s.Changes.Any(c => c.Conflict);

        if (exists)
        {
            menu.Sub("openTreeFile", L.ExternalLink, "打开", (add, _) =>
            {
                add("openDefault", L.ExternalLink, "用默认程序打开", () => OpenCommitWorkFile(path, defaultApp: true));
                add("openNotepad", L.SquarePen, "用记事本打开", () => OpenCommitWorkFile(path, defaultApp: false));
            });
        }
        menu.Add("treeSaveAs", L.Save, "另存为…", () => ExportTreeFileAs(revision, path));
        menu.Add("treeRevealFile", L.FolderOpen, "在文件资源管理器中查看", () => RevealCommitWorkFile(path));
        menu.Divider();

        menu.Add("treeFileHistory", L.Clock, "文件历史", () => FileHistory(path));
        menu.Add("treeFileBlame", BlameIcon, "逐行追溯 (blame)", () => BlameView(revision.Id, path, revision.Short));

        if (canRestore)
        {
            menu.Divider();
            menu.Add("treeRestoreFile", L.RotateCcw, "重置文件到该版本", () => ConfirmRestoreCommitFile(revision, new FileDelta(path, null, 'M', 0, 0, false), false));
        }

        menu.Divider();
        menu.Add("treeCopyPath", L.Copy, "复制路径", () => CopyRepoPath(path, false), "Ctrl+C");
        menu.Add("treeCopyFull", FullPathIcon, "复制完整路径", () => CopyRepoPath(path, true), "Ctrl+Shift+C");
    }

    void CopyRepoPath(string relativePath, bool full) => Run("复制路径", async () =>
        {
            await CopyToClipboard(full ? repo!.WorkPath(relativePath) : relativePath);
            Notify(ToastKind.Success, full ? "已复制完整路径" : "已复制相对路径");
        });

    void ExportTreeFileAs(Revision revision, string relativePath) => Run("另存为", async () =>
        {
            var fileName = Path.GetFileName(relativePath);
            var ext = Path.GetExtension(fileName).TrimStart('.');
            var saved = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = "另存为",
                    SuggestedFileName = fileName,
                    DefaultExtension = ext.Length > 0 ? ext : null,
                }
            );
            if (saved?.Path is not { Length: > 0 } path)
                return;
            await repo!.ExportCommitFileAs(revision, relativePath, path, lifetime.Token);
            Notify(ToastKind.Success, "已保存 " + Path.GetFileName(path));
        });
}
