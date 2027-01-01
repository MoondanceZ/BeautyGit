namespace BeautyGit;

public sealed partial class MainPage
{
    HashSet<string> workSelection = [];
    string? workAnchor;
    bool selectionIndex;

    void ClearFileSelection()
    {
        workSelection.Clear();
        workAnchor = null;
        selectionConflict = false;
    }

    static readonly SvgDocument StashIcon = L.Layers;
    static readonly SvgDocument StashTray = BranchIcon("M12 3v9m-4-4 4 4 4-4M2 14l3-2 4 4.5h6l4-4.5 3 2v5a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2z");

    static Node GroupAction(SvgDocument icon, string label, string key, Action action)
    {
        var button = Hit("tool groupButton " + key, action, Icon(icon, 15));
        button.AriaLabel = label;
        return Hint(label, button);
    }

    Node StashGroup(Change[] group, bool index)
    {
        var selectedFiles = selectionIndex == index && workSelection.Count > 1 ? group.Where(c => workSelection.Contains(c.Path)).ToArray() : [];
        var label =
            selectedFiles.Length > 1 ? Strings.StashSelectedFiles(selectedFiles.Length)
            : index ? Strings.StashStagedChangesOnly
            : Strings.StashFilesWithUnstagedChanges;
        return GroupAction(StashTray, label, "groupStash", () =>
        {
            if (selectedFiles.Length > 1)
                StashDialog(selectedFiles);
            else if (index)
                StashDialog(staged: true);
            else
                StashDialog(group);
        });
    }

    void StashDialog(Change[]? files = null, bool staged = false)
    {
        var s = data!;
        if (s.Head == null || s.Changes.Length == 0 || s.Rebase != null || s.Merging || s.Pending != null || s.Changes.Any(c => c.Conflict))
        {
            var reason =
                s.Head == null ? Strings.CreateTheInitialCommitFirst
                : s.Changes.Length == 0 ? Strings.WorkingTreeCleanNothingToStash
                : Strings.CompleteTheGitOperationOrResolveConflicts;
            if (s.Changes.Length == 0 && s.Stashes.Length > 0)
            {
                Update(() =>
                {
                    page = "stash";
                    OpenStashPage();
                });
                return;
            }
            Show(Strings.StashChanges, () => T(reason, "wrap"));
            return;
        }
        if (files == null && !staged && InWork && workSelection.Count > 1)
            files = s.Changes.Where(c => workSelection.Contains(c.Path)).ToArray();
        var custom = files != null;
        var mode = staged ? StashMode.Staged : StashMode.All;
        var message = "";
        var untracked = true;
        var chosen = (files ?? s.Changes).Select(c => c.Path).ToHashSet();
        var limit = 100;
        bool HasUntracked() => s.Changes.Any(c => c.Index == '?');
        bool Included(Change c) =>
            custom ? chosen.Contains(c.Path)
            : mode == StashMode.Staged ? c.Staged
            : untracked || c.Index != '?';
        Change[] Scope() => s.Changes.Where(Included).ToArray();
        void Set(StashMode value) =>
            Update(() =>
            {
                custom = false;
                mode = value;
            });
        Node FileList()
        {
            var list = ListBox(
                "scroll stashChoices",
                s.Changes.Take(limit)
                    .Select(c =>
                        Hit(
                            "line stashChoice",
                            () =>
                                Update(() =>
                                {
                                    if (!chosen.Add(c.Path))
                                        chosen.Remove(c.Path);
                                }),
                            Icon(chosen.Contains(c.Path) ? OptionChecked : L.Square, 15, chosen.Contains(c.Path) ? "accent" : "muted"),
                            FileIcon(c.Path),
                            T(c.Path, "small grow wrap"),
                            T(
                                c.Index == '?' ? Strings.Untracked
                                    : c.Staged && c.Unstaged ? Strings.PartlyStaged
                                    : c.Staged ? Strings.Staged
                                    : Strings.Unstaged,
                                "tiny muted"
                            )
                        )
                    )
            );
            if (s.Changes.Length > limit)
                GrowAtEnd(list, () => limit += 100);
            return list;
        }
        Node Content()
        {
            var methods = Box(
                "line opMethods",
                Strategy("storeAll", Strings.AllChanges, !custom && mode == StashMode.All, () => Set(StashMode.All)),
                s.Changes.Any(c => c.Staged) ? Strategy("storeStaged", Strings.StagedOnly, !custom && mode == StashMode.Staged, () => Set(StashMode.Staged)) : null,
                s.Changes.Any(c => c.Staged) ? Strategy("storeKeep", Strings.KeepIndex, !custom && mode == StashMode.KeepIndex, () => Set(StashMode.KeepIndex)) : null,
                Strategy("storeCustom", Strings.SelectFiles, custom, () => Update(() => custom = true))
            );
            var note =
                custom ? Strings.StashAllStagedAndUnstagedChangesIn
                : mode == StashMode.Staged ? Strings.RemoveStagedChangesOnlyKeepOtherChanges
                : mode == StashMode.KeepIndex ? Strings.IncludeStagedChangesInTheStashAnd
                : Strings.RemoveTheseChangesFromTheWorkingTree;
            return Box(
                "form opForm",
                Box("line", Logo("branch", 16), T(s.Branch, "grow strong wrap"), T(Strings.Files(Scope().Length), "count")),
                Txt(Strings.StashMessageOptional, message, v => message = v, "stashMessage", submit: true),
                methods,
                custom
                        ? Box(
                            "column listGroup",
                            Box(
                                "line",
                                T(Strings.StashDialogFiles, "small strong grow"),
                                Btn(
                                    chosen.Count == s.Changes.Length ? Strings.DeselectAll : Strings.SelectAll,
                                    () => Update(() => chosen = chosen.Count == s.Changes.Length ? [] : s.Changes.Select(c => c.Path).ToHashSet()),
                                    null,
                                    "flat stashCheckAll"
                                )
                            ),
                            FileList()
                        )
                    : mode != StashMode.Staged && HasUntracked() ? Option("storeUntracked", Strings.IncludeUntrackedFiles, untracked, () => Update(() => untracked = !untracked))
                    : null,
                T(note, "small muted wrap")
            );
        }
        Show(
            Strings.StashChanges,
            Content,
            Strings.Stash,
            () =>
                ChangeRepository(
                    Strings.StashChanges,
                    () => repo!.PushStash(s, message, custom ? StashMode.All : mode, custom || untracked, custom ? Scope() : null, lifetime.Token),
                    ct =>
                    {
                        selectedStash = null;
                        stashFilter = "";
                        stashIndex = false;
                        return Task.CompletedTask;
                    }
                ),
            () => s.Changes.Any(Included),
            hasEdits: () => !string.IsNullOrWhiteSpace(message)
        );
    }
}
