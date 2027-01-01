namespace BeautyGit;

public sealed partial class MainPage
{
    async Task ChangeModules(Func<Task> change, string message, string? reveal = null)
    {
        await ChangeRepository(
            title,
            change,
            ct =>
            {
                showModules = true;
                if (reveal != null)
                {
                    FilterRefs("");
                    var folders = BranchFolders();
                    for (var i = reveal.IndexOf('/'); i >= 0; i = reveal.IndexOf('/', i + 1))
                        folders.Remove("/module/" + reveal[..i]);
                }
                RevealGroup(moduleGroup);
                return Task.CompletedTask;
            },
            success: message
        );
    }

    void AddModule()
    {
        string url = "",
            path = "",
            branch = "";
        var suggest = true;
        void SetUrl(string value) =>
            Update(() =>
            {
                url = value;
                if (suggest)
                    path = LaunchCommand.InferCloneFolderName(value) ?? "";
            });
        void SetPath(string value) =>
            Update(() =>
            {
                path = value;
                suggest = false;
            });
        Show(
            Strings.AddSubmodule,
            () =>
                Box(
                    "form",
                    Field(Strings.RepositoryURL, Txt("https://…", url, SetUrl, "moduleUrl", submit: true)),
                    Field(Strings.RepositoryRelativePath, Txt("libs/common", path, SetPath, "modulePath", submit: true)),
                    Field(Strings.TrackingBranchOptional, Txt(Strings.UseRemoteDefaultBranch, branch, s => Update(() => branch = s), "moduleBranch", submit: true)),
                    T(Strings.TheSubmoduleAndGitmodulesWillBeStaged, "muted small wrap")
                ),
            Strings.Add,
            () => ChangeModules(() => repo!.AddSubmodule(url, path, lifetime.Token, branch), Strings.SubmoduleAdded, path.Trim().Replace('\\', '/')),
            () => url.Trim() != "" && path.Trim() != ""
        );
    }

    void ConfirmModules(SubmoduleInfo[] modules, bool sync = false)
    {
        var single = modules.Length == 1;
        var first = modules[0];
        var available = modules.Where(m => sync ? m.Head != null && m.Url != "" : m.CanUpdate).ToHashSet();
        var selected = new HashSet<SubmoduleInfo>(available);
        if (selected.Count == 0)
        {
            Notify(ToastKind.Info, single ? Strings.CheckTheSubmoduleFirst(first.Path, ModuleStatus(first)) : Strings.NoSubmodulesToUpdateResolveLocalChanges);
            return;
        }

        var recursive = false;
        var remote = false;
        var init = single && first.Head == null;
        var label =
            sync ? Strings.SyncURLs
            : init ? Strings.InitializeSubmodule
            : Strings.UpdateSubmodules;
        Node Row(SubmoduleInfo item)
        {
            var text = item.Path + "  ·  " + ModuleStatus(item);
            if (!available.Contains(item))
                return T(text + Strings.SubmoduleDialogsSkipped, "small muted wrap");
            return Option("moduleChoice", text, selected.Contains(item), () =>
                Update(() =>
                {
                    if (!selected.Add(item))
                        selected.Remove(item);
                })
            );
        }
        string VersionHint() =>
            remote ? Strings.StageTheVersionChangeSeparatelyInThe
            : single ? Strings.CheckOutAsRecordedByTheParent(first.Target[..8])
            : Strings.InitializeAndCheckOutTheRecordedRevision;

        Show(
            label,
            () =>
                Box(
                    "form",
                    single
                        ? T(first.Path, "strong wrap")
                        : Box(
                            "column moduleSelection",
                            Box(
                                "line",
                                T(Strings.SubmodulesSelected(selected.Count, modules.Length), "small strong grow"),
                                modules.Length > 3
                                    ? Btn(
                                        selected.Count == available.Count ? Strings.DeselectAll : Strings.SelectAll,
                                        () =>
                                            Update(() =>
                                            {
                                                if (selected.Count == available.Count)
                                                    selected.Clear();
                                                else
                                                    selected.UnionWith(available);
                                            }),
                                        null,
                                        "flat"
                                    )
                                    : null
                            ),
                            ListBox("column moduleChoices", modules.Select(Row))
                        ),
                    single && first.Url is { Length: > 0 } address ? T(address, "tiny muted wrap") : null,
                    !sync && single && first.Head != null && first.Head != first.Target
                        ? T(Strings.Current + first.Head[..8] + Strings.SubmoduleDialogsParent + first.Target[..8], "small muted wrap")
                        : null,
                    Box(
                        "column moduleOptions",
                        Option("recursiveModules", Strings.IncludeNestedSubmodules, recursive, () => Update(() => recursive = !recursive)),
                        sync ? null : Option("remoteModules", Strings.UpdateToTheLatestRemoteTrackingCommit, remote, () => Update(() => remote = !remote), note: VersionHint())
                    ),
                    sync ? T(Strings.SyncLocalRemoteURLsFromGitmodulesKeep, "small muted wrap") : null
                ),
            sync ? Strings.Sync
                : init ? Strings.Initialize
                : Strings.Update,
            () =>
                ChangeModules(
                    () => repo!.UpdateSubmodules(modules.Where(selected.Contains).ToArray(), sync, recursive, remote, lifetime.Token),
                    sync ? Strings.RepositoryURLsSynced
                        : init ? Strings.SubmoduleInitialized
                        : Strings.SubmodulesUpdated(selected.Count)
                ),
            () => selected.Count > 0
        );
    }

    void ManageModule(SubmoduleInfo item, ModuleAction action)
    {
        var move = action == ModuleAction.Move;
        var edit = action is ModuleAction.SetUrl or ModuleAction.SetBranch || move;
        if (move || !edit)
        {
            var path = repo!.WorkPath(item.Path);
            if (tabs.Any(t => Projects.Paths.Equals(t, path) || t.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                Notify(ToastKind.Info, Strings.CloseTabsForThisSubmoduleAndNested);
                return;
            }
            if (item.Dirty || item.Head != null && item.Head != item.Target)
            {
                Notify(ToastKind.Info, Strings.ReviewSubmoduleChangesOrVersionDifferencesFirst);
                return;
            }
        }

        var (title, field, placeholder, initial, hint, caption, success) = action switch
        {
            ModuleAction.SetUrl => (Strings.EditURL, Strings.RepositoryURL, "https://…", item.Url, Strings.UpdatesGitmodulesAndSyncsTheLocalURL, Strings.Save, Strings.URLUpdated),
            ModuleAction.SetBranch => (
                Strings.SetTrackingBranch,
                Strings.RemoteBranchName,
                Strings.LeaveBlankForRemoteDefault,
                item.Branch,
                Strings.UsedOnlyForRemoteUpdatesEnterTo,
                Strings.Save,
                Strings.TrackingBranchSet
            ),
            ModuleAction.Move => (
                Strings.MoveOrRenameSubmodule,
                Strings.NewPathInRepository,
                "libs/common",
                item.Path,
                Strings.EnterANewPathUnderAnExisting,
                Strings.Move,
                Strings.SubmoduleMoved
            ),
            ModuleAction.Deinit => (Strings.Deinitialize, "", "", "", Strings.EmptyTheLocalFolderAndUnregisterThe, Strings.Deinitialize, Strings.Deinitialized),
            _ => (Strings.RemoveSubmodule, "", "", "", Strings.RemoveTheFolderAndParentReferenceThen, Strings.Remove, Strings.SubmoduleRemoved),
        };
        var value = initial;
        Show(
            title,
            () =>
                Box(
                    "form",
                    T(item.Path, "strong wrap"),
                    edit ? Field(field, Txt(placeholder, value, s => Update(() => value = s), "moduleValue", submit: true)) : null,
                    T(hint, "small muted wrap")
                ),
            caption,
            () => ChangeModules(() => repo!.ManageSubmodule(item, action, value, lifetime.Token), success, move ? value.Trim().Replace('\\', '/') : null),
            () => !edit || value.Trim() != initial && (action == ModuleAction.SetBranch || value.Trim().Length > 0),
            destructive: action is ModuleAction.Deinit or ModuleAction.Remove
        );
    }
}
