using BeautyGit.Core;

static class ExecutionTraceChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var repo = await Repository.Init(Path.Combine(dir.FullName, "trace"));
        var remote = Path.Combine(dir.FullName, "private-destination.git");
        async Task Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("init", "--bare", remote);
        await repo.SetIdentity("Test", "trace@example.invalid");
        await repo.SaveRemote(null, "origin", remote);
        File.WriteAllText(repo.WorkPath("private-file.txt"), "private content");
        using var trace = new ExecutionTrace();
        await repo.Stage(null);
        await repo.Commit("private message");
        await Git("push", "--", "origin", "main");
        var log = string.Join('\n', trace.Lines());
        test(log.Contains("git commit -F -") && log.Contains("git push --progress origin main"), "trace records foreground commands");
        test(log.Contains("Writing objects:") && trace.Current.Command == "", "piped Git progress is available and clears after exit");
        await Git("config", "--local", "demo.value", "private-config");
        await Git("config", "--get", "demo.value");
        await Git("log", "--format=private-format:%s");
        test(!trace.Lines().Any(l => l.Contains("private")), "file paths, stdin, option values and stdout stay private");
        var before = trace.Revision;
        await Runner.Run(repo.Root, "git", ["status"], background: true);
        test(trace.Revision == before, "background refresh does not displace a user command");

        async Task<string[]> Job(string verb)
        {
            using var job = new ExecutionTrace();
            await Git(verb);
            return job.Lines();
        }
        var jobs = await Task.WhenAll(Job("status"), Job("branch"));
        test(jobs[0].Single().Contains("git status") && jobs[1].Single().Contains("git branch") && trace.Revision == before, "parallel operation logs are isolated");
        await Git("fetch", "--all");
        test(trace.Lines()[0].Contains("git fetch"), "nested scopes restore the parent trace");
        var failed = await Runner.Run(repo.Root, "git", ["rev-parse", "--verify", "missing"]);
        test(failed.Code != 0 && trace.Current.Command == "" && trace.Lines()[0].Contains("退出码"), "failed commands release the active slot");

        // Use Git as an offline stand-in for CLI processes writing to stdout and stderr.
        using var cli = new ExecutionTrace();
        var reply = await Runner.Run(repo.Root, "git", ["rev-parse", "--", "--model", "mock", "private-output"], cliProvider: 1);
        test(reply.Require().Contains("private-output") && cli.Lines() is [var command] && command.EndsWith("--model mock -"), "CLI stdout adds no progress entries");
        var error = await Runner.Run(repo.Root, "git", ["rev-parse", "--verify", "missing"], cliProvider: 2);
        var lines = cli.Lines();
        test(
            error.Code != 0 && error.Error.Length > 0 && lines.Length == 3 && lines[0].Contains("退出码") && lines[1].EndsWith("agy models"),
            "CLI stderr keeps only command and exit status"
        );
    }
}
