using BeautyGit.Core;

static class TabSessionChecks
{
    public static void Run(DirectoryInfo temp, Action<bool, string> check)
    {
        var root = temp.CreateSubdirectory("恢复标签");
        string Repo(string name, bool linked = false)
        {
            var folder = root.CreateSubdirectory(name);
            if (linked)
                File.WriteAllText(Path.Combine(folder.FullName, ".git"), "gitdir: ../shared");
            else
                folder.CreateSubdirectory(".git");
            return folder.FullName;
        }
        string a = Repo("仓库 1"),
            b = Repo("linked", true),
            c = Repo("app"),
            d = Repo("测试/app");
        var missing = Path.Combine(root.FullName, "moved");
        var paths = new List<string> { a, b, c, d };
        check(TabSession.Move(paths, a, 4) && paths.SequenceEqual([b, c, d, a]), "drag to far right preserves the other tabs");
        check(TabSession.Move(paths, d, 0) && paths.SequenceEqual([d, b, c, a]), "drag to far left, duplicate names use full paths");
        check(TabSession.Move(paths, b, 3) && paths.SequenceEqual([d, c, b, a]), "insert between tabs from the left");
        check(TabSession.Move(paths, b, 1) && paths.SequenceEqual([d, b, c, a]), "insert between tabs from the right");
        check(
            !TabSession.Move(paths, b, 1)
                && !TabSession.Move(paths, b, 2)
                && !TabSession.Move(paths, a, -1)
                && !TabSession.Move(paths, missing, 0)
                && !TabSession.Move(paths, c, 5)
                && paths.SequenceEqual([d, b, c, a]),
            "cancel or drop next to self leaves order intact"
        );
        check(
            !TabSession.Move(paths, b, 3, 2) && !TabSession.Move(paths, c, 1, 2) && paths.SequenceEqual([d, b, c, a]),
            "drag cannot cross the boundary between pinned and regular tabs"
        );
        check(TabSession.Move(paths, d, 2, 2) && TabSession.Move(paths, a, 2, 2) && paths.SequenceEqual([b, d, a, c]), "the shared insertion slot is available to both groups");
        var settings = Path.Combine(root.FullName, "prefs.json");
        var prefs = new Preferences { Recent = [a, b], Session = new([.. paths], b, "work") };
        prefs.Save(settings);
        var restored = Preferences.Load(settings).Session!.Available();
        check(restored.Paths.SequenceEqual(paths) && restored.Active == b && restored.Page == "work", "session is independent of recents and survives a settings round trip");
        check(restored.Pinned.Length == 0, "default session has no pins");
        prefs.Session = new([c, b, missing, d, a], c, "work") { Pinned = [d, missing, b, b] };
        prefs.Save(settings);
        var pinned = Preferences.Load(settings).Session!.Available();
        check(
            pinned.Paths.SequenceEqual([b, d, c, a]) && pinned.Pinned.SequenceEqual([b, d]) && pinned.Active == c && pinned.Page == "work",
            "restore valid pins in tab order by path without changing the active tab"
        );
        var clean = new TabSession([a, "", b, "relative", missing, a, b, c], missing, "stash").Available();
        check(clean.Paths.SequenceEqual([a, b, c]) && clean.Active == c && clean.Page == "history", "drop stale and duplicate tabs and select surviving neighbor");
        check(new TabSession([b, a, missing], missing, "work").Available().Active == a, "missing last tab restores its left neighbor");
        check(new TabSession([missing], missing, "work").Available() == TabSession.Empty, "no surviving tabs opens home");
        check(new TabSession([c, d], null, "home").Available() is { Active: null, Page: "home", Paths.Length: 2 }, "remember explicit home selection");
        check(
            new TabSession([b, a], b, "stash").Available().Page == "stash" && new TabSession([b], b, "modal").Available().Page == "history",
            "restore stash view but never a dialog or transient operation"
        );
        string hash = new('a', 40);
        var history = new TabPosition
        {
            Selected = hash,
            Top = new(321.5, hash),
            History = new("窗口", "feat/search", false),
            BranchFolders = ["feat", "/folder/origin/topic"],
            Detail = new(1, "src/窗口.cs", true, 70, Collapsed: true),
        };
        var work = new TabPosition
        {
            Page = "work",
            Work = new("src/界面.cs", true, false, true, true),
            Scrolls = new() { ["workFiles"] = 420 },
            Diff = new(new("src/界面.cs", ":0"), 880, 800, 5, [1], true, 400, 1200),
        };
        prefs.Session = new([a, c, d, missing], null, "home")
        {
            Positions = new(Projects.Paths)
            {
                [c] = history,
                [d] = work,
                [b] = history,
                [missing] = work,
                [a] = new() { Page = "dialog" },
            },
        };
        prefs.Save(settings);
        var inactive = Preferences.Load(settings).Session!.Available();
        var positions = inactive.Positions!;
        check(inactive.Active == null && positions.Count == 2 && !positions.ContainsKey(missing) && !positions.ContainsKey(b), "home retains only valid open tab positions");
        check(
            positions[c].Top == history.Top
                && positions[c].History == history.History
                && positions[c].Detail == history.Detail
                && positions[c].BranchFolders.SequenceEqual(history.BranchFolders),
            "restore history, file, search and branch tree by full path"
        );
        check(
            positions[d].Work == work.Work
                && positions[d].Diff.File == work.Diff.File
                && positions[d].Diff.Y == 880
                && positions[d].Scrolls["workFiles"] == 420
                && positions[d].Diff.Collapsed.SequenceEqual([1]),
            "same basename, independent workspace and scrolls"
        );
        var old = new TabSession([d], d, "work");
        check(old.Available().Page == "work" && old.Available().Positions!.Count == 0, "session without bookmarks keeps its original page");
        check(
            (
                old with
                {
                    Positions = new()
                    {
                        [d] = new() { Selected = "not a commit", Range = new(-1, 7, false) },
                    },
                }
            )
                .Available()
                .Positions!.Count == 0,
            "a damaged cursor does not hide its repository"
        );
        File.WriteAllText(settings, "{}");
        check(Preferences.Load(settings).Session == null, "existing profiles without session data remain compatible");
    }
}
