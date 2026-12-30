namespace BeautyGit;

public sealed partial class MainPage
{
    void CreateTagFromHead()
    {
        var s = data;
        if (s?.Head == null)
            return;
        var detached = s.Branch == "HEAD";
        var label = detached ? "分离 HEAD · " + s.Head[..8] : s.Branch;
        CreateTagDialog("HEAD", label, detached ? DetachIcon : Graphic("branch"));
    }

    void CreateTagDialog(string targetRef, string targetLabel, SvgDocument targetIcon, HistoryTarget? commit = null)
    {
        var remotes = data?.Remotes ?? [];
        var name = "";
        var note = "";
        var annotated = true;
        var pushAll = false;
        Node Choice(string cls, string label, bool active, Action pick) => Strategy(cls, label, active, pick);
        Node Form() =>
            Box(
                "form opForm",
                commit != null ? CommitCard(commit) : Box("line", Icon(targetIcon, 15, "muted"), T("标签位于", "muted small"), T(targetLabel, "medium small grow wrap")),
                Field("标签名", Txt("例如 v1.0.0", name, v => Update(() => name = v), "createName", submit: true)),
                Field(
                    "类型",
                    Box(
                        "line opMethods",
                        Choice("tagAnnotated", "附注标签", annotated, () => Update(() => annotated = true)),
                        Choice("tagLightweight", "轻量标签", !annotated, () => Update(() => annotated = false))
                    )
                ),
                annotated ? Field("标签描述", Txt("选填。", note, v => Update(() => note = v), "annotation", true)) : null,
                remotes.Length == 0
                    ? null
                    : Option("pushTagAll", remotes.Length == 1 ? $"推送到远程仓库（{remotes[0]}）" : $"推送到所有远程仓库（共 {remotes.Length} 个）", pushAll, () =>
                        Update(() =>
                        {
                            pushAll = !pushAll;
                            accept = pushAll ? "创建并推送" : "创建";
                        })
                    )
            );
        Show(
            "新建标签",
            Form,
            "创建",
            async () =>
            {
                var local = name.Trim();
                await repo!.CreateTag(targetRef, local, annotated, annotated ? note : null, lifetime.Token);
                showTags = true;
                // The local tag already exists. Never recreate it if a remote push fails.
                Dismiss();
                await WithRefresh(async () =>
                {
                    if (!pushAll || remotes.Length == 0)
                    {
                        Notify(ToastKind.Success, $"已创建标签 {local}");
                        return;
                    }
                    var pushed = await repo.PushTagToRemotes(local, remotes, ct: lifetime.Token);
                    if (pushed.Failed.Length > 0)
                        throw new InvalidOperationException($"本地标签 {local} 已创建，但推送未完成：" + string.Join("；", pushed.Failed.Select(f => $"{f.Remote}（{f.Error}）")));
                    Notify(ToastKind.Success, $"已创建并推送标签 {local}");
                });
                if (commit != null && data != null)
                {
                    var index = Array.FindIndex(data.History, r => r.Id == commit.Id);
                    if (index >= 0)
                    {
                        await Inspect(index);
                        centerCommit = commit.Id;
                    }
                }
            },
            () => !string.IsNullOrWhiteSpace(name)
        );
    }

    void TagMenu(string tag, MenuItems menu)
    {
        PopulateTagMenu(tag, null, menu.Add, menu.Divider, true);
        menu.Sub("copyTag", L.Copy, "复制", (add, _) =>
        {
            add("copyTagName", L.Tag, "标签名", () => CopyBranch(tag));
            add("copyTagSha", HashIcon, "完整提交哈希", () => CopyTagPart(tag, "sha"));
            add("copyTagShort", HashIcon, "短提交哈希", () => CopyTagPart(tag, "short"));
            add("copyTagMessage", L.MessageSquare, "标签描述", () => CopyTagPart(tag, "message"));
        });
    }

    void PopulateTagMenu(string tag, HistoryTarget? target, MenuItem add, Action divider, bool inSidebar)
    {
        var s = data!;
        var idle = s.Rebase == null && s.Pending == null;
        var ready = idle && !s.Merging && !s.Changes.Any(c => c.Conflict) && s.Head != null;
        var attached = s.LocalRefs.ContainsKey(s.Branch);
        if (idle)
        {
            add("newBranchFromTag", NewBranchIcon, "新建分支…", () => NewBranchFromTag(tag));
            divider();
        }
        if (s.Remotes.Length > 0)
            add("pushTag", L.Upload, $"推送 {tag}…", () => PushTagDialog(tag, target?.Id));
        if (ready && attached && (target == null || target.Id != s.Head))
            add("mergeTag", MergeIcon, $"合并 {tag} 到 {s.Branch}…", () => PreviewMerge(tag, isTag: true));
        add("deleteTag", L.Trash2, $"删除 {tag}…", () => ConfirmDeleteTag(tag, target?.Id), inSidebar ? "Delete" : null);
        divider();
        if (s.Head != null && (target == null || target.Id != s.Head))
            add("compareTag", SwitchIcon, "与当前 HEAD 比较", () => CompareTagWithHead(tag, target));
        add("compareTagRef", SplitIcon, "与其他分支或标签比较…", () => ChooseReference(tag, false, isTag: true));
        divider();
        add("archiveTag", L.Archive, "存档 (archive)…", () => ExportTag(tag));
        divider();
        if (inSidebar)
        {
            add("tagInfo", L.Info, "查看标签详情", () => ShowTagInfo(tag));
            add("locateTag", LocateIcon, "定位到提交", () => NavigateTag(tag));
        }
        else
            add("copyTag", L.Copy, "复制标签名", () => CopyBranch(tag));
    }

    void NewBranchFromTag(string tag)
    {
        var name = "";
        var checkout = false;
        var canCheckout = data is { Head: not null, Merging: false, Pending: null, Rebase: null } && !data.Changes.Any(c => c.Conflict);
        Node Form() =>
            Box(
                "form opForm",
                Box("line", Icon(L.Tag, 15, "gold"), T("起始标签", "muted small"), T(tag, "medium small grow wrap")),
                Field("分支名", Txt("例如 feature/release", name, v => Update(() => name = v), "createName", submit: true)),
                canCheckout
                    ? Option("switchAfter", "创建后切换到新分支", checkout, () =>
                        Update(() =>
                        {
                            checkout = !checkout;
                            accept = checkout ? "创建并切换" : "创建";
                        })
                    )
                    : null,
                checkout && data!.Changes.Length > 0
                    ? T(prefs.Sync.AutoStashBranches ? CheckoutStashHint : "Git 会保留能带到目标分支的修改，遇到覆盖风险时会停止切换。", "muted small wrap")
                    : null
            );
        Show(
            "新建分支",
            Form,
            "创建",
            async () =>
            {
                var local = name.Trim();
                Task Create() => repo!.CreateBranchAt("refs/tags/" + tag, local, checkout, lifetime.Token);
                if (checkout)
                    await ApplyCheckout(Create, prefs.Sync.AutoStashBranches);
                else
                    await WithRefresh(Create);
                RevealBranch(local);
                if (checkout)
                    await LocateBranch(local, lifetime.Token);
            },
            () => !string.IsNullOrWhiteSpace(name)
        );
    }

    void PushTagDialog(string tag, string? expectedCommit = null)
    {
        var remotes = data!.Remotes;
        if (remotes.Length == 0)
            return;
        void Send(string[] targets)
        {
            var label = targets.Length == 1 ? targets[0] : $"全部 {targets.Length} 个远程仓库";
            Show(
                "推送标签",
                () =>
                    Box(
                        "form opForm",
                        Box("line", T("标签名：", "muted small"), Icon(L.Tag, 15, "gold"), T(tag, "strong grow wrap")),
                        T($"将标签 {tag} 推送到 {label}。", "small wrap")
                    ),
                "推送",
                () =>
                    WithRefresh(async () =>
                    {
                        var result = await repo!.PushTagToRemotes(tag, targets, expectedCommit, lifetime.Token);
                        if (result.Failed.Length > 0)
                            throw new InvalidOperationException($"推送标签 {tag} 未全部完成：" + string.Join("；", result.Failed.Select(f => $"{f.Remote}（{f.Error}）")));
                        Notify(ToastKind.Success, $"已推送标签 {tag} 至 {label}");
                    })
            );
        }
        if (remotes.Length == 1)
        {
            Send([remotes[0]]);
            return;
        }
        Show("推送标签 " + tag, () =>
            Box(
                "form",
                T("选择要推送的目标远程仓库：", "small muted"),
                ListBox(
                    "picker",
                    remotes
                        .Select(r => Btn(r, () => Send([r]), L.Cloud, "flat"))
                        .Append(Btn($"推送到所有远程仓库（共 {remotes.Length} 个）", () => Send(remotes), L.Upload, "flat accent"))
                )
            )
        );
    }

    void ConfirmDeleteTag(string tag, string? expectedCommit = null)
    {
        var remotes = data!.Remotes;
        var deleteRemote = false;
        Show(
            "删除标签确认",
            () =>
                Box(
                    "form opForm",
                    Box("line", T("标签名：", "muted small"), Icon(L.Tag, 15, "gold"), T(tag, "strong grow wrap")),
                    remotes.Length == 0
                        ? T("将删除本地标签。", "small muted wrap")
                        : Box(
                            "column opChecks",
                            Option(
                                "deleteRemoteTag",
                                remotes.Length == 1 ? $"同时删除远程仓库中的此标签（{remotes[0]}）" : $"同时删除所有远程仓库中的此标签（共 {remotes.Length} 个）",
                                deleteRemote,
                                () =>
                                    Update(() =>
                                    {
                                        deleteRemote = !deleteRemote;
                                        accept = deleteRemote ? "删除本地和远程标签" : "删除";
                                    }),
                                true
                            ),
                            T(
                                deleteRemote ? "删除远程标签会影响其他成员，且无法撤销。" : "仅删除本地标签，远程仓库中的标签会保留。",
                                deleteRemote ? "small error wrap" : "small muted wrap"
                            )
                        )
                ),
            "删除",
            async () =>
            {
                await repo!.DeleteLocalTag(tag, expectedCommit, lifetime.Token);
                // The local step has completed. Never retry it on a remote failure.
                Dismiss();
                await WithRefresh(async () =>
                {
                    if (!deleteRemote || remotes.Length == 0)
                    {
                        Notify(ToastKind.Success, $"已删除本地标签 {tag}");
                        return;
                    }
                    var result = await repo.DeleteRemoteTag(tag, remotes, lifetime.Token);
                    if (result.Failed.Length > 0)
                        throw new InvalidOperationException($"本地标签 {tag} 已删除，远程删除未完成：" + string.Join("；", result.Failed.Select(f => $"{f.Remote}（{f.Error}）")));
                    Notify(ToastKind.Success, $"已删除本地及远程标签 {tag}");
                });
            }
        );
    }

    void CompareTagWithHead(string tag, HistoryTarget? target)
    {
        if (target != null)
            CompareRevision(target);
        else
            CompareRefs("HEAD", data!.Branch, "refs/tags/" + tag, tag);
    }

    void ExportTag(string tag) => Run("导出标签存档", async () =>
        {
            var file = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = "导出标签 ZIP 存档",
                    SuggestedFileName = repo!.Name + "-" + tag.Replace('/', '-') + ".zip",
                    DefaultExtension = "zip",
                }
            );
            if (file?.Path is not { Length: > 0 } path)
                return;
            await repo.ArchiveTag(tag, path, lifetime.Token);
            Notify(ToastKind.Success, "已导出 " + Path.GetFileName(path));
        });

    async void NavigateTag(string tag)
    {
        if (busy != "")
            return;
        branchLookup?.Cancel();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        branchLookup = source;
        error = null;
        notice = "";
        try
        {
            await LocateTag(tag, source.Token);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!source.IsCancellationRequested)
                error = ex.Message;
        }
        finally
        {
            if (branchLookup == source)
                branchLookup = null;
            if (IsMounted)
                Invalidate();
        }
    }

    void ShowTagInfo(string tag) => Run("读取标签", async () =>
        {
            var info = await repo!.TagInfo(tag);
            Show("标签详情", () => Box("form", Box("line", Icon(L.Tag, 16, "gold"), T(tag, "strong grow"), CopyButton(tag, "复制标签名")), Document(info.TrimEnd(), false)));
        });

    void CopyTagPart(string tag, string part) => Run("复制标签信息", async () =>
        {
            var meta = await repo!.ReadTag(tag, lifetime.Token);
            var text = part switch
            {
                "sha" => meta.CommitId,
                "short" => meta.CommitId[..Math.Min(8, meta.CommitId.Length)],
                "message" => meta.Message,
                _ => tag,
            };
            if (part == "message" && string.IsNullOrWhiteSpace(text))
            {
                Notify(ToastKind.Info, $"标签 {tag} 没有描述内容");
                return;
            }
            await Platform.Clipboard.SetTextAsync(text);
            Notify(
                ToastKind.Success,
                part switch
                {
                    "sha" => "已复制完整提交哈希",
                    "short" => "已复制短提交哈希",
                    "message" => "已复制标签描述",
                    _ => "已复制标签名",
                }
            );
        });
}
