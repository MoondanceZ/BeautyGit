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
                annotated ? Field("标签描述（可选）", Txt("输入标签描述", note, v => note = v, "annotation", multi: true, autoGrow: true)) : null,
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
                    CheckTagResult(pushed, $"本地标签 {local} 已创建", "推送");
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
            () => !string.IsNullOrWhiteSpace(name),
            hasEdits: () => !string.IsNullOrWhiteSpace(note)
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
                canCheckout ? SwitchAfterOption(checkout, value => checkout = value) : null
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

    static void CheckTagResult(TagSyncResult result, string summary, string operation)
    {
        if (result.Failed.Length == 0)
            return;
        var failures = result.Failed.Select(f => $"{f.Remote} · {SafeDiagnostic(f.Error)}");
        throw new InvalidOperationException($"{summary}，{result.Failed.Length} 个远程仓库{operation}失败\n" + string.Join("\n", failures));
    }

    Node TagHeading(string tag, string label) =>
        Box("line tagHeading", Icon(L.Tag, 16, "gold"), T(tag, "strong grow wrap selectable"), T(label, "small muted"), CopyButton(tag, "复制标签名"));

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
                () => Box("form opForm", TagHeading(tag, "本地标签"), Box("line", Icon(L.Cloud, 16, "muted"), T("推送到", "small muted"), T(label, "medium small grow wrap"))),
                "推送",
                () =>
                    WithRefresh(async () =>
                    {
                        var result = await repo!.PushTagToRemotes(tag, targets, expectedCommit, lifetime.Token);
                        CheckTagResult(result, $"标签 {tag}", "推送");
                        Notify(ToastKind.Success, $"已推送标签 {tag} 至 {label}");
                    })
            );
        }
        if (remotes.Length == 1)
        {
            Send([remotes[0]]);
            return;
        }
        void Select(string remote) => Send([remote]);
        ShowPicker(
            "推送标签 " + tag,
            remotes,
            Select,
            (remote, active, click) => PickerRow(remote, L.Cloud, active, click),
            remote => remote,
            "搜索远程仓库",
            footer: () => Btn($"推送到所有远程仓库（共 {remotes.Length} 个）", () => Send(remotes), L.Upload, "flat accent pushAllRemotes")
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
                    TagHeading(tag, "本地标签"),
                    remotes.Length == 0
                        ? T("将删除本地标签。", "small muted wrap")
                        : Option(
                            "deleteRemoteTag",
                            remotes.Length == 1 ? $"同时删除远程标签（{remotes[0]}）" : $"同时删除全部 {remotes.Length} 个远程仓库中的此标签",
                            deleteRemote,
                            () =>
                                Update(() =>
                                {
                                    deleteRemote = !deleteRemote;
                                    accept = deleteRemote ? "删除本地和远程标签" : "删除";
                                }),
                            danger: true,
                            note: "会影响其他成员，删除后无法撤销。"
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
                    CheckTagResult(result, $"本地标签 {tag} 已删除", "删除");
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
            var info = await repo!.ReadTagOverview(tag, lifetime.Token);
            Show("标签详情", () =>
                Box(
                    "form opForm",
                    TagHeading(tag, info.Annotated ? "附注标签" : "轻量标签"),
                    info.Tagger.Length == 0 ? null : Box("line", Icon(L.User, 15, "muted"), T(info.Tagger, "small muted grow wrap selectable"), T(info.Date, "tiny")),
                    info.Message.Length == 0 ? null : Box("column scroll tagNotes", T(info.Message, "small wrap selectable")),
                    info.Commit is { } commit
                        ? Box(
                            "column commitCard",
                            Box(
                                "line",
                                Icon(PickCommitIcon, 16, "accent"),
                                Hint(commit.Id, T(commit.Short, "small mono accent")),
                                CopyButton(commit.Id, "复制提交哈希"),
                                T(commit.Author, "small muted grow wrap"),
                                T(commit.When.ToString("yyyy-MM-dd HH:mm"), "tiny")
                            ),
                            T(commit.Subject, "strong wrap small")
                        )
                        : null
                )
            );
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
