using BeautyGit.Core;

static class StartupChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> check)
    {
        var profile = Path.Combine(root.FullName, "startup-settings.json");
        File.WriteAllText(profile, "{\"Avatars\":false,\"Templates\":null}", System.Text.Encoding.Unicode);
        var preferences = Preferences.Load(profile);
        preferences.Templates.Add(new("团队", "{{diff}}"));
        preferences.Session = new(["one", "two"], "two", "work") { Pinned = ["one"] };
        preferences.Save(profile);
        var restored = Preferences.Load(profile);
        check(
            restored.Session is { Active: "two", Page: "work", Pinned: ["one"] }
                && restored.Templates.Count == 4
                && !restored.DetailAvatars
                && new Preferences().Templates.Count == 3,
            "startup profile round-trip preserves previous defaults, tab order and private template lists"
        );

        TemplateSettingsChecks.Run(profile, check);

        var repo = await Repository.Init(root.CreateSubdirectory("startup checks").FullName);
        async Task Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        await repo.SetIdentity("Startup", "startup@example.invalid");
        var first = new string('a', 8191) + "\r";
        var last = "src/带空格 𠮷\nfile.cs";
        var key = (await Runner.Run(repo.Root, "git", ["hash-object", "-w", "--stdin"], first + "\0" + last + "\0")).Require().Trim();
        List<string> result = [];
        (await Runner.Run(repo.Root, "git", ["cat-file", "blob", key], stdoutLine: result.Add, nulDelimited: true)).Require();
        check(result.SequenceEqual([first, last]), "NUL records preserve terminal CR and embedded newlines across reads");

        File.WriteAllText(repo.WorkPath("App.cs"), "class App {}");
        await repo.Stage(null);
        await repo.Commit("first");
        await Git("branch", "feature/中文");
        await Git("tag", "v1.0");
        await Git("update-ref", "refs/remotes/origin/topic", "HEAD");
        await Git("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/topic");
        await Git("remote", "add", "origin", Path.Combine(root.FullName, "offline"));
        await Git("branch", "--set-upstream-to=origin/topic", "main");
        await Git("pack-refs", "--all");
        var stashCalls = 0;
        repo.CommandLogged += e =>
        {
            if (e.Name == "stash")
                Interlocked.Increment(ref stashCalls);
        };
        var state = await repo.Load();
        check(
            stashCalls == 0 && state.Stashes.Length == 0 && state.LocalRefs.ContainsKey("feature/中文") && state.Upstream == "origin/topic" && state.Tags.Contains("v1.0"),
            "packed branches, tracking and tags load without an empty stash process"
        );
        File.WriteAllText(repo.WorkPath("App.cs"), "edited");
        await Git("stash", "push", "-m", "shared");
        var linked = Path.Combine(root.FullName, "linked startup");
        await Git("worktree", "add", "--detach", linked, "HEAD");
        var other = await Repository.Open(linked);
        var snapshots = await Task.WhenAll(repo.Load(), other.Load());
        check(
            snapshots.All(s => s.Worktrees.Length == 2 && s.Worktrees.Single(w => !w.Main).Branch.Length == 0)
                && snapshots[1].Worktrees.Single(w => w.Current).Head == snapshots[1].Head,
            "detached worktrees are visible from both checkouts"
        );
        check(
            stashCalls == 1 && snapshots.All(s => s.Stashes.Length == 1) && snapshots[0].Stashes[0].Id == snapshots[1].Stashes[0].Id,
            "linked worktree discovers shared stash even without a local stash reflog"
        );
        File.WriteAllText(repo.WorkPath("新 文件.cs"), "class Other {}");
        var summary = await RepoSummary.Read(repo.Root, CancellationToken.None);
        check(
            summary.Branch == "main" && summary.Changes == 1 && summary.Technology.Languages["C#"] == 2,
            "parallel recent summary combines tracked and untracked sources with current status"
        );
    }
}
