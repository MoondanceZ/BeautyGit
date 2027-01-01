namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument[] Shapes = [L.Layers, L.LayoutGrid, L.Package, L.Terminal, L.Globe, L.Server, L.Folder];
    static readonly SvgDocument CollapseProjectsIcon = BranchIcon("M7 4l5 5 5-5M7 20l5-5 5 5");
    static readonly string[] Colors = ["#009D87", "#6761DB", "#D87827", "#6A788B", "#347CC8", "#C45385", "#78912C"];

    static Node Mark(ProjectGroup? g, bool mini = false)
    {
        var c = Math.Clamp(g?.Color ?? 3, 0, Colors.Length - 1);
        return Box((mini ? "smallMark" : "mark") + " hue" + c, Icon(g == null ? L.Archive : Shapes[Math.Clamp(g.Mark, 0, Shapes.Length - 1)], mini ? 15 : 18));
    }

    Node BadgeIcon(string path, int size)
    {
        var item = summaries.GetValueOrDefault(path);
        var tech = item?.Technology ?? Technology.Empty;
        return Hint(item?.Error ?? (item == null ? Strings.Detecting : tech.Description), Logo(tech.Icon, size));
    }

    static bool Match(string? s, string q) => s?.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase) == true;

    static Node? ProjectState(RepoSummary? summary, Snapshot? state)
    {
        if (state?.Changes.Any(c => c.Conflict) ?? summary?.Conflict == true)
            return Hint(Strings.Conflicts, Icon(L.CircleAlert, 14, "error"));
        int ahead = state?.Ahead ?? summary?.Ahead ?? 0,
            behind = state?.Behind ?? summary?.Behind ?? 0;
        if (ahead == 0 && behind == 0)
            return null;
        return Hint(Strings.AheadBehind(ahead, behind), T((ahead > 0 ? "↑" + ahead : "") + (behind > 0 ? "↓" + behind : ""), "tiny accent"));
    }

    Node Rail()
    {
        var blocks = new List<Node>();
        // Allow for the rail, tree and scrollbar, then both icons and their gaps.
        var branchWidth = projectsWidth - (NarrowWindow ? 70 : 84) - (17 + 6) - (12 + 4);
        var branchSize = Math.Max(11, prefs.Fonts.UiSize - 2);
        bool canFold = false,
            anyOpen = false;
        foreach (var g in prefs.Projects)
        {
            var name = g.Name;
            var members = g.Members;
            var shown = members
                .Where(p =>
                    Match(name, filter)
                    || Match(projects.DisplayName(p), filter)
                    || Match(Path.GetFileName(p), filter)
                    || summaries.GetValueOrDefault(p)?.Technology.Matches(filter.Trim()) == true
                )
                .ToArray();
            if (shown.Length == 0 && !Match(name, filter))
                continue;
            var folded = filter.Length == 0 && g.Folded;
            if (shown.Length > 0)
            {
                canFold = true;
                anyOpen |= !folded;
            }
            void Toggle() =>
                Update(
                    () =>
                    {
                        filter = "";
                        g.Folded = !folded;
                    },
                    true
                );
            var header = Box(
                "groupHead",
                Hit("line grow", () => Home(g), Mark(g), T(name, "groupName" + (home && selectedGroup == g ? " accent" : "")), CountBadge(members.Count)),
                Tool(L.Ellipsis, Strings.ManageProject, () => GroupEditor(g), "manageProject"),
                members.Count > 0 ? Tool(folded ? L.ChevronRight : L.ChevronDown, folded ? Strings.Expand : Strings.Fixup, Toggle) : null
            );
            AttachActions(header, menu =>
            {
                menu.Add("projectFetch", L.Cloud, Strings.FetchAllRepositoriesInThisProject, () => FetchProject(g), enabled: members.Count > 0);
                menu.Add("editProject", L.Settings, Strings.ManageProject, () => GroupEditor(g));
            });
            var block = Box("group", header);
            block.Key = name;
            if (!folded)
            {
                foreach (var p in shown)
                {
                    var item = summaries.GetValueOrDefault(p);
                    var active = !home && repo?.Root == p;
                    var count = active ? data!.Changes.Length : item?.Changes ?? 0;
                    var branch = active ? data!.Branch : item?.Branch ?? "…";
                    var repoName = projects.DisplayName(p);
                    var changes = count > 0 ? CountBadge(count, true) : null;
                    var status = Transferring(p) ? Icon(L.LoaderCircle, 13, "actionRing accent") : ProjectState(item, active ? data : null);
                    var label = Hint(repoName, T(repoName, "repoName"));
                    var reference = Hint(branch, T(BranchLabel(branch, branchWidth, branchSize), "branchText"));
                    var row = Hit(
                        "column repoRow" + (active ? " chosen" : ""),
                        () => SelectTab(p),
                        Box("line repoHeading", BadgeIcon(p, 17), label, changes, status),
                        Box("line repoBranch", Icon(Graphic("branch"), 12, "muted"), reference)
                    );
                    row.AriaLabel = repoName + " · " + branch;
                    var tree = Box("twig", Box("elbow"), p != shown.Last() ? Box("stem") : null, row);
                    tree.Key = p;
                    block.Children.Add(tree);
                }
            }
            blocks.Add(block);
        }
        void ToggleAll() =>
            Update(
                () =>
                {
                    filter = "";
                    foreach (var g in prefs.Projects)
                        g.Folded = anyOpen;
                },
                true
            );
        return Box(
            projectsWidth < 260 + 12 * ExtraFontSize ? "rail slimRail" : "rail",
            Box(
                "railTitle",
                T(Strings.Projects, "headline"),
                Gap(),
                canFold ? Tool(anyOpen ? CollapseProjectsIcon : L.ChevronsUpDown, anyOpen ? Strings.HomeCollapseAll : Strings.ExpandAll, ToggleAll) : null
            ),
            Search(Strings.SearchProjectsReposOrLanguages, filter, s => Update(() => filter = s), "railSearch"),
            ListBox(
                HostWindow?.IsMaximized == true ? "groupList" : "groupList resizeInset",
                blocks.Count == 0 && !string.IsNullOrWhiteSpace(filter) ? [T(Strings.NoMatchingProjects, "muted")] : blocks
            ),
            Box(
                "line projectActions",
                Btn(Strings.AddFolder, AddProjectFolder, L.FolderPlus, "outline grow addFolder"),
                Btn(Strings.NewProject, () => GroupEditor(null), L.Plus, "outline grow")
            )
        );
    }

    Node HomeView()
    {
        var group = selectedGroup != null || ungroupedOnly;
        var rows = group
            ? prefs.Recent.Where(p => projects.For(p) == selectedGroup)
            : homeTab switch
            {
                0 => prefs.Recent.Where(p => prefs.LastOpened.ContainsKey(p)),
                1 => prefs.Recent.Where(p => prefs.Favorites.Contains(p, Projects.Paths)),
                _ => prefs.Recent.OrderBy(projects.DisplayName),
            };
        var visible = rows.Where(p =>
                Match(p, query)
                || Match(projects.DisplayName(p), query)
                || Match(projects.For(p)?.Name, query)
                || summaries.GetValueOrDefault(p)?.Technology.Matches(query.Trim()) == true
            )
            .ToArray();
        var labels = new[] { Strings.Recent, Strings.Favorites, Strings.AllRepos };
        SvgDocument[] icons = [L.Clock, L.Star, L.Bookmark];
        Node RootBtn() => Btn(Strings.Repositories, () => Home(), L.House, "flat");
        Node heading = group
            ? Box(
                "line",
                RootBtn(),
                Icon(L.ChevronRight),
                Mark(selectedGroup),
                T(selectedGroup?.Name ?? Strings.Ungrouped, "title grow"),
                selectedGroup?.Folder is { } folder ? Btn(Strings.ScanForRepositories, () => Rescan(folder), L.RefreshCw, "outline rescan") : null,
                selectedGroup != null ? Btn(Strings.ManageProject, () => GroupEditor(selectedGroup), L.Settings) : null,
                visible.Length > 0
                    ? Btn(
                        Strings.OpenAll,
                        () =>
                        {
                            foreach (var p in visible)
                                if (!tabs.Contains(p, Projects.Paths))
                                    tabs.Add(p);
                            SelectTab(visible[0]);
                            _ = PreloadTabs();
                            Invalidate();
                        },
                        L.LayoutGrid,
                        "primary"
                    )
                    : null
            )
            : Box(
                "line",
                T(Strings.Repositories, "title"),
                Gap(),
                prefs.HideProjects && prefs.Recent.Count > 0 ? Btn(Strings.AddProjectFolder, AddProjectFolder, L.FolderPlus) : null,
                Btn(Strings.NewRepository, () => LocationDialog(false), L.Plus),
                Btn(Strings.CloneRepository, () => LocationDialog(true), L.Download),
                Btn(Strings.OpenRepository, () => Run(Strings.SelectRepository, Pick, picking: true), L.FolderOpen, "primary")
            );
        var nav = Box("homeNav");
        if (!group)
            for (var i = 0; i < 3; i++)
            {
                var n = i;
                nav.Children.Add(Hit("homeTab" + (i == homeTab ? " under" : ""), () => Update(() => homeTab = n), Icon(icons[n]), T(labels[n])));
            }
        else
            nav.Children.Add(T(Strings.HomeRepositories(visible.Length), "strong"));
        if (selectedGroup?.Folder is { } root)
            nav.Children.Add(Box("line grow", Icon(L.Folder, 14, "muted"), Hint(root, T(FitLabel(root, 264, prefs.Fonts.UiSize - 1, path: true), "small muted grow"))));
        else
            nav.Children.Add(Gap());
        nav.Children.Add(Search(Strings.NamePathOrLanguage, query, s => Update(() => query = s), "homeSearch"));
        return Box(
            "home",
            heading,
            nav,
            Box(
                "tableHead",
                T(Strings.HomeRepository, "grow"),
                T(group ? Strings.ProjectType : Strings.Project, "projectCol"),
                T(Strings.CurrentBranch, "branchCol"),
                T(Strings.WorkingTree, "stateCol"),
                T(Strings.LastOpened, "timeCol"),
                Box("toolsCol")
            ),
            visible.Length > 0 ? ListBox("scroll grow", visible.Select(p => RepoLine(p, group))) : EmptyHome()
        );
    }

    Node EmptyHome()
    {
        Node Empty(string header, string message, Node? action = null) => Box("empty", Icon(L.FolderOpen, 32, "muted"), T(header, "headline"), T(message, "muted"), action);
        if (!string.IsNullOrWhiteSpace(query))
            return Empty(Strings.NoMatchingRepositories, Strings.TryAnotherNamePathOrLanguage, Btn(Strings.ClearSearch, () => Update(() => query = ""), L.X));
        if (selectedGroup is { } group)
            return Empty(Strings.NoRepositoriesInThisProject, Strings.SelectExistingRepositoriesInManageProject, Btn(Strings.SelectRepository, () => GroupEditor(group), L.Plus));
        if (prefs.Recent.Count == 0 || ungroupedOnly)
            return Empty(
                prefs.Recent.Count == 0 ? Strings.AddYourFirstProject : Strings.NoUngroupedRepositories,
                Strings.DropAParentFolderToCreateA,
                Box(
                    "line",
                    Btn(Strings.AddProjectFolder, AddProjectFolder, L.FolderPlus, "primary addFolder"),
                    Btn(Strings.HomeOpenRepository, () => Run(Strings.SelectRepository, Pick, picking: true), L.FolderOpen)
                )
            );
        if (homeTab == 1)
            return Empty(Strings.NoFavoritesYet, Strings.ClickTheStarNextToARepository, Btn(Strings.ViewAllRepositories, () => Update(() => homeTab = 2)));
        return Empty(Strings.NoRecentRepositories, Strings.RepositoriesYouOpenAppearHereMostRecent, Btn(Strings.ViewAllRepositories, () => Update(() => homeTab = 2)));
    }

    string DisplayPath(string path)
    {
        if (selectedGroup?.Folder is not { } root)
            return path;
        var relative = Path.GetRelativePath(root, path);
        if (relative == "." || Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar))
            return path;
        return Path.Combine(Path.GetFileName(root), relative);
    }

    Node RepoLine(string p, bool group)
    {
        var item = summaries.GetValueOrDefault(p);
        var tech = item?.Technology ?? Technology.Empty;
        var g = projects.For(p);
        var starred = prefs.Favorites.Contains(p, Projects.Paths);
        void Star() =>
            Update(
                () =>
                {
                    if (starred)
                        prefs.Favorites.RemoveAll(x => Projects.Paths.Equals(x, p));
                    else
                        prefs.Favorites.Add(p);
                },
                true
            );
        void OpenHere() => SelectTab(p);
        var table = (int)((panelWindowWidth - projectsWidth) * (NarrowWindow ? 1 : .92)) - (NarrowWindow ? 65 : 17);
        var nameWidth = (int)(table * (NarrowWindow ? 0.43 : 0.46)) - 170;
        var branchWidth = (int)(table * (NarrowWindow ? .18 : .14)) - 25;
        var size = prefs.Fonts.UiSize - 1;
        var branch = item?.Branch ?? "…";
        var row = Hit(
            "repoLine",
            OpenHere,
            Box(
                "line grow",
                Box("glyph", BadgeIcon(p, 23)),
                Box("names", T(projects.DisplayName(p), "strong"), Hint(p, T(FitLabel(DisplayPath(p), nameWidth, size, path: true), "small muted")))
            ),
            group
                ? T(Shorten(tech.DisplayKind, 16), "projectCol")
                : Hit("projectCol line", () => Home(g, g == null), Mark(g, true), T(Shorten(g?.Name ?? Strings.Ungrouped, 12), "small")),
            Box("line branchCol", Icon(Graphic("branch"), 14, "muted"), Hint(branch, T(BranchLabel(branch, branchWidth, size), "grow small"))),
            Box(
                "line stateCol",
                item == null ? T(Strings.HomeLoading, "small muted")
                    : item.Error != null ? T(Strings.Unavailable, "error small")
                    : item.Conflict ? Box("line", Icon(L.CircleAlert, 14, "error"), T(Strings.HomeConflicts, "small error"))
                    : item.Changes > 0 ? Box("line", Box("dot"), T(item.Changes + Strings.Changed, "small"))
                    : Box("line", Icon(L.Check, 14, "cleanCheck"), T(Strings.Clean, "small muted"))
            ),
            T(prefs.LastOpened.TryGetValue(p, out var time) ? Since(time) : "—", "timeCol small muted"),
            Box(
                "toolsCol line",
                Tool(L.Star, starred ? Strings.RemoveFromFavorites : Strings.Favorite, Star, starred ? "gold" : ""),
                Tool(L.Ellipsis, Strings.RepositoryDetailsAndProject, () => RepoEditor(p), "manageRepo")
            )
        );
        row.Key = p;
        return row;
    }
}
