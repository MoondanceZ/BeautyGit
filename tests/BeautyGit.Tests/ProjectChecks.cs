using BeautyGit.Core;

static class ProjectChecks
{
    public static async Task Run(DirectoryInfo temp, Action<bool, string> check)
    {
        string PathIn(string name) => Path.Combine(temp.FullName, name);
        var folder = temp.CreateSubdirectory("晨光 Project").FullName;
        string Sub(string name) => Path.Combine(folder, name);
        var core = await Repository.Init(Sub("Core"));
        var api = await Repository.Init(Sub("服务/API"));
        await Repository.Init(Sub("Core/modules/inner"));
        await Repository.Init(Sub("node_modules/dependency"));
        Directory.CreateDirectory(Sub("assets/icons"));
        Directory.CreateDirectory(Sub("无效仓库/.git"));
        var worktree = Sub("独立工作树");
        (await Runner.Run(temp.FullName, "git", ["init", "-q", "--separate-git-dir", PathIn("metadata"), worktree])).Require();

        var scan = await ProjectFolder.Discover(folder + Path.DirectorySeparatorChar);
        check(
            scan.Folder == folder && scan.Repositories.Length == 3 && scan.Repositories.ToHashSet(Projects.Paths).SetEquals([core.Root, api.Root, worktree]),
            "folder scan includes nested repositories and gitfiles, stops at Git roots"
        );
        check(scan.Skipped == 1, "skip invalid .git markers while importing valid siblings");
        check((await ProjectFolder.Discover(core.Root)).Repositories.Single() == core.Root, "select one repository as the folder");

        var note = Sub("note.txt");
        File.WriteAllText(note, "Not a folder");
        var drop = await FolderDrop.Discover([
            folder,
            folder + Path.DirectorySeparatorChar,
            core.Root,
            api.Root,
            worktree,
            core.Root,
            note,
            Sub("assets"),
            Sub("missing"),
            Path.Combine(core.Root, ".git"),
        ]);
        check(
            drop.Groups.Length == 1 && drop.Groups[0].Folder == folder && drop.Groups[0].Repositories.Length == 3,
            "a dropped parent becomes one project even when the path is repeated"
        );
        check(drop.Repositories.SequenceEqual([core.Root, api.Root, worktree], Projects.Paths), "dropped repositories and worktrees open in selection order without duplicates");
        check(drop.Ignored == 4 && File.ReadAllText(note) == "Not a folder", "ignore unrelated files, empty paths and Git metadata");
        var one = temp.CreateSubdirectory("只含一个仓库").FullName;
        await Repository.Init(Path.Combine(one, "app"));
        var both = await FolderDrop.Discover([folder, one]);
        check(both.Groups.Length == 2 && both.Repositories.Length == 0, "two parent folders produce separate projects even with a single child");
        bool abort = false;
        try
        {
            await FolderDrop.Discover([folder, core.Root], new CancellationToken(true));
        }
        catch (OperationCanceledException)
        {
            abort = true;
        }
        check(abort, "cancel batch discovery before applying a drop");

        var prefs = new Preferences();
        var projects = new Projects(prefs);
        projects.Register(core.Root);
        var time = prefs.LastOpened[core.Root];
        prefs.Favorites.Add(core.Root);
        projects.Register(api.Root);
        projects.Set(null, "原有项目", 1, 0, [api.Root]);
        var (project, added, taken) = projects.Import(scan, 6, 2);
        check(project.Name == "晨光 Project" && project.Folder == folder && added == 2 && taken == 1, "automatic folder name and project counts");
        check(projects.For(api.Root)?.Name == "原有项目" && projects.For(core.Root) == project, "respect prior groups, adopt ungrouped repositories");
        check(
            prefs.Recent.Count == 3 && prefs.LastOpened[core.Root] == time && !prefs.LastOpened.ContainsKey(worktree) && prefs.Favorites.Single() == core.Root,
            "keep favorites and actual recent history"
        );
        project.Folded = true;
        check(
            projects.Import(scan, 3, 4).Added == 0 && !project.Folded && prefs.Projects.Count == 2 && project.Members.Count == 2,
            "select existing folder without duplicating members"
        );
        var outside = await Repository.Init(PathIn("其他仓库"));
        projects.Register(outside.Root);
        projects.Set(project, "手动改名", 2, 1, [.. project.Members, outside.Root]);
        var settings = PathIn("projects.json");
        projects.SetDisplayName(core.Root, "  核心服务  ");
        prefs.Save(settings);
        prefs = Preferences.Load(settings);
        projects = new Projects(prefs);
        check(
            projects.DisplayName(core.Root) == "核心服务" && Directory.Exists(core.Root) && projects.For(core.Root)?.Name == "手动改名",
            "repository display name persists without moving folder or changing group"
        );
        projects.SetDisplayName(core.Root, "   ");
        check(projects.DisplayName(core.Root) == "Core" && !prefs.RepositoryNames.ContainsKey(core.Root), "clear alias to restore folder name");
        projects.SetDisplayName(api.Root, "多个仓库同名");
        projects.SetDisplayName(core.Root, "多个仓库同名");
        check(prefs.RepositoryNames.Count == 2, "duplicate repository aliases keep separate paths");
        var next = await Repository.Init(Sub("服务/新仓库"));
        var rescan = projects.Import(await ProjectFolder.Discover(folder), 6, 4);
        check(
            rescan.Group.Name == "手动改名" && rescan.Group.Mark == 2 && rescan.Group.Color == 1 && rescan.Group.Folder == folder,
            "rescan after restarting preserves project settings"
        );
        check(
            rescan.Added == 1 && projects.For(next.Root) == rescan.Group && projects.For(outside.Root) == rescan.Group && prefs.Projects.Count == 2,
            "rescan discovers new repo and retains manually added repo"
        );
        var duplicate = temp.CreateSubdirectory("另一个目录/手动改名").FullName;
        await Repository.Init(Path.Combine(duplicate, "App"));
        check(projects.Import(await ProjectFolder.Discover(duplicate), 6, 2).Group.Name == "手动改名 (2)", "different folder with same name gets unique name");
        var count = prefs.Projects.Count;
        async Task<bool> Rejected(string dir)
        {
            var result = await ProjectFolder.Discover(dir);
            try
            {
                projects.Import(result, 6, 2);
                return false;
            }
            catch (InvalidOperationException)
            {
                return count == prefs.Projects.Count;
            }
        }
        check(await Rejected(Sub("assets")), "do not create empty group");
        check(await Rejected(Sub("服务")), "do not create group if every repo belongs to other groups");
        bool cancelled = false;
        try
        {
            await ProjectFolder.Discover(folder, new CancellationToken(true));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        check(cancelled && prefs.Projects.Count == count, "cancel before import without mutating projects");
        projects.Forget(api.Root);
        check(projects.DisplayName(api.Root) == "API" && projects.DisplayName(core.Root) == "多个仓库同名", "forget only the matching repository alias");
    }
}
