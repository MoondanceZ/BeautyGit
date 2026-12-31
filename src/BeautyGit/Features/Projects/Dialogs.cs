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
                var owner = projects.For(path)?.Name ?? "未分组";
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
                row.AriaLabel = $"{name}，{owner}，{(selected ? "已选" : "未选")}";
                list.Children.Add(row);
            }
            if (list.Children.Count == 0)
                list.Children.Add(
                    Box(
                        "empty grow",
                        Icon(prefs.Recent.Count == 0 ? L.FolderOpen : L.Search, 23),
                        T(prefs.Recent.Count == 0 ? "打开仓库后，可以在这里添加。" : "没有匹配的仓库", "small muted")
                    )
                );
            return Box(
                "column grow projectSelection",
                Box("line", T("选择仓库", "medium small"), Gap(), prefs.Recent.Count == 0 ? null : T($"已选 {members.Count} / {prefs.Recent.Count}", "small muted")),
                prefs.Recent.Count == 0 ? null : Search("搜索仓库或项目", search, s => Update(() => search = s), "projectSearch"),
                list
            );
        }
        Show(
            group == null ? "新建项目" : "管理项目",
            () =>
                Box(
                    "projectForm",
                    Box(
                        "column projectDetails",
                        Field("项目名称", Box("line", Mark(draft), Txt("输入项目名称", draft.Name, v => Update(() => draft.Name = v), "name", submit: true))),
                        group?.Folder is { } folder ? Field("项目文件夹", Box("line", Icon(L.Folder, 15, "muted"), Hint(folder, T(folder, "small muted grow")))) : null,
                        Field(
                            "项目图标",
                            ListBox("line", Shapes.Select((svg, i) => Hit("tool" + (draft.Mark == i ? " on" : ""), () => Update(() => draft.Mark = i), Icon(svg, 17))))
                        ),
                        Field(
                            "图标颜色",
                            ListBox("line", Colors.Select((c, i) => Hit("mark hue" + i, () => Update(() => draft.Color = i), Icon(draft.Color == i ? L.Check : L.Circle, 17))))
                        ),
                        Gap(),
                        Box("line", Icon(L.Info, 15, "muted"), T("调整分组不会移动本地文件。", "small muted"))
                    ),
                    Repositories()
                ),
            group == null ? "创建项目" : "保存",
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
                        "解散分组",
                        () =>
                            Show(
                                "解散项目",
                                () => T("仅移除分组，组内仓库将回到未分组。"),
                                "解散",
                                () =>
                                {
                                    prefs.Projects.Remove(group);
                                    Save();
                                    Home();
                                    return Task.CompletedTask;
                                }
                            ),
                        L.Trash,
                        "flat error"
                    )
        );
    }

    static Node TechnologyView(RepoSummary? item)
    {
        if (item == null)
            return T("正在分析", "wrap small muted");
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
            return Box("line", Logo(id, 17), T(pair.Key, "langName"), Box("meter grow", fill), T($"{pair.Value} 个", "langCount"), T($"{percent:F1}%", "small muted langCount"));
        }
        return Box(
            "stackSummary scroll",
            Box(
                "line",
                tech.Kind.Contains("解决方案") ? Logo("sln", 18) : Icon(L.Code, 16),
                T(tech.Kind, "medium"),
                Gap(),
                total > 0 ? T($"按源码文件数统计 · 共 {total} 个", "tiny muted") : null
            ),
            total > 0 ? ListBox("langList", tech.Languages.Select(Part)) : null,
            tech.Evidence.Length > 0 ? T("识别依据    " + string.Join("   ·   ", tech.Evidence.Take(6)), "small muted wrap") : null
        );
    }

    void RepoEditor(string path, bool editTab = false)
    {
        var item = summaries.GetValueOrDefault(path);
        var target = projects.For(path);
        var alias = prefs.RepositoryNames.GetValueOrDefault(path) ?? "";
        Show(
            editTab ? "编辑仓库" : "仓库信息",
            () =>
                Box(
                    "form repoEditor",
                    Box("line", BadgeIcon(path, 22), T(path, "grow wrap small muted")),
                    Field(
                        "显示名称",
                        new Input
                        {
                            Key = "repoAlias",
                            Class = alias.Length == 0 ? "edit aliasHint" : "edit",
                            AriaLabel = "显示名称",
                            Placeholder = Path.GetFileName(path),
                            Value = alias,
                            OnInput = e => Update(() => alias = e.Value),
                        }
                    ),
                    editTab ? null : TechnologyView(item),
                    Field(
                        "所属项目",
                        DropdownField(Dropdown.Project, DropdownButton(Dropdown.Project, "projectChoice", target?.Name ?? "未分组", Mark(target, true)), () =>
                            ListBox(
                                "picker",
                                prefs
                                    .Projects.Cast<ProjectGroup?>()
                                    .Append(null)
                                    .Select(g => DropdownChoice(g?.Name ?? "未分组", g == target, () => Update(() => target = g), Mark(g, true), "projectOption"))
                            )
                        )
                    ),
                    editTab
                        ? null
                        : Btn(
                            "从列表移除",
                            () =>
                                Show(
                                    "移除仓库",
                                    () => T("仅从 BeautyGit 列表中移除，保留本地文件。"),
                                    "移除",
                                    () =>
                                    {
                                        projects.Forget(path);
                                        pinnedTabs.Remove(path);
                                        tabs.RemoveAll(x => Projects.Paths.Equals(x, path));
                                        EvictSnapshot(path);
                                        Save();
                                        return Task.CompletedTask;
                                    }
                                ),
                            L.Trash,
                            "flat error"
                        )
                ),
            "保存",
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
            clone ? "克隆仓库" : "新建仓库",
            () =>
                Box(
                    "form",
                    clone
                        ? Field(
                            "仓库地址",
                            Txt(
                                "输入仓库 URL 或本地路径",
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
                        "目标文件夹",
                        Box(
                            "line",
                            Txt(
                                "输入完整的本地路径",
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
                                "选择文件夹",
                                async () =>
                                {
                                    var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = "选择目标文件夹" });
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
                    T(
                        clone && baseFolder != null ? "填写仓库地址后会自动拼接子文件夹名，也可手动修改目标路径。" : "路径需包含仓库文件夹名，例如 D:\\Projects\\my-app。",
                        "muted small wrap"
                    )
                ),
            clone ? "克隆" : "创建",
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
