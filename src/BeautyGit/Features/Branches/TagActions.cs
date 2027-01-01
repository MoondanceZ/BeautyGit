namespace BeautyGit;

public sealed partial class MainPage
{
    void CreateTagFromHead()
    {
        var s = data;
        if (s?.Head == null)
            return;
        var detached = s.Branch == "HEAD";
        var label = detached ? Strings.DetachedHEAD + s.Head[..8] : s.Branch;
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
                commit != null ? CommitCard(commit) : Box("line", Icon(targetIcon, 15, "muted"), T(Strings.TagTarget, "muted small"), T(targetLabel, "medium small grow wrap")),
                Field(Strings.TagName, Txt(Strings.EGV100, name, v => Update(() => name = v), "createName", submit: true)),
                Field(
                    Strings.Type,
                    Box(
                        "line opMethods",
                        Choice("tagAnnotated", Strings.Annotated, annotated, () => Update(() => annotated = true)),
                        Choice("tagLightweight", Strings.Lightweight, !annotated, () => Update(() => annotated = false))
                    )
                ),
                annotated ? Field(Strings.TagMessageOptional, Txt(Strings.EnterTagMessage, note, v => note = v, "annotation", multi: true, autoGrow: true)) : null,
                remotes.Length == 0
                    ? null
                    : Option("pushTagAll", remotes.Length == 1 ? Strings.PushToRemote(remotes[0]) : Strings.PushToAllRemotes(remotes.Length), pushAll, () =>
                        Update(() =>
                        {
                            pushAll = !pushAll;
                            accept = pushAll ? Strings.CreateAndPush : Strings.Create;
                        })
                    )
            );
        Show(
            Strings.NewTag,
            Form,
            Strings.Create,
            async () =>
            {
                var local = name.Trim();
                var source = repo!;
                await ChangeRepository(
                    pushAll ? Strings.CreateAndPushTag : Strings.CreateTag,
                    async () =>
                    {
                        await source.CreateTag(targetRef, local, annotated, annotated ? note : null, lifetime.Token);
                        if (!pushAll || remotes.Length == 0)
                            return;
                        var pushed = await source.PushTagToRemotes(local, remotes, ct: lifetime.Token);
                        CheckTagResult(pushed, Strings.CreatedLocalTag(local), Strings.TagActionsPush);
                    },
                    async ct =>
                    {
                        showTags = true;
                        if (commit != null)
                            await CenterRevision(commit.Id, ct);
                    }
                );
            },
            () => !string.IsNullOrWhiteSpace(name),
            hasEdits: () => !string.IsNullOrWhiteSpace(note)
        );
    }

    void TagMenu(string tag, MenuItems menu)
    {
        PopulateTagMenu(tag, null, menu.Add, menu.Divider, true);
        menu.Sub("copyTag", L.Copy, Strings.TagActionsCopy, (add, _) =>
        {
            add("copyTagName", L.Tag, Strings.TagName, () => CopyBranch(tag));
            add("copyTagSha", HashIcon, Strings.FullCommitHash, () => CopyTagPart(tag, "sha"));
            add("copyTagShort", HashIcon, Strings.ShortCommitHash, () => CopyTagPart(tag, "short"));
            add("copyTagMessage", L.MessageSquare, Strings.TagMessage, () => CopyTagPart(tag, "message"));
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
            add("newBranchFromTag", NewBranchIcon, Strings.BranchActionsNewBranch, () => NewBranchFromTag(tag));
            divider();
        }
        if (s.Remotes.Length > 0)
            add("pushTag", L.Upload, Strings.TagActionsPush2(tag), () => PushTagDialog(tag, target?.Id));
        if (ready && attached && (target == null || target.Id != s.Head))
            add("mergeTag", MergeIcon, Strings.TagActionsMergeInto(tag, s.Branch), () => PreviewMerge(tag, isTag: true));
        add("deleteTag", L.Trash2, Strings.TagActionsDelete(tag), () => ConfirmDeleteTag(tag, target?.Id), inSidebar ? "Delete" : null);
        divider();
        if (s.Head != null && (target == null || target.Id != s.Head))
            add("compareTag", SwitchIcon, Strings.CompareWithHEAD, () => CompareTagWithHead(tag, target));
        add("compareTagRef", SplitIcon, Strings.CompareWithBranchOrTag, () => ChooseReference(tag, false, isTag: true));
        divider();
        add("archiveTag", L.Archive, Strings.Archive, () => ExportTag(tag));
        divider();
        if (inSidebar)
        {
            add("tagInfo", L.Info, Strings.ViewTagDetails, () => ShowTagInfo(tag));
            add("locateTag", LocateIcon, Strings.LocateCommit, () => NavigateTag(tag));
        }
        else
            add("copyTag", L.Copy, Strings.CopyTagName, () => CopyBranch(tag));
    }

    void NewBranchFromTag(string tag)
    {
        var name = "";
        var checkout = false;
        var canCheckout = data is { Head: not null, Merging: false, Pending: null, Rebase: null } && !data.Changes.Any(c => c.Conflict);
        Node Form() =>
            Box(
                "form opForm",
                Box("line", Icon(L.Tag, 15, "gold"), T(Strings.FromTag, "muted small"), T(tag, "medium small grow wrap")),
                Field(Strings.BranchName, Txt(Strings.EGFeatureRelease, name, v => Update(() => name = v), "createName", submit: true)),
                canCheckout ? SwitchAfterOption(checkout, value => checkout = value) : null
            );
        Show(
            Strings.BranchActionsNewBranch,
            Form,
            Strings.Create,
            async () =>
            {
                var local = name.Trim();
                Task Create(Repository source) => source.CreateBranchAt("refs/tags/" + tag, local, checkout, lifetime.Token);
                if (checkout)
                    await ApplyCheckout(Create, prefs.Sync.AutoStashBranches, local);
                else
                    await ChangeRepository(
                        Strings.BranchActionsNewBranch,
                        () => Create(repo!),
                        ct =>
                        {
                            RevealBranch(local);
                            return Task.CompletedTask;
                        }
                    );
            },
            () => !string.IsNullOrWhiteSpace(name)
        );
    }

    static void CheckTagResult(TagSyncResult result, string summary, string operation)
    {
        if (result.Failed.Length == 0)
            return;
        var failures = result.Failed.Select(f => $"{f.Remote} · {SafeDiagnostic(f.Error)}");
        throw new InvalidOperationException(Strings.RemoteFailures(summary, result.Failed.Length, operation) + string.Join("\n", failures));
    }

    Node TagHeading(string tag, string label) =>
        Box("line tagHeading", Icon(L.Tag, 16, "gold"), T(tag, "strong grow wrap selectable"), T(label, "small muted"), CopyButton(tag, Strings.CopyTagName));

    void PushTagDialog(string tag, string? expectedCommit = null)
    {
        var remotes = data!.Remotes;
        if (remotes.Length == 0)
            return;
        void Send(string[] targets)
        {
            var label = targets.Length == 1 ? targets[0] : Strings.AllRemotes(targets.Length);
            Show(
                Strings.PushTag,
                () =>
                    Box(
                        "form opForm",
                        TagHeading(tag, Strings.LocalTag),
                        Box("line", Icon(L.Cloud, 16, "muted"), T(Strings.PushTo, "small muted"), T(label, "medium small grow wrap"))
                    ),
                Strings.TagActionsPush,
                () =>
                    ChangeRepository(
                        Strings.PushTag,
                        async () =>
                        {
                            var result = await repo!.PushTagToRemotes(tag, targets, expectedCommit, lifetime.Token);
                            CheckTagResult(result, Strings.Tag(tag), Strings.TagActionsPush);
                        },
                        success: Strings.PushedTagTo(tag, label)
                    ),
                kind: DialogKind.Operation
            );
        }
        if (remotes.Length == 1)
        {
            Send([remotes[0]]);
            return;
        }
        void Select(string remote) => Send([remote]);
        ShowPicker(
            Strings.TagActionsPushTag + tag,
            remotes,
            Select,
            (remote, active, click) => PickerRow(remote, L.Cloud, active, click),
            remote => remote,
            Strings.SearchRemotes,
            footer: () => Btn(Strings.PushToAllRemotes(remotes.Length), () => Send(remotes), L.Upload, "flat accent pushAllRemotes")
        );
    }

    void ConfirmDeleteTag(string tag, string? expectedCommit = null)
    {
        var remotes = data!.Remotes;
        var deleteRemote = false;
        Show(
            Strings.ConfirmTagDeletion,
            () =>
                Box(
                    "form opForm",
                    TagHeading(tag, Strings.LocalTag),
                    remotes.Length == 0
                        ? T(Strings.TheLocalTagWillBeDeleted, "small muted wrap")
                        : Option(
                            "deleteRemoteTag",
                            remotes.Length == 1 ? Strings.AlsoDeleteRemoteTag(remotes[0]) : Strings.AlsoDeleteThisTagOnAllRemotes(remotes.Length),
                            deleteRemote,
                            () =>
                                Update(() =>
                                {
                                    deleteRemote = !deleteRemote;
                                    accept = deleteRemote ? Strings.DeleteLocalAndRemoteTags : Strings.Delete;
                                }),
                            danger: true,
                            note: Strings.ThisAffectsOthersAndCannotBeUndone
                        )
                ),
            Strings.Delete,
            () =>
            {
                var source = repo!;
                return ChangeRepository(Strings.DeleteTag, async () =>
                {
                    await source.DeleteLocalTag(tag, expectedCommit, lifetime.Token);
                    if (!deleteRemote || remotes.Length == 0)
                        return;
                    var result = await source.DeleteRemoteTag(tag, remotes, lifetime.Token);
                    CheckTagResult(result, Strings.DeletedLocalTag(tag), Strings.Delete);
                });
            },
            kind: DialogKind.Operation,
            destructive: true
        );
    }

    void CompareTagWithHead(string tag, HistoryTarget? target)
    {
        if (target != null)
            CompareRevision(target);
        else
            CompareRefs("HEAD", data!.Branch, "refs/tags/" + tag, tag);
    }

    void ExportTag(string tag) => Run(Strings.ExportTagArchive, async () =>
        {
            var file = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = Strings.ExportTagAsZIP,
                    SuggestedFileName = repo!.Name + "-" + tag.Replace('/', '-') + ".zip",
                    DefaultExtension = "zip",
                }
            );
            if (file?.Path is not { Length: > 0 } path)
                return;
            ExportRepository(path, () => repo.ArchiveTag(tag, path, lifetime.Token));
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

    void ShowTagInfo(string tag) =>
        QueryRepository(async token =>
        {
            var info = await repo!.ReadTagOverview(tag, token);
            token.ThrowIfCancellationRequested();
            Show(
                Strings.TagDetails,
                () =>
                    Box(
                        "form opForm",
                        TagHeading(tag, info.Annotated ? Strings.Annotated : Strings.Lightweight),
                        info.Tagger.Length == 0 ? null : Box("line", Icon(L.User, 15, "muted"), T(info.Tagger, "small muted grow wrap selectable"), T(info.Date, "tiny")),
                        info.Message.Length == 0 ? null : Box("column scroll tagNotes", T(info.Message, "small wrap selectable")),
                        info.Commit is { } commit
                            ? Box(
                                "column commitCard",
                                Box(
                                    "line",
                                    Icon(PickCommitIcon, 16, "accent"),
                                    Hint(commit.Id, T(commit.Short, "small mono accent")),
                                    CopyButton(commit.Id, Strings.CopyCommitHash),
                                    T(commit.Author, "small muted grow wrap"),
                                    T(commit.When.ToString("yyyy-MM-dd HH:mm"), "tiny")
                                ),
                                T(commit.Subject, "strong wrap small")
                            )
                            : null
                    ),
                kind: DialogKind.Operation
            );
        });

    void CopyTagPart(string tag, string part) =>
        QueryRepository(async token =>
        {
            var meta = await repo!.ReadTag(tag, token);
            token.ThrowIfCancellationRequested();
            var text = part switch
            {
                "sha" => meta.CommitId,
                "short" => meta.CommitId[..Math.Min(8, meta.CommitId.Length)],
                "message" => meta.Message,
                _ => tag,
            };
            if (part == "message" && string.IsNullOrWhiteSpace(text))
            {
                Notify(ToastKind.Info, Strings.TagHasNoMessage(tag));
                return;
            }
            await Platform.Clipboard.SetTextAsync(text);
            Notify(
                ToastKind.Success,
                part switch
                {
                    "sha" => Strings.FullCommitHashCopied,
                    "short" => Strings.ShortCommitHashCopied,
                    "message" => Strings.TagMessageCopied,
                    _ => Strings.TagNameCopied,
                }
            );
        });
}
