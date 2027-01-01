namespace BeautyGit;

public sealed partial class MainPage
{
    readonly Dictionary<string, Repository.DiscardUndo> discardBackups = new(Projects.Paths);

    void OfferUndo()
    {
        var path = repo!.Root;
        if (!discardBackups.TryGetValue(path, out var backup))
            return;
        Show(
            Strings.UndoLastDiscard,
            () => Box("form", T(Strings.RestoreFileContentsAndDeletionsToTheir, "small wrap"), WorkNames([.. backup.Files])),
            Strings.RestoreChanges,
            async () =>
            {
                if (!IsActiveTab(path))
                    throw new InvalidOperationException(Strings.ReturnToTheOriginalRepositoryToRestore);
                await ChangeRepository(
                    Strings.RestoreChanges,
                    async () =>
                    {
                        await backup.Restore(lifetime.Token);
                        discardBackups.Remove(path);
                    },
                    filesOnly: true,
                    success: Strings.LastDiscardUndone
                );
            }
        );
    }

    void PriorDrafts() =>
        QueryRepository(async token =>
        {
            var messages = await repo!.PriorMessages(token);
            token.ThrowIfCancellationRequested();
            var filter = "";
            string? chosen = null;
            void Pick(string message) => Update(() => chosen = message);
            Node List()
            {
                var matches = messages.Where(x => Match(x, filter)).ToArray();
                return Box(
                    "form",
                    Search(
                        Strings.FilterRecentMessages,
                        filter,
                        x =>
                            Update(() =>
                            {
                                filter = x;
                                chosen = null;
                            }),
                        "priorSearch"
                    ),
                    ListBox(
                        "column scroll priorList",
                        matches.Select(m =>
                            Hit("line priorItem" + (m == chosen ? " on" : ""), () => Pick(m), Icon(m == chosen ? L.CircleCheck : L.Clock, 15), T(m.Split('\n')[0], "small grow"))
                        )
                    ),
                    matches.Length == 0 ? T(Strings.NoMatchingMessages, "muted small") : null,
                    chosen == null ? null : Box("scroll priorText", T(chosen, "small wrap"))
                );
            }
            Show(
                Strings.RecentMessages,
                List,
                string.IsNullOrWhiteSpace(commit) ? Strings.UseAsDraft : Strings.ReplaceDraft,
                () =>
                {
                    commit = chosen!;
                    return Task.CompletedTask;
                },
                () => chosen != null
            );
        });

    void ShowReflog() =>
        QueryRepository(async token =>
        {
            var source = repo!;
            List<RefLogEntry> records = [];
            var more = true;
            var reading = false;
            var filter = "";
            async Task Load()
            {
                var page = await source.Reflog(records.Count, token);
                records.AddRange(page);
                more = page.Length == 150;
                Invalidate();
            }
            await Load();
            token.ThrowIfCancellationRequested();
            void Recover(RefLogEntry item)
            {
                var branch = "recover/" + item.Id[..8];
                Show(
                    Strings.RestoreBranchFromReflog,
                    () =>
                        Box(
                            "form",
                            T(item.Action, "strong wrap selectable"),
                            T(item.Id, "small mono wrap muted selectable"),
                            Field(Strings.NewBranchName, Txt(Strings.LocalHistoryBranchName, branch, x => branch = x, "recoverBranch", submit: true)),
                            T(Strings.CreateTheBranchWithoutChangingTheCurrent, "muted small")
                        ),
                    Strings.CreateBranch,
                    async () =>
                    {
                        onDismiss = null;
                        await ChangeRepository(Strings.RestoreBranch, () => source.RecoverBranch(item.Id, branch, lifetime.Token), success: Strings.Created + branch.Trim());
                    },
                    () => !string.IsNullOrWhiteSpace(branch),
                    returnTo: List
                );
            }
            async void LoadMore()
            {
                if (reading || !more || dialog != Content)
                    return;
                reading = true;
                Invalidate();
                try
                {
                    var page = await source.Reflog(records.Count, lifetime.Token);
                    if (dialog != Content)
                        return;
                    records.AddRange(page);
                    more = page.Length == 150;
                }
                catch (Exception ex)
                {
                    if (dialog == Content)
                    {
                        more = false;
                        error = ex.Message;
                    }
                }
                finally
                {
                    reading = false;
                    if (IsMounted && dialog == Content)
                        Invalidate();
                }
            }
            Node Content()
            {
                var rows = records.Where(x => Match(x.Action, filter) || Match(x.Author, filter) || Match(x.Ref, filter) || Match(x.Id, filter)).ToArray();
                var body = Box("column scroll refLogRows");
                body.Key = filter;
                foreach (var row in rows)
                {
                    var split = row.Ref.LastIndexOf("@{", StringComparison.Ordinal);
                    var reference = split > 0 ? row.Ref[..split] : row.Ref;
                    var name = new RefLabel(reference, false).Name;
                    var when = split > 0 && DateTimeOffset.TryParse(row.Ref[(split + 2)..].TrimEnd('}'), out var date) ? date.ToString("yyyy-MM-dd HH:mm:ss") : "";
                    var action = row.Action.Length == 0 ? Strings.UpdateRef : row.Action;
                    body.Children.Add(
                        Box(
                            "line refLogRow",
                            Box(
                                "column grow",
                                Hint(action, T(action, "small medium")),
                                Box(
                                    "line refLogMeta",
                                    Hint(row.Id, T(row.Id[..10], "accent tiny mono")),
                                    CopyButton(row.Id, Strings.CopyCommitHash),
                                    Icon(reference.StartsWith("refs/remotes/") ? L.Cloud : Graphic("branch"), 13, "muted"),
                                    Hint(row.Ref, T(when.Length == 0 ? row.Ref : name, "tiny refLogName")),
                                    Hint(row.Author, T(row.Author, "tiny refLogAuthor")),
                                    when.Length == 0 ? null : T(when, "tiny")
                                )
                            ),
                            Btn(Strings.RestoreBranch, () => Recover(row), Graphic("branch"), "flat accent recoverRef")
                        )
                    );
                }
                if (rows.Length == 0)
                    body.Children.Add(Box("empty grow", Icon(L.Search, 22, "muted"), T(filter.Length == 0 ? Strings.NoReflogEntries : Strings.NoMatchingEntries, "small muted")));
                else if (reading)
                    body.Children.Add(Box("line refLogMore", Icon(L.LoaderCircle, 14, "muted"), T(Strings.LoadingEarlierEntries, "tiny muted")));
                if (more && !reading)
                    GrowAtEnd(body, LoadMore);
                return Box("form", Box("line", Search(Strings.SearchActionsBranchesAuthorsOrHashes, filter, v => Update(() => filter = v), "reflogSearch")), body);
            }
            void List() => Show(Strings.Reflog, Content, kind: DialogKind.Reflog);
            List();
        });
}
