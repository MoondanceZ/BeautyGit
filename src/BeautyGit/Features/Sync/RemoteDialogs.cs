namespace BeautyGit;

public sealed partial class MainPage
{
    void ManageRemotes() =>
        QueryRepository(async token =>
        {
            var list = await Task.WhenAll(data!.Remotes.Select(n => repo!.GetRemote(n)));
            token.ThrowIfCancellationRequested();
            Node Address(string label, string value) =>
                Box("line remoteAddress", T(label, "tiny"), Hint(value, T(value, "small grow selectable")), CopyButton(value, Strings.CopyRemoteUrl(label)));
            Node RemoteRow(RemoteConfig remote) =>
                Box(
                    "column remoteCard",
                    Box(
                        "line",
                        Icon(L.Cloud, 16, "accent"),
                        T(remote.Name, "strong grow wrap"),
                        Tool(L.Pencil, Strings.EditRemote, () => RemoteEditor(remote.Name, ShowList), "editRemote"),
                        Tool(L.Trash2, Strings.RemoveRemote, () => RemoveRemote(remote.Name, ShowList), "removeRemote")
                    ),
                    Address(Strings.Fetch, remote.Url),
                    remote.PushUrl == "" ? null : Address(Strings.TagActionsPush, remote.PushUrl),
                    remote.Multiple ? T(Strings.FirstOfMultipleURLsShown, "tiny muted wrap") : null
                );
            void ShowList() =>
                Show(
                    Strings.Remote,
                    () =>
                        list.Length == 0
                            ? Box("empty", Icon(L.Cloud, 24, "muted"), T(Strings.NoRemotesYet, "small muted"))
                            : ListBox("column scroll remoteCards", list.Select(RemoteRow)),
                    footer: () => Btn(Strings.AddRemote, () => RemoteEditor(null, ShowList), L.Plus, "flat accent addRemote"),
                    kind: DialogKind.Remote
                );
            ShowList();
        });

    void RemoteEditor(string? remote, Action? back = null) =>
        QueryRepository(async token =>
        {
            var original = remote == null ? null : await repo!.GetRemote(remote);
            token.ThrowIfCancellationRequested();
            var name = remote ?? (data!.Remotes.Contains("origin") ? "" : "origin");
            string url = original?.Url ?? "",
                push = original?.PushUrl ?? "";
            bool separate = push.Length > 0,
                fetch = original == null;
            var multiple = original?.Multiple == true;
            string? NameIssue()
            {
                var value = name.Trim();
                if (value.Length == 0)
                    return Strings.EnterARemoteName;
                if (value.StartsWith('-') || value.StartsWith('.') || value.EndsWith('.') || value.Contains("..") || value.Any(c => char.IsWhiteSpace(c) || "~^:?*[\\".Contains(c)))
                    return Strings.InvalidRemoteName;
                return value != remote && data!.Remotes.Contains(value) ? Strings.RemoteNameAlreadyInUse : null;
            }
            string? AddressIssue(string address, string? previous) =>
                string.IsNullOrWhiteSpace(address) ? Strings.RemoteDialogsEnterARepositoryURL
                : address.Trim() == previous ? null
                : Repository.RemoteAddressIssue(address.Trim());
            bool Valid() => NameIssue() == null && AddressIssue(url, original?.Url) == null && (!separate || AddressIssue(push, original?.PushUrl) == null);
            var touched = new HashSet<string>();
            Node Entry(string label, string placeholder, string value, Action<string> change, string key, string? issue)
            {
                var field = Txt(
                    placeholder,
                    value,
                    v =>
                        Update(() =>
                        {
                            touched.Add(key);
                            change(v);
                        }),
                    key,
                    submit: true
                );
                return Box("column remoteEntry", Field(label, field), touched.Contains(key) && issue != null ? T(issue, "tiny error wrap") : null);
            }
            Node Content() =>
                Box(
                    "form opForm",
                    Entry(Strings.RemoteName, Strings.EGOrigin, name, v => name = v, "remoteName", NameIssue()),
                    multiple
                        ? T(Strings.MultipleURLsConfiguredOnlyRenamingIsAvailable, "small wrap muted")
                        : Entry(Strings.FetchURL, Strings.RemoteDialogsHTTPSSSHOrLocalPath, url, v => url = v, "remoteUrl", AddressIssue(url, original?.Url)),
                    multiple
                        ? null
                        : Box(
                            "column pushAddressGroup",
                            Option("separatePush", Strings.UseASeparatePushURL, separate, () => Update(() => separate = !separate)),
                            Box(
                                "column pushAddress",
                                separate
                                    ? Entry(Strings.PushURL, Strings.EnterPushURL, push, v => push = v, "remotePushUrl", AddressIssue(push, original?.PushUrl))
                                    : Field(Strings.PushURL, Box("line sharedAddress", Icon(L.Link, 14, "muted"), T(Strings.SameAsFetchURL, "small muted")))
                            )
                        ),
                    Option("fetchAfterEdit", Strings.FetchBranchesAfterSaving, fetch, () => Update(() => fetch = !fetch)),
                    T(Strings.UsesLocalGitAuthenticationSavedCredentialsIn, "tiny wrap muted")
                );
            Show(
                original == null ? Strings.AddRemote : Strings.EditRemote,
                Content,
                original == null ? Strings.Add : Strings.Save,
                async () =>
                {
                    if (separate && string.IsNullOrWhiteSpace(push))
                        throw new InvalidOperationException(Strings.EnterAPushURL);
                    var source = repo!;
                    var prune = prefs.Sync.Prune;
                    onDismiss = null;
                    await ChangeRepository(
                        title,
                        async () =>
                        {
                            await source.SaveRemote(original, name, url, separate ? push : "", lifetime.Token);
                            if (fetch)
                            {
                                try
                                {
                                    await source.FetchRemote(name.Trim(), lifetime.Token, prune);
                                }
                                catch (Exception ex)
                                {
                                    throw new InvalidOperationException(Strings.RemoteSavedFetchIncomplete + ex.Message, ex);
                                }
                            }
                        },
                        ct =>
                        {
                            showRemotes = true;
                            FilterRefs("");
                            return Task.CompletedTask;
                        }
                    );
                },
                Valid,
                returnTo: back,
                kind: DialogKind.Operation
            );
        });

    void RemoveRemote(string name, Action? back = null) =>
        QueryRepository(async token =>
        {
            var config = await repo!.GetRemote(name);
            token.ThrowIfCancellationRequested();
            var count = data!.RemoteTrees.First(t => t.Name == name).Branches.Count;
            Show(
                Strings.RemoveRemote,
                () =>
                    Box(
                        "form opForm",
                        Box("column planRefs", FlowRef(Strings.Remote, name, remote: true), T(config.Url, "small wrap muted addressLine")),
                        T(Strings.RemoveTheRemoteConfigurationAndTrackingRefs(count), "wrap small")
                    ),
                Strings.RemoveRemote,
                async () =>
                {
                    await WithRefresh(() => repo.RemoveRemote(config, lifetime.Token));
                    onDismiss = null;
                },
                returnTo: back,
                destructive: true
            );
        });
}
