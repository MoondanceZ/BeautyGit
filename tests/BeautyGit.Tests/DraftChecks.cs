using BeautyGit.Core;

static class DraftChecks
{
    public static async Task Run(DirectoryInfo temp, Action<bool, string> check)
    {
        var folder = temp.CreateSubdirectory("drafts");
        string settings = Path.Combine(folder.FullName, "settings.json");
        string a = folder.CreateSubdirectory("甲/客户端").FullName;
        string b = folder.CreateSubdirectory("乙/客户端").FullName;
        var store = new CommitDraftStore(settings);
        var first = new CommitDraft("feat: 增加搜索 🔍", "\n说明一\n\n  说明二  \n");
        var second = new CommitDraft("", "只有正文");
        check(store.Read(a) == CommitDraft.Empty, "new repository has an empty draft");
        store.Write(a, first);
        var path = Directory.GetFiles(settings + ".drafts", "*.json").Single();
        using (var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path)))
            check(
                saved.RootElement.GetProperty("Title").GetString() == first.Title && saved.RootElement.GetProperty("Body").GetString() == first.Body,
                "draft JSON keeps the existing property names"
            );
        File.WriteAllText(path, """{"Title":"旧草稿","Body":"第一行\n第二行","Message":"旧版生成的预览"}""");
        check(store.Read(a) == new CommitDraft("旧草稿", "第一行\n第二行"), "read pre-AOT drafts without relying on the preview");
        store.Write(a, first);
        new CommitDraftStore(settings).Write(b, second);
        var reopened = new CommitDraftStore(settings);
        check(reopened.Read(a + Path.DirectorySeparatorChar) == first && reopened.Read(b) == second, "same-name repositories persist separate titles and bodies");
        check(!File.Exists(settings) && !Directory.EnumerateFiles(a).Any() && !Directory.EnumerateFiles(b).Any(), "drafts do not enter preferences or the working tree");
        check(CommitDraft.FromMessage(first.Message) == first && CommitDraft.FromMessage("a\r\n\r\nb") == new CommitDraft("a", "b"), "multiline message round trip");
        foreach (var message in new[] { "第一行\n第二行", "首行\n", "末尾空行\n\n", "\n说明", "a\nb\n\n  c\n", new string('长', 10000) })
        {
            store.Write(a, CommitDraft.FromMessage(message));
            check(reopened.Read(a).Message == message, "draft preserves single breaks, blank lines and long messages");
        }
        check(new CommitDraftStore(settings + ".other").Read(a) == CommitDraft.Empty, "separate profile cannot read a draft");
        store.Write(a, new("覆盖", "完成"));
        check(reopened.Read(a).Title == "覆盖", "replace existing draft");
        store.Write(a, CommitDraft.Empty);
        check(reopened.Read(a) == CommitDraft.Empty && reopened.Read(b) == second, "clear one draft without losing the other");
        var repo = await Repository.Init(a);
        async Task Git(params string[] args) => (await Runner.Run(a, "git", args)).Require();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.hooksPath", Path.Combine(folder.FullName, "no-hooks"));
        await repo.SetIdentity("Dev", "test@example.invalid");
        File.WriteAllText(Path.Combine(a, "旧 名.cs"), "rename\n");
        File.WriteAllText(Path.Combine(a, "两处变更.cs"), "one\n");
        await repo.Stage(null);
        await repo.Commit("base");
        await Git("mv", "旧 名.cs", " 新 名.cs");
        File.WriteAllText(Path.Combine(a, "两处变更.cs"), "two\n");
        await repo.Stage(null);
        File.AppendAllText(Path.Combine(a, "两处变更.cs"), "three\n");
        File.WriteAllText(Path.Combine(a, "new file.txt"), "new\n");
        await Git("config", "merge.tool", "sample");
        var snapshot = await repo.Load();
        var files = await repo.ReadChanges();
        check(snapshot.Changes.Length == 3 && snapshot.Changes.SequenceEqual(files), "combined status keeps rename paths, mixed status and untracked names");
        check(snapshot.Tools is { Merge: "sample", Diff: "sample" } && snapshot.Email == "test@example.invalid", "single config read includes file tools and author");
        await Git("switch", "--detach", "HEAD");
        var detached = await repo.Load();
        check(detached.Head == snapshot.Head && detached.Branch == "HEAD" && detached.Upstream == null, "detached status keeps commit and clears tracking");
    }
}
