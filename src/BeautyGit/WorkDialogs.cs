namespace BeautyGit;

public sealed partial class MainPage
{
    static Node WorkNames(Change[] files, string[]? removed = null)
    {
        var deletions = removed?.ToHashSet() ?? [];
        return ListBox(
            "column scroll workNames",
            files.Select(f =>
                Box("line workName", FileIcon(f.Path), T(f.Path, "small grow wrap"), deletions.Contains(f.Path) ? T(f.Index == '?' ? "回收站" : "删除", "tiny error") : null)
            )
        );
    }

    string SideCaption(bool ours) =>
        data?.Rebase != null
            ? ours
                ? "采用变基目标侧"
                : "采用正在重放的提交"
            : ours
                ? "采用当前版本 (ours)"
                : "采用传入版本 (theirs)";

    void ReviewFiles(Change[] files, WorkAction action, bool wholeGroup = false) => Run("检查所选文件", async () =>
        {
            var source = repo!;
            var review = await source.ReviewWork(files, action, lifetime.Token);
            bool trash = action == WorkAction.Discard && review.Removed.Length > 0;
            bool onlyTrash = trash && review.Removed.Length == files.Length;
            string heading = action switch
            {
                WorkAction.Discard => wholeGroup ? "放弃所有未暂存更改"
                : onlyTrash ? "移至回收站"
                : "丢弃未暂存的更改",
                WorkAction.MarkResolved => "标记为已解决",
                _ => SideCaption(action == WorkAction.Ours),
            };
            string detail = action switch
            {
                WorkAction.Discard => (onlyTrash ? "" : "将跟踪文件恢复到暂存区版本，保留已暂存内容。")
                    + (trash ? "未跟踪文件将移至系统回收站。" : "")
                    + "本次运行期间可撤销最近一次丢弃。",
                WorkAction.MarkResolved => "将工作区里当前的内容或删除状态写入暂存区。请确认已清除冲突标记。",
                _ => "使用所选一侧的完整文件覆盖当前编辑，并将结果暂存。" + (review.Removed.Length > 0 ? $"该版本中不存在的 {review.Removed.Length} 个文件将被删除。" : ""),
            };
            string accept = action switch
            {
                WorkAction.Discard => onlyTrash ? "移至回收站" : "确认丢弃",
                WorkAction.MarkResolved => "标记并暂存",
                _ => "覆盖并暂存",
            };
            Show(
                heading,
                () =>
                    Box(
                        "form",
                        Box("line", Logo("branch", 15), T(data!.Branch, "small strong grow wrap"), T($"{files.Length} 个文件", "count")),
                        WorkNames(files, review.Removed),
                        T(detail, "small wrap")
                    ),
                accept,
                () => action == WorkAction.Discard ? DiscardFiles(source, review) : WithRefresh(() => source.ApplyWork(review, lifetime.Token))
            );
        });

    async Task DiscardFiles(Repository source, WorkReview review)
    {
        if (source != repo)
            throw new InvalidOperationException("仓库已切换，请重新选择文件。");
        bool stale = false;
        try
        {
            var backup = await source.DiscardWithUndo(review, lifetime.Token);
            if (discardBackups.Remove(source.Root, out var old))
                old.Dispose();
            discardBackups[source.Root] = backup;
        }
        catch (WorkReviewChangedException)
        {
            stale = true;
        }
        catch
        {
            // Preserve the actual Git error. Do not let a subsequent refresh hide it.
            checkWorkspace = true;
            throw;
        }

        // A completed or outdated review must never run a second time. In
        // particular, a failed preview does not mean the restore failed.
        Dismiss();
        try
        {
            var changes = await RefreshFiles();
            if (stale)
                error = "文件或暂存内容已变化，未丢弃更改。请检查最新差异。";
            else
            {
                var targets = review.Files.Select(f => f.Path).ToHashSet(Projects.Paths);
                if (changes.Any(c => c.Unstaged && targets.Contains(c.Path)))
                    error = "所选文件仍有未暂存的更改，请检查最新差异和编辑器的自动保存状态。";
                else
                    Notify(ToastKind.Success, $"已丢弃 {review.Files.Length} 个文件的更改", undo: discardBackups[source.Root]);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            checkWorkspace = true;
            error = (stale ? "文件已变化，未丢弃更改。" : "已执行丢弃操作。") + "工作区刷新失败，请按 F5 重试。" + ex.Message;
        }
    }

    void IgnoreMenu(Change[] files, MenuItem add, Action divider)
    {
        void Rule(string key, string title, IgnoreScope scope) => add(key, IgnoreFileIcon, title, () =>
            {
                string[] patterns = Repository.IgnoreRules(files, scope);
                Show(
                    "添加到 .gitignore",
                    () =>
                        Box(
                            "form",
                            T("将以下规则追加到仓库根目录的 .gitignore 文件。", "small wrap"),
                            ListBox("column scroll workNames", patterns.Select(p => T(p, "mono small wrap")))
                        ),
                    "添加规则",
                    () => WithRefresh(() => repo!.AddIgnored(files, scope, lifetime.Token))
                );
            });
        Rule("ignoreExact", files.Length == 1 ? "仅此文件" : $"仅所选 {files.Length} 个文件", IgnoreScope.Files);
        if (files.Length != 1)
            return;
        string path = files[0].Path;
        string ext = Path.GetExtension(path);
        bool folder = path.Contains('/');
        if (ext.Length > 0)
        {
            Rule("ignoreExt", "所有 *" + ext + " 文件", IgnoreScope.Extension);
            Rule("ignoreLocal", "仅同目录的 *" + ext + " 文件", IgnoreScope.ExtensionInFolder);
        }
        if (folder)
        {
            divider();
            Rule("ignoreFolder", "整个目录 " + path[..(path.LastIndexOf('/') + 1)], IgnoreScope.Folder);
        }
    }

    void AssumeFiles(Change[] files) =>
        Show(
            "暂时忽略本地修改",
            () =>
                Box(
                    "form",
                    WorkNames(files),
                    T("Git 将停止检查这些已跟踪文件的本地修改，文件仍保留在仓库中。拉取或切换分支前，请在「未暂存」右侧的更多按钮中恢复检测。", "small wrap")
                ),
            "忽略修改",
            () => WithRefresh(() => repo!.SetAssumed(files.Select(f => f.Path).ToArray(), true, lifetime.Token))
        );

    void ManageAssumed() => Run("读取已忽略文件", async () =>
        {
            var files = await repo!.AssumedFiles(lifetime.Token);
            string filter = "";
            async Task Restore(string[] names) => await WithRefresh(() => repo.SetAssumed(names, false, lifetime.Token));
            Node Item(string path) =>
                Box(
                    "line workName",
                    FileIcon(path),
                    T(path, "small wrap grow"),
                    DialogTask(
                        "恢复检测",
                        async () =>
                        {
                            await Restore([path]);
                            Dismiss();
                        },
                        null,
                        "flat accent restoreOne",
                        path
                    )
                );
            if (files.Length == 0)
            {
                Show("已忽略的跟踪文件", () => T("当前没有暂停检测的跟踪文件。", "small muted"));
                return;
            }
            Show(
                "已忽略的跟踪文件",
                () =>
                    Box(
                        "form",
                        Search("查找文件", filter, v => Update(() => filter = v), "assumedSearch"),
                        ListBox("column scroll assumedList", files.Where(f => Match(f, filter)).Select(Item))
                    ),
                "全部恢复检测",
                () => Restore(files)
            );
        });

    void ExternalWork(Change file, bool staged, string tool)
    {
        bool conflict = file.Conflict;
        Show(
            conflict ? "外部合并工具" : "外部差异工具",
            () => Box("form", WorkNames([file]), T($"打开 Git 配置的工具 {tool}。关闭外部工具后，工作区会自动刷新。", "small wrap")),
            "打开工具",
            () => WithRefresh(() => repo!.ExternalFileTool(file, staged, tool, lifetime.Token))
        );
    }

    void LfsMenu(Change file, bool staged, MenuItem add, Action divider)
    {
        var remotes = data!.Remotes;
        void Track(bool ext)
        {
            string pattern = ext ? "*" + Path.GetExtension(file.Path) : file.Path;
            Show(
                "用 Git LFS 跟踪",
                () => Box("form", T(pattern, "small strong wrap"), T("将更新 .gitattributes。请检查跟踪规则，再将规则和相应文件一起暂存。", "small wrap")),
                "添加跟踪规则",
                () => WithRefresh(() => repo!.TrackLfs(file, ext, lifetime.Token))
            );
        }
        if (!staged)
        {
            add("lfsFile", L.File, "跟踪此文件", () => Track(false));
            if (Path.GetExtension(file.Path) is { Length: > 1 } ext && ext.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_'))
                add("lfsExt", L.Layers, "跟踪 *" + ext, () => Track(true));
        }
        if (remotes.Length > 0)
        {
            divider();
            void Lock(bool unlock)
            {
                string remote = remotes[0];
                string action = unlock ? "解锁" : "锁定";
                Show(
                    "Git LFS " + action,
                    () =>
                        Box(
                            "form",
                            WorkNames([file]),
                            T($"将向所选远程的 LFS 服务请求{action}。", "small wrap"),
                            Field("远程仓库", RemoteField(Dropdown.LfsRemote, remotes, remote, n => Update(() => remote = n)))
                        ),
                    action,
                    () => WithRefresh(() => repo!.LockLfs(file, remote, unlock, lifetime.Token))
                );
            }
            add("lfsLock", L.Pin, "锁定文件", () => Lock(false));
            add("lfsUnlock", L.CircleX, "解锁文件", () => Lock(true));
        }
    }
}
