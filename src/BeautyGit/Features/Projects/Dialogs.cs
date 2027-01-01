namespace BeautyGit;

public sealed partial class MainPage
{
    static Node Field(string name, Node control)
    {
        if (control is Input input)
            input.AriaLabel ??= name;
        return Box("field", T(name, "medium small"), control);
    }

    void GroupEditor(ProjectGroup? group)
    {
        var draft = new ProjectGroup
        {
            Name = group?.Name ?? "",
            Color = group?.Color ?? (prefs.Projects.Count % Colors.Length),
            Mark = group?.Mark ?? (prefs.Projects.Count % Shapes.Length),
        };
        var members = new HashSet<string>(group?.Members ?? [], Projects.Paths);
        var search = "";
        Node Repositories()
        {
            var list = Box("column scroll projectRepos");
            list.Key = search;
            foreach (var path in prefs.Recent)
            {
                var name = projects.DisplayName(path);
                var owner = projects.For(path)?.Name ?? Strings.Ungrouped;
                if (!Match(name, search) && !Match(Path.GetFileName(path), search) && !Match(owner, search))
                    continue;
                var selected = members.Contains(path);
                var row = Hit(
                    selected ? "choice chosen" : "choice",
                    () =>
                        Update(() =>
                        {
                            if (!members.Add(path))
                                members.Remove(path);
                        }),
                    Icon(selected ? L.CircleCheck : L.Circle, 16, selected ? "accent" : "muted"),
                    BadgeIcon(path, 16),
                    Hint(name == Path.GetFileName(path) ? path : name + "\n" + path, T(name, "medium grow")),
                    Hint(owner, T(owner, "small muted projectOwner"))
                );
                row.Key = path;
                row.AriaLabel = $"{name}，{owner}，{(selected ? Strings.Selected : Strings.NotSelected)}";
                list.Children.Add(row);
            }
            if (list.Children.Count == 0)
                list.Children.Add(
                    Box(
                        "empty grow",
                        Icon(prefs.Recent.Count == 0 ? L.FolderOpen : L.Search, 23),
                        T(prefs.Recent.Count == 0 ? Strings.OpenARepositoryToAddItHere : Strings.NoMatchingRepositories, "small muted")
                    )
                );
            return Box(
                "column grow projectSelection",
                Box(
                    "line",
                    T(Strings.SelectRepository, "medium small"),
                    Gap(),
                    prefs.Recent.Count == 0 ? null : T(Strings.DialogsSelected(members.Count, prefs.Recent.Count), "small muted")
                ),
                prefs.Recent.Count == 0 ? null : Search(Strings.SearchRepositoriesOrProjects, search, s => Update(() => search = s), "projectSearch"),
                list
            );
        }
        Show(
            group == null ? Strings.NewProject : Strings.ManageProject,
            () =>
                Box(
                    "projectForm",
                    Box(
                        "column projectDetails",
                        Field(Strings.ProjectName, Box("line", Mark(draft), Txt(Strings.EnterProjectName, draft.Name, v => Update(() => draft.Name = v), "name", submit: true))),
                        group?.Folder is { } folder ? Field(Strings.ProjectFolder, Box("line", Icon(L.Folder, 15, "muted"), Hint(folder, T(folder, "small muted grow")))) : null,
                        Field(
                            Strings.ProjectIcon,
                            ListBox("line", Shapes.Select((svg, i) => Hit("tool" + (draft.Mark == i ? " on" : ""), () => Update(() => draft.Mark = i), Icon(svg, 17))))
                        ),
                        Field(
                            Strings.IconColor,
                            ListBox("line", Colors.Select((c, i) => Hit("mark hue" + i, () => Update(() => draft.Color = i), Icon(draft.Color == i ? L.Check : L.Circle, 17))))
                        ),
                        Gap(),
                        Box("line", Icon(L.Info, 15, "muted"), T(Strings.GroupingDoesNotMoveFiles, "small muted"))
                    ),
                    Repositories()
                ),
            group == null ? Strings.CreateProject : Strings.Save,
            () =>
            {
                projects.Set(group, draft.Name, draft.Mark, draft.Color, prefs.Recent.Where(members.Contains));
                Save();
                if (home)
                    Home(group ?? prefs.Projects.Last());
                return Task.CompletedTask;
            },
            () => !string.IsNullOrWhiteSpace(draft.Name),
            footer: group == null
                ? null
                : () =>
                    Btn(
                        Strings.DissolveGroup,
                        () =>
                            Show(
                                Strings.DissolveProject,
                                () => T(Strings.OnlyTheGroupIsRemovedRepositoriesReturn),
                                Strings.Dissolve,
                                () =>
                                {
                                    prefs.Projects.Remove(group);
                                    Save();
                                    Home();
                                    return Task.CompletedTask;
                                },
                                destructive: true
                            ),
                        L.Trash,
                        "flat error"
                    ),
            kind: DialogKind.Project
        );
    }

    static Node TechnologyView(RepoSummary? item)
    {
        if (item == null)
            return T(Strings.Analyzing, "wrap small muted");
        if (item.Error != null)
            return T(item.Error, "wrap small muted selectable");
        var tech = item.Technology;
        var total = tech.Languages.Values.Sum();
        Node Part(KeyValuePair<string, int> pair)
        {
            var id = TechnologyDetector.IconFor(pair.Key);
            var shade = TechnologyCatalog.ByName[pair.Key].Color;
            var percent = 100d * pair.Value / total;
            var fill = Box("meterFill");
            fill.Style = FormattableString.Invariant($"width:{percent:F2}%;background-color:{shade}");
            return Box(
                "line",
                Logo(id, 17),
                T(pair.Key, "langName"),
                Box("meter grow", fill),
                T(Strings.DialogsCount(pair.Value), "langCount"),
                T($"{percent:F1}%", "small muted langCount")
            );
        }
        return Box(
            "stackSummary scroll",
            Box(
                "line",
                tech.IsSolution ? Logo("sln", 18) : Icon(L.Code, 16),
                T(tech.DisplayKind, "medium"),
                Gap(),
                total > 0 ? T(Strings.SourceFilesTotal(total), "tiny muted") : null
            ),
            total > 0 ? ListBox("langList", tech.Languages.Select(Part)) : null,
            tech.Evidence.Length > 0 ? T(Strings.DetectedBy + string.Join("   ·   ", tech.Evidence.Take(6)), "small muted wrap") : null
        );
    }

    void RepoEditor(string path, bool editTab = false)
    {
        var item = summaries.GetValueOrDefault(path);
        var target = projects.For(path);
        var alias = prefs.RepositoryNames.GetValueOrDefault(path) ?? "";
        Show(
            editTab ? Strings.EditRepository : Strings.RepositoryDetails,
            () =>
                Box(
                    "form repoEditor",
                    Box("line", BadgeIcon(path, 22), T(path, "grow wrap small muted")),
                    Field(
                        Strings.DisplayName,
                        new Input
                        {
                            Key = "repoAlias",
                            Class = alias.Length == 0 ? "edit aliasHint" : "edit",
                            AriaLabel = Strings.DisplayName,
                            Placeholder = Path.GetFileName(path),
                            Value = alias,
                            OnInput = e => Update(() => alias = e.Value),
                        }
                    ),
                    editTab ? null : TechnologyView(item),
                    Field(
                        Strings.Project,
                        DropdownField(Dropdown.Project, DropdownButton(Dropdown.Project, "projectChoice", target?.Name ?? Strings.Ungrouped, Mark(target, true)), () =>
                            ListBox(
                                "picker",
                                prefs
                                    .Projects.Cast<ProjectGroup?>()
                                    .Append(null)
                                    .Select(g => DropdownChoice(g?.Name ?? Strings.Ungrouped, g == target, () => Update(() => target = g), Mark(g, true), "projectOption"))
                            )
                        )
                    ),
                    editTab
                        ? null
                        : Btn(
                            Strings.RemoveFromList,
                            () =>
                                Show(
                                    Strings.RemoveRepository,
                                    () => T(Strings.RemoveFromBeautyGitOnlyLocalFilesWill),
                                    Strings.Remove,
                                    () =>
                                    {
                                        projects.Forget(path);
                                        pinnedTabs.Remove(path);
                                        tabs.RemoveAll(x => Projects.Paths.Equals(x, path));
                                        EvictSnapshot(path);
                                        Save();
                                        return Task.CompletedTask;
                                    },
                                    destructive: true
                                ),
                            L.Trash,
                            "flat error"
                        )
                ),
            Strings.Save,
            () =>
            {
                projects.SetDisplayName(path, alias);
                if (projects.For(path) != target)
                {
                    projects.Move(path, target);
                    if (target != null)
                        target.Folded = false;
                }
                Save();
                return Task.CompletedTask;
            }
        );
    }

    void LocationDialog(bool clone, string? initialPath = null)
    {
        var baseFolder = string.IsNullOrWhiteSpace(initialPath) ? null : LaunchCommand.NormalizePath(initialPath);
        var url = "";
        var path = baseFolder ?? "";
        var autoDerived = clone && baseFolder != null;
        Show(
            clone ? Strings.CloneRepository : Strings.NewRepository,
            () =>
                Box(
                    "form",
                    clone
                        ? Field(
                            Strings.RepositoryURL,
                            Txt(
                                Strings.RepositoryURLOrLocalPath,
                                url,
                                s =>
                                    Update(() =>
                                    {
                                        url = s;
                                        if (autoDerived && baseFolder != null)
                                        {
                                            var name = LaunchCommand.InferCloneFolderName(url);
                                            path = name != null ? Path.Combine(baseFolder, name) : baseFolder;
                                        }
                                    }),
                                "url",
                                submit: true
                            )
                        )
                        : null,
                    Field(
                        Strings.DestinationFolder,
                        Box(
                            "line",
                            Txt(
                                Strings.EnterAnAbsoluteLocalPath,
                                path,
                                s =>
                                    Update(() =>
                                    {
                                        path = s;
                                        autoDerived = false;
                                    }),
                                "path",
                                submit: true
                            ),
                            DialogTask(
                                Strings.SelectFolder,
                                async () =>
                                {
                                    var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = Strings.SelectDestinationFolder });
                                    if (folder?.Path != null)
                                    {
                                        path = folder.Path;
                                        autoDerived = false;
                                    }
                                },
                                L.FolderOpen,
                                "outline browseDestination"
                            )
                        )
                    ),
                    T(clone && baseFolder != null ? Strings.ASubfolderNameIsSuggestedFromThe : Strings.IncludeTheRepositoryFolderNameEG, "muted small wrap")
                ),
            clone ? Strings.Clone : Strings.Create,
            async () =>
            {
                if (clone)
                {
                    CloneJob(url.Trim(), Path.GetFullPath(path.Trim()));
                    return;
                }
                var r = await Repository.Init(path);
                await Open(r.Root);
            },
            () => !string.IsNullOrWhiteSpace(path) && (!clone || !string.IsNullOrWhiteSpace(url))
        );
    }
}
