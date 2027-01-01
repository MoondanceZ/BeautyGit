using BeautyGit.Core;

static class GitSettingsChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var profile = Path.Combine(dir.FullName, "sync-settings.json");
        File.WriteAllText(profile, "{}");
        var prefs = Preferences.Load(profile);
        test(
            prefs.SidebarWidth == null && prefs.ProjectsWidth == null && prefs.InspectorHeight == null && prefs.CommitEditorHeight == null && prefs.CommitMessageRatio == null,
            "existing profiles keep responsive panel sizes"
        );
        test(prefs.Fonts == new FontPreferences(), "existing profiles keep the original interface and code fonts");
        test(!new Preferences().ShowReviewMarks && !prefs.ShowReviewMarks, "review marks default to hidden for new and existing profiles");
        test(
            prefs.Sync == new SyncPreferences()
                && !prefs.Sync.AutoFetch
                && prefs.Sync.RejectedPush == PushRejectionMode.Ask
                && prefs.PullFor(null) == PullMode.FastForward
                && !prefs.Sync.CheckSubmodules,
            "older profiles do not opt into automatic updates"
        );
        prefs.GitPath = GitInstallation.Executable;
        prefs.IgnoreCrAtEol = true;
        prefs.Sync = new SyncPreferences
        {
            RejectedPush = PushRejectionMode.Rebase,
            DefaultPull = PullMode.Merge,
            Prune = true,
            AutoFetch = true,
            FetchMinutes = 17,
            AutoStash = true,
            AutoStashBranches = true,
            CheckSubmodules = true,
        };
        string first = Path.Combine(dir.FullName, "one", "Repo"),
            other = Path.Combine(dir.FullName, "two", "Repo");
        prefs.SetRepositoryPull(first, PullMode.Rebase);
        prefs.Save(profile);
        var loaded = Preferences.Load(profile);
        test(
            loaded.Sync == prefs.Sync && loaded.IgnoreCrAtEol && loaded.GitPath == prefs.GitPath && (await GitInstallation.Version(prefs.GitPath)).Length > 0,
            "persist sync, Git path and diff preferences"
        );
        test(
            loaded.PullFor(first) == PullMode.Rebase
                && loaded.PullFor(other) == PullMode.Merge
                && (!OperatingSystem.IsWindows() || loaded.PullFor(first.ToUpperInvariant()) == PullMode.Rebase),
            "pull overrides are scoped by full repository path and survive a restart"
        );
        test(loaded.Sync.RejectionFor(loaded.PullFor(other)) == PushRejectionMode.Rebase, "an explicit push policy stays independent of pull preferences");
        loaded.Sync = loaded.Sync with { RejectedPush = PushRejectionMode.FollowPull };
        loaded.Save(profile);
        loaded = Preferences.Load(profile);
        test(
            loaded.Sync.RejectionFor(loaded.PullFor(first)) == PushRejectionMode.Rebase && loaded.Sync.RejectionFor(loaded.PullFor(other)) == PushRejectionMode.Merge,
            "follow pull resolves the current repository's effective method"
        );
        loaded.Sync = loaded.Sync with { DefaultPull = PullMode.FastForward };
        test(
            loaded.PullFor(first) == PullMode.Rebase && loaded.Sync.RejectionFor(loaded.PullFor(other)) == PushRejectionMode.Stop,
            "fast-forward only never triggers an automatic merge or rebase on rejection"
        );
        loaded.SetRepositoryPull(first, null);
        test(loaded.RepositoryPull(first) == null && loaded.PullFor(first) == PullMode.FastForward, "removing an override restores the latest global default");
        loaded.SetRepositoryPull(first, PullMode.Merge);
        new Projects(loaded).Forget(first);
        test(loaded.RepositoryPull(first) == null, "forgetting a repository also clears its pull override");
        var edit = loaded.SettingsDraft();
        test(edit.AutoCheckUpdates, "automatic release checks default to enabled");
        edit.AutoCheckUpdates = false;
        var now = DateTimeOffset.UtcNow;
        loaded.UpdateReminder = new("v1.2.3", now.AddHours(24));
        edit.SetRepositoryPull(first, PullMode.Merge);
        edit.Sync = edit.Sync with { DefaultPull = PullMode.Rebase };
        edit.Templates.Add(new("team", "{{diff}}"));
        edit.Template = edit.Templates.Count - 1;
        edit.Avatars = false;
        test(edit.Theme == "纯白" && new Preferences { Theme = "unknown" }.Theme == "纯白", "legacy and invalid themes fall back to pure white");
        foreach (var mode in new[] { "纯白", "浅色", "深色", "纯黑", "跟随系统" })
            test(
                new Preferences { Theme = mode }
                    .SettingsDraft()
                    .Theme == mode,
                "theme retained in draft: " + mode
            );
        edit.Theme = "跟随系统";
        edit.Accent = "#234ABC";
        edit.ShowReviewMarks = true;
        edit.Fonts = new("Microsoft YaHei", 16, "Cascadia Mono", 18, CodeSpacing.Relaxed);
        test(loaded.Fonts == new FontPreferences(), "font preview is isolated from the live profile");
        edit.Provider = 1;
        edit.CodexModel = "fixture";
        edit.IgnoreCrAtEol = false;
        test(
            loaded.RepositoryPull(first) == null && loaded.Templates.Count == edit.Templates.Count - 1 && loaded.Avatars,
            "editing settings does not mutate the active profile or repository defaults"
        );
        loaded.Recent.Add(other);
        loaded.SidebarWidth = 265;
        loaded.ProjectsWidth = 345;
        loaded.InspectorHeight = 320;
        loaded.CommitEditorHeight = 176;
        loaded.CommitMessageRatio = .57;
        var session = new TabSession([other], other, "work");
        var writeFailed = false;
        try
        {
            loaded.SaveSettings(edit, session, Path.Combine(profile, "bad.json"));
        }
        catch (IOException)
        {
            writeFailed = true;
        }
        test(loaded.Theme == "纯白" && Preferences.Load(profile).Theme == "纯白", "failed saves do not publish the preview theme");
        test(loaded.Fonts == new FontPreferences() && Preferences.Load(profile).Fonts == loaded.Fonts, "a failed save leaves the original typography in place");
        test(
            writeFailed && loaded.RepositoryPull(first) == null && loaded.Avatars && Preferences.Load(profile).Avatars,
            "a failed settings save keeps the active and stored preferences"
        );
        test(!loaded.ShowReviewMarks && !Preferences.Load(profile).ShowReviewMarks, "unsaved review marks stay hidden");
        loaded.SaveSettings(edit, session, profile);
        var saved = Preferences.Load(profile);
        test(loaded.Theme == "跟随系统" && saved.SettingsDraft().Theme == "跟随系统" && saved.Accent == edit.Accent, "theme and custom accent round trip independently");
        test(!loaded.AutoCheckUpdates && !saved.SettingsDraft().AutoCheckUpdates, "disabling automatic release checks survives restart");
        test(
            saved.UpdateReminder is { } reminder && reminder.Hides("v1.2.3", now.AddHours(23)) && !reminder.Hides("v1.2.4", now) && !reminder.Hides("v1.2.3", now.AddHours(24)),
            "a reminder set while preferences are open only hides the same release for 24 hours"
        );
        test(loaded.ShowReviewMarks && saved.ShowReviewMarks && saved.SettingsDraft().ShowReviewMarks, "explicitly enabled review marks survive saving and reopening settings");
        test(
            saved.SidebarWidth == 265 && saved.ProjectsWidth == 345 && saved.InspectorHeight == 320 && saved.CommitEditorHeight == 176 && saved.CommitMessageRatio == .57,
            "saving settings preserves panel sizes adjusted after opening the form"
        );
        test(
            saved.Fonts == edit.Fonts && loaded.Fonts == saved.Fonts && saved.SettingsDraft().Fonts == saved.Fonts,
            "independent interface and code fonts, sizes and line spacing survive a restart"
        );
        test(
            saved.Recent.Contains(other)
                && saved.Session?.Active == other
                && saved.Templates[saved.Template].Name == "team"
                && !saved.Avatars
                && saved.Accent == edit.Accent
                && saved.Provider == 1
                && saved.CodexModel == "fixture"
                && !saved.IgnoreCrAtEol
                && saved.PullFor(first) == PullMode.Merge
                && saved.PullFor(other) == PullMode.Rebase
                && loaded.Sync == saved.Sync,
            "one save applies all preferences without replacing current workspace navigation"
        );
        File.WriteAllText(profile, """{"Fonts":{"UiFamily":null,"UiSize":-1,"CodeFamily":"Consolas","CodeSize":128,"Spacing":77}}""");
        test(Preferences.Load(profile).Fonts == new FontPreferences(CodeFamily: "Consolas"), "invalid font settings fall back independently without losing valid choices");
        File.WriteAllText(profile, """{"Sync":{"FetchMinutes":0,"RejectedPush":99,"DefaultPull":42},"RepositoryPullModes":{"bad":99}}""");
        loaded = Preferences.Load(profile);
        test(loaded.Sync == new SyncPreferences() && loaded.RepositoryPull("bad") == null, "invalid sync settings revert to safe defaults");
        var blocked = false;
        try
        {
            GitInstallation.Resolve(profile);
        }
        catch (ArgumentException)
        {
            blocked = true;
        }
        test(blocked, "Git path must identify an installed Git executable");

        var repo = await Repository.Init(Path.Combine(dir.FullName, "git config"));
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, GitInstallation.Executable, args)).Require().Trim();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.hooksPath", Path.Combine(dir.FullName, "nohooks"));
        var original = await repo.ReadGitSettings();
        var changed = new GitSettings("同步测试", "test@example.invalid", "input", "true");
        var invalid = false;
        try
        {
            await repo.SaveGitSettings(original.Local, changed with { Email = "partial@" });
        }
        catch (ArgumentException)
        {
            invalid = true;
        }
        test(invalid && (await repo.ReadGitSettings()).Local == original.Local, "invalid email rejects the entire identity change");
        await repo.SaveGitSettings(original.Local, changed);
        var settings = await repo.ReadGitSettings();
        test(
            settings.Local == changed && settings.Inherited == original.Inherited && settings.Effective == changed,
            "read and write only the repository identity, autocrlf and SSL settings"
        );
        var stale = false;
        try
        {
            await repo.SaveGitSettings(original.Local, changed);
        }
        catch (InvalidOperationException)
        {
            stale = true;
        }
        test(stale, "repository settings reject stale edits");
        await repo.SaveGitSettings(changed, changed with { AutoCrlf = null, SslVerify = null });
        var restored = await repo.ReadGitSettings();
        test(
            restored.Local.AutoCrlf == null
                && restored.Local.SslVerify == null
                && restored.Effective.SslVerify == original.Inherited.SslVerify
                && restored.Effective.AutoCrlf == original.Inherited.AutoCrlf,
            "inherit removes only selected local overrides"
        );
        await Git("config", "core.autocrlf", "false");
        var file = Path.Combine(repo.Root, "demo.txt");
        File.WriteAllText(file, "base\n");
        await repo.Stage(null);
        await repo.Commit("first");
        await Git("branch", "next");
        File.WriteAllText(file, "base\r\n");
        var change = (await repo.ReadChanges()).Single();
        test((await repo.Diff(change, false)).Contains("+base"), "raw diff includes end of line changes");
        repo.IgnoreCrAtEol = true;
        test(await repo.Diff(change, false) == "" && (await repo.Diff(change, false, exact: true)).Contains("+base"), "preview hides only CR at EOL, exact diff remains available");
        await repo.Stage(null);
        test((await repo.StagedPatch()).Contains("+base"), "ignore CR at EOL leaves staged bytes unchanged");

        File.WriteAllText(file, "draft\n");
        var untracked = Path.Combine(repo.Root, "note.txt");
        File.WriteAllText(untracked, "untracked");
        await repo.CheckoutWithStash(await repo.Load(), () => repo.Execute("switch", "next"));
        test(
            (await repo.Load()).Branch == "next"
                && File.ReadAllText(file) == "draft\n"
                && File.ReadAllText(untracked) == "untracked"
                && (await repo.StagedPatch()).Contains("+base")
                && (await repo.ReadStashes()).Length == 0,
            "checkout restores tracked worktree and index, leaves untracked files alone"
        );
        var failed = false;
        try
        {
            await repo.CheckoutWithStash(await repo.Load(), () => repo.Execute("switch", "missing"));
        }
        catch (InvalidOperationException)
        {
            failed = true;
        }
        test(failed && File.ReadAllText(file) == "draft\n" && (await repo.ReadStashes()).Length == 0, "failed checkout also restores edits");
        await Git("restore", "--staged", "--worktree", "--", "demo.txt");
        File.WriteAllText(file, "conflicting branch\n");
        await repo.Stage(change);
        await repo.Commit("conflicting");
        await repo.Execute("switch", "main");
        File.WriteAllText(file, "pending\n");
        var conflict = false;
        try
        {
            await repo.CheckoutWithStash(await repo.Load(), () => repo.Execute("switch", "next"));
        }
        catch (InvalidOperationException)
        {
            conflict = true;
        }
        test(conflict && await repo.HasConflicts() && (await repo.ReadStashes()).Length == 1, "checkout restore conflict keeps the identified stash");
        await Git("reset", "--hard", "HEAD");
        await repo.Execute("switch", "main");
        var bare = Path.Combine(dir.FullName, "fetch.git");
        await Git("init", "--bare", "-b", "main", bare);
        await repo.SaveRemote(null, "origin", bare);
        await Git("push", "-u", "origin", "main");
        await Git("push", "origin", "main:old");
        await Git("push", bare, "next:main");
        await Git("--git-dir", bare, "update-ref", "-d", "refs/heads/old");
        var before = await Git("rev-parse", "HEAD");
        await Git("config", "--add", "remote.origin.fetch", "+refs/heads/*:refs/heads/forbidden/*");
        await repo.FetchInBackground(false, default);
        var fresh = await repo.Load();
        test(fresh.RemoteByName("origin/old") != null, "background fetch honors no prune");
        test(fresh.Behind == 1 && fresh.Upstream == "origin/main", "background fetch advances remote tracking and reports behind count");
        test(
            !fresh.Branches.Any(n => n.StartsWith("forbidden/")) && fresh.Head == before && File.ReadAllText(file) == "base\n",
            "background fetch skips custom mappings into local branches without touching the workspace"
        );
        await repo.FetchInBackground(true, default);
        test((await repo.Load()).RemoteByName("origin/old") == null && await Git("rev-parse", "HEAD") == before, "optional pruning deletes stale tracking refs only");
        var guarded = false;
        try
        {
            await repo.FetchRemote("origin", default, true);
        }
        catch (InvalidOperationException)
        {
            guarded = true;
        }
        test(guarded, "manual pruning guards custom destinations outside remote tracking");
        await Git("config", "--unset-all", "remote.origin.fetch", "forbidden");
        await Git("update-ref", "refs/remotes/origin/obsolete", before);
        await Git("push", bare, "main:parallel");
        await repo.Pull("main", before, "origin", "parallel", PullMode.FastForward, prune: true);
        test((await repo.Load()).RemoteByName("origin/obsolete") == null && await Git("rev-parse", "HEAD") == before, "targeted pull also prunes obsolete tracking refs");
        File.WriteAllText(Path.Combine(repo.Root, "keep.txt"), "first\n");
        await repo.Stage(null);
        await repo.Commit("parallel");
        File.WriteAllText(untracked, "changed\n");
        var plan = await repo.PrepareMerge("main", await Git("rev-parse", "HEAD"), "next");
        await repo.Merge(plan, MergeMode.Default, autoStash: true);
        test(
            File.ReadAllText(untracked) == "changed\n" && await Git("rev-parse", "HEAD^2") == await Git("rev-parse", "next"),
            "merge autostash restores work on diverged branches"
        );
    }
}
