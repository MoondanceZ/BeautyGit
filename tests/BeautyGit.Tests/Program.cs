using System.Net;
using BeautyGit.Core;

UiLocale.Use(UiLocale.Simplified);
var checks = 0;
void Test(bool condition, string name)
{
    if (!condition)
        throw new Exception("Failed: " + name);
    Console.WriteLine($"PASS {++checks:D2}  {name}");
}
Technology Tech(params string[] paths) => TechnologyDetector.Analyze(paths);
Test(Tech("Test.slnx", "src/App.csproj", "src/App.cs").Kind == "C# 解决方案 · SLNX", "C# SLNX");
Test(Tech("test.sln", "A.fsproj").Icon == "fs", "F# solution");
Test(Tech("demo.sln").Icon == "sln", "No C# guess for empty solution");
Test(Tech("demo.sln", "code/Main.vcxproj", "code/app.cpp").Icon == "cpp", "Visual C++ solution");
Test(Tech("a.sln", "App.csproj", "docs/site/index.js", "wwwroot/lib/a.js", "web/App.vue").Icon == "cs", "mixed solution");
Test(Tech("a.vue", "b.ts", "tsconfig.json").Icon == "vue", "Vue + TS");
Test(Tech("index.MTS", "decl.d.ts", "src/button.tsx", "style.css").Icon == "ts", "TypeScript JSX & declarations");
Test(Tech("src/app.js", "app.min.js", "dist/bundle.js", "lib/vendor/code.go").Languages["JavaScript"] == 1, "ignore bundle/vendor");
Test(Tech("Cargo.toml", "src/lib.rs", "target/debug/test.js").Icon == "rs", "Rust");
Test(Tech("Main.kt", "build.gradle.kts").Icon == "kt", "Gradle Kotlin");
Test(Tech("pom.xml", "src/Main.java").Icon == "java", "Maven Java");
Test(Tech("go.mod", "main.go").Icon == "go", "Go");
Test(Tech("README.md", "node_modules/other.ts", "lib/obj/test.cs", "app.g.cs", "dist/index.js").Icon == "repo", "unknown fallback");
Test(Tech("requirements.txt", "src/app.py", "src/index.html").Icon == "py", "Python");
Test(Tech("Folder With Space/控件.CS", "./other.js").Icon == "cs", "UTF-8 paths");
Test(Tech("a.cs", "b.js").Icon == Tech("b.js", "a.cs").Icon, "stable tie order");
Test(Tech("a.vue", "src/X.java", "src/Y.ts").Languages.Count == 3, "secondary languages");
var dir = Directory.CreateTempSubdirectory("BeautyGit.Tests-");
try
{
    LanguageChecks.Run(dir, Test);
    await TemplateLanguageChecks.Run(dir, Test);
    SourceHighlightChecks.Run(Test);
    await WorkingDocumentChecks.Run(dir, Test);
    await ReleaseChecks.Run(Test);
    FullPatchChecks.Run(Test);
    HunkContextChecks.Run(Test);
    ChangeListingChecks.Run(Test);
    ReviewChecks.Run(Test);
    TabCacheBudgetChecks.Run(Test);
    await HistoryPerformanceChecks.Run(dir, Test);
    await WorkspaceReviewChecks.Run(dir, Test);
    await CommitGeneratorChecks.Run(Test);
    await ExecutionTraceChecks.Run(dir, Test);
    await CommitPatchChecks.Run(dir, Test);
    await ImagePreviewChecks.Run(dir, Test);
    CommitTimeChecks.Run(dir, Test);
    ExplorerMenuChecks.Run(dir, Test);
    await AvatarChecks.Run(dir, Test);
    TechnologyChecks.Run(dir, Test);
    FileIconChecks.Run(Test);
    TabSessionChecks.Run(dir, Test);
    await DraftChecks.Run(dir, Test);
    await WorkspaceWatchChecks.Run(dir, Test);
    await RefreshChecks.Run(dir, Test);
    await ProjectChecks.Run(dir, Test);
    await GitReadChecks.Run(dir, Test);
    await FastReadChecks.Run(dir, Test);
    await StartupChecks.Run(dir, Test);
    await HistoryChecks.Run(dir, Test);
    await ChangeChecks.Run(dir, Test);
    await WorkspaceFlowChecks.Run(dir, Test);
    await WorktreeRemovalChecks.Run(dir, Test);
    await BranchChecks.Run(dir, Test);
    await RebaseChecks.Run(dir, Test);
    await RemoteChecks.Run(dir, Test);
    await BranchWorkflowChecks.Run(dir, Test);
    await PushUpdateChecks.Run(dir, Test);
    await GitIdentityChecks.Run(dir, Test);
    await GitSettingsChecks.Run(dir, Test);
    await CommitMenuChecks.Run(dir, Test);
    await CommitFileChecks.Run(dir, Test);
    await TagChecks.Run(dir, Test);
    await SelectionStashChecks.Run(dir, Test);
    await FileMenuChecks.Run(dir, Test);
    Revision R(string id, params string[] parents) => new(id, parents, "", "", DateTimeOffset.UnixEpoch, "", "");
    var graph = HistoryGraph.Trace([R("merge", "a", "b"), R("b", "root"), R("a", "root"), R("root"), R("unrelated")]);
    Test(graph[0].Edges.Length == 2 && graph[1].Lane == 1 && graph[2].Lane == 0, "fork and merge lanes");
    Test(graph[3].Incoming && !graph[4].Incoming && graph[3].Edges.Length == 0, "independent roots stay disconnected");
    Test(Tech("a.slnx", "b.csproj", "c.ts").Matches("SLN") && Tech("a.cs").Matches("cs"), "language and solution search");
    string F(string name) => Path.Combine(dir.FullName, name);
    var repo = await Repository.Init(F("中文 Repo"));
    async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
    await Git("config", "commit.gpgsign", "false");
    await Git("config", "core.autocrlf", "false");
    await Git("config", "core.hooksPath", F("nohooks"));
    await repo.SetIdentity("BeautyGit Tests", "test@example.invalid");
    var fresh = await repo.Load();
    Test(fresh.History.Length == 0 && fresh.Branch == "main", "unborn branch");
    var logEntries = new List<GitCommandEntry>();
    repo.CommandLogged += logEntries.Add;
    await repo.ReadChanges(log: false);
    Test(logEntries.Count == 0, "silent status checks stay out of the command log");
    await repo.ReadChanges();
    Test(
        logEntries is [{ Name: "status", ExitCode: 0 } logged] && logged.Root == repo.Root && logged.Duration >= TimeSpan.Zero && logged.Options.Contains("--porcelain"),
        "command log includes repository, duration and options"
    );
    try
    {
        await repo.Execute("switch", "missing-private-branch");
    }
    catch (InvalidOperationException) { }
    Test(logEntries.Count == 2 && logEntries[1] is { Name: "switch", Options: "--no-guess", ExitCode: not 0 }, "nonzero exit logged without branch names or error output");
    repo.CommandLogged -= logEntries.Add;
    void Write(string name, string text) => File.WriteAllText(Path.Combine(repo.Root, name), text);
    Write(".gitignore", "ignored.java\n");
    Write("ignored.java", "dummy");
    Write("package.json", "{\"dependencies\":{\"vue\":\"3\"},\"devDependencies\":{\"typescript\":\"6\"}}");
    Write("App.vue", "<template/>");
    Write("index.ts", "export {}");
    Write("types.d.ts", "type Test = string");
    var info = await RepoSummary.Read(repo.Root, default);
    Test(info.Branch == "main" && info.Changes == 5 && info.Technology.Icon == "vue", "untracked, Git ignores and status");
    Test(info.Technology.Languages.Count == 2 && info.Technology.Evidence.Contains("package.json · vue"), "package evidence");
    var before = await Git("status", "--porcelain");
    Write("package.json", "{\"devDependencies\":{\"react\":\"19\"}}");
    Test((await TechnologyDetector.Scan(repo)).Icon == "react", "React dependency");
    Write("package.json", "{\"dependencies\":");
    Test((await TechnologyDetector.Scan(repo)).Icon == "vue", "malformed package fallback");
    Test(await Git("status", "--porcelain") == before, "scan leaves index untouched");
    Write("sample file.txt", "base\n");
    await repo.Stage(null);
    Test((await repo.Load()).Changes.All(x => x.Staged), "stage all");
    var stagedFile = (await repo.Load()).Changes.Single(x => x.Path == "sample file.txt");
    await repo.Unstage(stagedFile);
    Test((await repo.Load()).Changes.Single(x => x.Path == stagedFile.Path).Unstaged, "unstage before first commit");
    await repo.Stage(null);
    await repo.Commit("feat: 你好");
    Test((await repo.Load()).History.Single().Subject == "feat: 你好", "commit/history");
    await repo.Execute("branch", "other");
    Write("sample file.txt", "incoming\n");
    await repo.Stage(null);
    await repo.Commit("other");
    await repo.Execute("switch", "main");
    Write("sample file.txt", "current\n");
    var change = (await repo.Load()).Changes.Single();
    Test((await repo.Diff(change, false)).Contains("+current"), "unstaged patch");
    await repo.Stage(change);
    await repo.Commit("main");
    try
    {
        await repo.Execute("merge", "other");
    }
    catch (InvalidOperationException) { }
    var conflict = (await repo.Load()).Changes.Single(c => c.Conflict);
    var merge = await MergeSession.Open(repo, conflict);
    Test(merge.Pending == 1 && merge.Result == "base\n", "three-way merge");
    merge.ChooseRest(true);
    Test(merge.Result == "current\n" && merge.Pending == 0, "accept left");
    merge.Undo();
    Test(merge.Pending == 1, "undo");
    merge.ChooseRest(false);
    await merge.Apply();
    Test((await repo.Load()).Changes.All(c => !c.Conflict) && File.ReadAllText(Path.Combine(repo.Root, conflict.Path)) == "incoming\n", "apply right and stage");

    var prefs = new Preferences();
    var projects = new Projects(prefs);
    projects.Register(repo.Root);
    projects.Set(null, "Test", 1, 0, [repo.Root]);
    projects.Set(null, "Other", 2, 2, [repo.Root]);
    prefs.Save(F("settings.json"));
    var loaded = Preferences.Load(F("settings.json"));
    Test(loaded.Projects.Count == 2 && loaded.Projects[0].Members.Count == 0 && loaded.Projects[1].Members.Single() == repo.Root, "project move and persistence");
    Test(loaded.Templates.Count == 3 && loaded.Templates.All(t => t.Expand("main", ["a.cs"], "TEST-PATCH", "中文").Contains("TEST-PATCH")), "three prompt templates");
    using var http = new HttpClient(new FakeApi());
    loaded.ApiBase = "https://api.example.invalid/v1";
    loaded.Model = "example";
    Test(await new CommitGenerator(http).Generate(loaded, "test", "placeholder", default) == "feat: 示例", "API via offline HTTP fixture");
    Test(CommitGenerator.ReadAgy("{\"event\":\"result\",\"result\":{\"response\":\"test\"}}") == "test", "agy event parsing");
}
finally
{
    // Git on Windows marks loose objects read-only.
    foreach (var f in dir.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        if (f.IsReadOnly)
            f.IsReadOnly = false;
    dir.Delete(true);
}
Console.WriteLine($"Passed {checks} checks.");

sealed class FakeApi : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
    {
        if (req.RequestUri!.AbsolutePath != "/v1/chat/completions" || req.Headers.Authorization?.Scheme != "Bearer")
            throw new InvalidOperationException();
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"feat: 示例\"}}]}") });
    }
}
