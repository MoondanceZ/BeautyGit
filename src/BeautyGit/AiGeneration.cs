namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(120) };
    readonly CommitGenerator generator = new(Client);
    string apiKey = "";
    CancellationTokenSource? aiRequest;

    void RunAi(string message, Func<CancellationToken, Task> action) => Run(message, () => InvokeAi(action));

    async Task InvokeAi(Func<CancellationToken, Task> action)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        aiRequest = request;
        Invalidate();
        try
        {
            await action(request.Token);
        }
        catch (OperationCanceledException) when (!request.IsCancellationRequested)
        {
            throw new TimeoutException("AI 服务请求超时，请稍后重试。");
        }
        finally
        {
            aiRequest = null;
        }
    }

    void GenerateMessage(Change[]? selectedFiles = null)
    {
        if (repo == null || data == null || busy != "")
            return;
        try
        {
            CommitGenerator.Validate(prefs);
        }
        catch (ArgumentException ex)
        {
            PreferencesPage(2);
            Update(() => error = ex.Message);
            return;
        }
        var files = selectedFiles ?? data.Changes.Where(c => c.Staged).ToArray();
        if (files.Length == 0)
        {
            Update(() => error = "请先暂存需要提交的文件。");
            return;
        }
        var initial = data;
        var template = prefs.Templates[prefs.Template];
        var budget = template.DiffBudget(initial.Branch, files.Select(c => c.Path), prefs.Language);
        RunAi("正在生成提交说明", async ct =>
        {
            await repo.CheckCommitSnapshot(initial, ct);
            var plan = await repo.PrepareCommitPatch(files, budget, ct);
            var flagged = plan.SuspectFiles();
            if (flagged.Length == 0)
            {
                await SendDraft(initial, template, plan, ct);
                return;
            }
            var include = false;
            var clean = plan.Files.Where(f => !flagged.Contains(f)).ToArray();
            Show(
                "检查 AI 提交内容",
                () =>
                    Box(
                        "form",
                        T("以下文件可能包含密钥、凭据或密码，默认排除其路径和差异。", "small wrap"),
                        WorkNames(flagged),
                        Option("includeSensitive", "我已核对，仍将这些文件发给所选服务", include, () => Update(() => include = !include), true),
                        T($"将发送 {(include ? plan.Files : clean).Length} 个文件的暂存差异", "small muted")
                    ),
                "继续生成",
                async () =>
                {
                    var send = include ? plan.Files : clean;
                    if (send.Length == 0)
                        return;
                    Dismiss();
                    await InvokeAi(async requestToken =>
                    {
                        if (include)
                        {
                            await SendDraft(initial, template, plan, requestToken);
                            return;
                        }
                        var cleanBudget = template.DiffBudget(initial.Branch, send.Select(c => c.Path), prefs.Language);
                        var cleanPlan = await repo.PrepareCommitPatch(send, cleanBudget, requestToken);
                        if (cleanPlan.SuspectFiles().Length > 0)
                            throw new InvalidOperationException("仍含敏感内容，请单独选择文件。");
                        await SendDraft(initial, template, cleanPlan, requestToken);
                    });
                },
                () => include || clean.Length > 0
            );
        });
    }

    async Task SendDraft(Snapshot initial, CommitTemplate template, CommitPatchPlan plan, CancellationToken ct)
    {
        await repo!.CheckCommitSnapshot(initial, ct);
        var prompt = template.Expand(initial.Branch, plan.Files.Select(c => c.Path), plan.CompactDiff, prefs.Language);
        var result = await generator.Generate(prefs, prompt, apiKey, ct);
        ct.ThrowIfCancellationRequested();
        await OfferDraft(initial, result, plan.ToastNote(), ct);
    }

    Task OfferDraft(Snapshot initial, string generated, CancellationToken ct) => OfferDraft(initial, generated, ("已生成提交草稿", null), ct);

    async Task OfferDraft(Snapshot initial, string generated, (string Summary, string? Details) note, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(generated))
            throw new InvalidOperationException("没有生成可用的提交说明。");
        await repo!.CheckCommitSnapshot(initial, ct);
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(commit))
        {
            commit = generated;
            Notify(ToastKind.Success, note.Summary, note.Details);
            return;
        }
        var original = commit;
        Show(
            "预览 AI 提交说明",
            () =>
                Box(
                    "form",
                    note.Details != null ? T(note.Details, "tiny muted wrap selectable") : null,
                    T("当前草稿", "strong small"),
                    T(original, "wrap muted small selectable"),
                    T("AI 生成", "strong small accent"),
                    T(generated, "wrap small selectable")
                ),
            "替换草稿",
            async () =>
            {
                try
                {
                    await repo.CheckCommitSnapshot(initial, lifetime.Token);
                }
                catch (InvalidOperationException)
                {
                    Dismiss();
                    checkWorkspace = true;
                    throw;
                }
                if (commit != original)
                    throw new InvalidOperationException("当前草稿已经修改，已保留新内容。");
                commit = generated;
            }
        );
    }
}
