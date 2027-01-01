namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(120) };
    readonly CommitGenerator generator = new(Client);
    string apiKey = "";
    CancellationTokenSource? aiRequest;
    Transfer? ActiveGeneration => !home && repo != null && RunningTransfer(repo.Root) is { Generating: true } active ? active : null;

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
            throw new TimeoutException(Strings.AIRequestTimedOutTryAgainLater);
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
            Update(() => error = Strings.StageTheFilesToCommitFirst);
            return;
        }
        var source = repo;
        var initial = data;
        var config = prefs.SettingsDraft();
        var key = apiKey;
        var template = config.Templates[config.Template];
        if (AwaitingReferences())
            return;
        StartGeneration(source, async (job, ct) =>
        {
            await source.CheckCommitSnapshot(initial, ct);
            var plan = await Prepare(files, ct);
            var flagged = plan.SuspectFiles();
            if (flagged.Length == 0)
            {
                await Send(job, plan, ct);
                return;
            }
            var clean = plan.Files.Where(f => !flagged.Contains(f)).ToArray();
            job.Warning = true;
            job.Status = Strings.ReviewFilesForAI;
            job.Review = Review;

            void Review()
            {
                var include = false;
                Show(
                    Strings.ReviewAIInput,
                    () =>
                        Box(
                            "form",
                            T(Strings.TheseFilesMayContainKeysCredentialsOr, "small wrap"),
                            WorkNames(flagged),
                            Option("includeSensitive", Strings.IReviewedTheseFilesAndWantTo, include, () => Update(() => include = !include), true),
                            T(Strings.StagedDiffsToSend((include ? plan.Files : clean).Length), "small muted")
                        ),
                    Strings.Continue,
                    () =>
                    {
                        if (!IsActiveTab(source.Root) || !include && clean.Length == 0)
                            return Task.CompletedTask;
                        StartGeneration(source, async (next, token) =>
                        {
                            var selected = include ? plan : await Prepare(clean, token);
                            if (!include && selected.SuspectFiles().Length > 0)
                                throw new InvalidOperationException(Strings.SensitiveDataStillDetectedSelectFilesIndividually);
                            await Send(next, selected, token);
                        });
                        return Task.CompletedTask;
                    },
                    () => include || clean.Length > 0
                );
            }
        });

        Task<CommitPatchPlan> Prepare(Change[] selected, CancellationToken token) =>
            source.PrepareCommitPatch(selected, template.DiffBudget(initial.Branch, selected.Select(c => c.Path), config.Language), token);

        async Task Send(Transfer job, CommitPatchPlan plan, CancellationToken token)
        {
            await source.CheckCommitSnapshot(initial, token);
            var prompt = template.Expand(initial.Branch, plan.Files.Select(c => c.Path), plan.CompactDiff, config.Language);
            var result = await generator.Generate(config, prompt, key, token);
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(result))
                throw new InvalidOperationException(Strings.NoUsableCommitMessageGenerated);
            await source.CheckCommitSnapshot(initial, token);
            token.ThrowIfCancellationRequested();
            SaveGeneratedDraft(job, result, plan.ToastNote());
        }
    }

    void StartGeneration(Repository source, Func<Transfer, CancellationToken, Task> generate)
    {
        var job = BeginTransfer(source.Root, Strings.Generate);
        if (job == null)
            return;
        job.Generating = true;
        job.Status = Strings.GeneratingCommitMessage;
        job.Completion = Execute();
        async Task Execute()
        {
            try
            {
                using var trace = job.Trace = TraceTask();
                await generate(job, job.Stop.Token);
            }
            catch (OperationCanceledException)
            {
                job.Cancelled = job.Stop.IsCancellationRequested;
                job.Failed = true;
                job.Status = job.Cancelled ? Strings.Canceled : Strings.AIRequestTimedOutTryAgainLater;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                job.Failed = true;
                job.Status = ex.Message;
            }
            FinishTransfer(job, refreshed: true);
        }
    }

    void SaveGeneratedDraft(Transfer job, string generated, (string Summary, string? Details) note)
    {
        if (job.DraftEdited)
        {
            job.Warning = true;
            job.Status = Strings.DraftChangedYourEditsWereKept;
            return;
        }
        if (Projects.Paths.Equals(repo?.Root, job.Path))
            commit = generated;
        else
        {
            pendingDrafts[job.Path] = generated;
            draftStore.Write(job.Path, CommitDraft.FromMessage(generated));
            pendingDrafts.Remove(job.Path);
        }
        (job.Status, job.Details) = note;
    }

#if DEBUG
    Task OfferDraft(Snapshot initial, string generated, CancellationToken ct)
    {
        var source = repo!;
        StartGeneration(source, async (job, token) =>
        {
            await source.CheckCommitSnapshot(initial, token);
            ct.ThrowIfCancellationRequested();
            SaveGeneratedDraft(job, generated, (Strings.CommitDraftReady, null));
        });
        return RunningTransfer(source.Root)?.Completion ?? Task.CompletedTask;
    }
#endif
}
