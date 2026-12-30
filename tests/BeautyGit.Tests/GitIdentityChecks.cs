using BeautyGit.Core;

static class GitIdentityChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        string? previous = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL");
        string? system = Environment.GetEnvironmentVariable("GIT_CONFIG_NOSYSTEM");
        string profile = Path.Combine(dir.FullName, "test-global.gitconfig");
        try
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", profile);
            Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
            var empty = await GitIdentity.ReadGlobal();
            test(empty == new GitIdentity() && !File.Exists(profile), "missing global identity can be read without creating a config file");
            var defaults = new GitIdentity("林 雨", "lin@example.invalid");
            await GitIdentity.SaveGlobal(empty, defaults);
            var repo = await Repository.Init(Path.Combine(dir.FullName, "global identity"));
            async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, GitInstallation.Executable, args)).Require().Trim();
            test(
                await GitIdentity.ReadGlobal() == defaults
                    && await Git("config", "--global", "user.name") == defaults.UserName
                    && await Git("config", "user.email") == defaults.Email,
                "global commit defaults apply to a new repository"
            );
            await Git("config", "--global", "core.autocrlf", "input");
            await Git("config", "--local", "user.email", "work@example.invalid");
            var next = new GitIdentity("新名字", "new@example.invalid");
            await GitIdentity.SaveGlobal(defaults, next);
            var settings = await repo.ReadGitSettings();
            test(
                settings.Local.UserName == null
                    && settings.Effective.UserName == next.UserName
                    && settings.Effective.Email == "work@example.invalid"
                    && settings.Inherited.Email == next.Email,
                "repository overrides can apply to a single identity field"
            );
            await repo.SaveGitSettings(settings.Local, settings.Local with { Email = null });
            test(await Git("config", "user.email") == next.Email, "removing a repository override falls back to the global email");
            bool invalid = false,
                stale = false;
            try
            {
                await GitIdentity.SaveGlobal(next, new("changed", "invalid@"));
            }
            catch (ArgumentException)
            {
                invalid = true;
            }
            try
            {
                await GitIdentity.SaveGlobal(defaults, new("changed", "stale@example.invalid"));
            }
            catch (InvalidOperationException)
            {
                stale = true;
            }
            test(invalid && stale && await GitIdentity.ReadGlobal() == next, "invalid and stale requests leave global identity unchanged");
            await GitIdentity.SaveGlobal(next, new(next.UserName, null));
            test(
                await GitIdentity.ReadGlobal() == new GitIdentity(next.UserName, null) && await Git("config", "--global", "core.autocrlf") == "input",
                "clearing a global field keeps the other field and unrelated settings"
            );
            await Git("config", "--global", "--add", "user.email", "one@example.invalid");
            await Git("config", "--global", "--add", "user.email", "two@example.invalid");
            bool failed = false;
            try
            {
                await GitIdentity.SaveGlobal(await GitIdentity.ReadGlobal(), defaults);
            }
            catch (InvalidOperationException)
            {
                failed = true;
            }
            test(
                failed && await Git("config", "--global", "user.name") == next.UserName && (await Git("config", "--global", "--get-all", "user.email")).Split('\n').Length == 2,
                "global email write failure restores the name and preserves duplicate entries"
            );
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", previous);
            Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", system);
        }
    }
}
