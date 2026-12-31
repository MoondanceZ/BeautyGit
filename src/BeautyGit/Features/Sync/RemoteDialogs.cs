namespace BeautyGit;

public sealed partial class MainPage
{
    void ManageRemotes() => Run("读取远程仓库", async () =>
        {
            var list = await Task.WhenAll(data!.Remotes.Select(n => repo!.GetRemote(n)));
            Node Address(string label, string value) =>
                Box("line remoteAddress", T(label, "tiny"), Hint(value, T(value, "small grow selectable")), CopyButton(value, "复制" + label + "地址"));
            Node RemoteRow(RemoteConfig remote) =>
                Box(
                    "column remoteCard",
                    Box(
                        "line",
                        Icon(L.Cloud, 16, "accent"),
                        T(remote.Name, "strong grow wrap"),
                        Tool(L.Pencil, "编辑远程仓库", () => RemoteEditor(remote.Name, ShowList), "editRemote"),
                        Tool(L.Trash2, "移除远程仓库", () => RemoveRemote(remote.Name, ShowList), "removeRemote")
                    ),
                    Address("获取", remote.Url),
                    remote.PushUrl == "" ? null : Address("推送", remote.PushUrl),
                    remote.Multiple ? T("已配置多个地址，当前列出首个地址。", "tiny muted wrap") : null
                );
            void ShowList() =>
                Show(
                    "远程仓库",
                    () =>
                        list.Length == 0
                            ? Box("empty", Icon(L.Cloud, 24, "muted"), T("尚未添加远程仓库", "small muted"))
                            : ListBox("column scroll remoteCards", list.Select(RemoteRow)),
                    footer: () => Btn("添加远程仓库", () => RemoteEditor(null, ShowList), L.Plus, "flat accent addRemote")
                );
            ShowList();
        });

    void RemoteEditor(string? remote, Action? back = null) => Run("读取远程配置", async () =>
        {
            var original = remote == null ? null : await repo!.GetRemote(remote);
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
                    return "请填写远程名称。";
                if (value.StartsWith('-') || value.StartsWith('.') || value.EndsWith('.') || value.Contains("..") || value.Any(c => char.IsWhiteSpace(c) || "~^:?*[\\".Contains(c)))
                    return "远程名称无效。";
                return value != remote && data!.Remotes.Contains(value) ? "远程仓库名称已存在。" : null;
            }
            string? AddressIssue(string address, string? previous) =>
                string.IsNullOrWhiteSpace(address) ? "请填写仓库地址。"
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
                    Entry("远程名称", "例如 origin", name, v => name = v, "remoteName", NameIssue()),
                    multiple
                        ? T("已配置多个地址，此处仅支持重命名。", "small wrap muted")
                        : Entry("获取地址", "HTTPS、SSH 或本地仓库路径", url, v => url = v, "remoteUrl", AddressIssue(url, original?.Url)),
                    multiple
                        ? null
                        : Box(
                            "column pushAddressGroup",
                            Option("separatePush", "使用独立的推送地址", separate, () => Update(() => separate = !separate)),
                            Box(
                                "column pushAddress",
                                separate
                                    ? Entry("推送地址", "输入推送地址", push, v => push = v, "remotePushUrl", AddressIssue(push, original?.PushUrl))
                                    : Field("推送地址", Box("line sharedAddress", Icon(L.Link, 14, "muted"), T("与获取地址相同", "small muted")))
                            )
                        ),
                    Option("fetchAfterEdit", "保存后获取远程分支", fetch, () => Update(() => fetch = !fetch)),
                    T("认证沿用本机 Git 配置。地址中已保存的凭据不会显示。", "tiny wrap muted")
                );
            Show(
                original == null ? "添加远程仓库" : "编辑远程仓库",
                Content,
                original == null ? "添加" : "保存",
                async () =>
                {
                    if (separate && string.IsNullOrWhiteSpace(push))
                        throw new InvalidOperationException("请填写推送地址。");
                    try
                    {
                        await repo!.SaveRemote(original, name, url, separate ? push : "", lifetime.Token);
                        onDismiss = null;
                        Dismiss();
                        showRemotes = true;
                        FilterRefs("");
                        if (fetch)
                            FetchJob(repo.Root, name.Trim());
                    }
                    finally
                    {
                        await Refresh();
                    }
                },
                Valid,
                returnTo: back
            );
        });

    void RemoveRemote(string name, Action? back = null) => Run("检查远程配置", async () =>
        {
            var config = await repo!.GetRemote(name);
            var count = data!.RemoteTrees.First(t => t.Name == name).Branches.Count;
            Show(
                "移除远程仓库",
                () =>
                    Box(
                        "form opForm",
                        Box("column planRefs", FlowRef("远程仓库", name, remote: true), T(config.Url, "small wrap muted addressLine")),
                        T($"将移除此仓库的远程配置和 {count} 条远程跟踪记录。服务器上的仓库和本地分支都会保留。", "wrap small")
                    ),
                "移除远程仓库",
                async () =>
                {
                    await WithRefresh(() => repo.RemoveRemote(config, lifetime.Token));
                    onDismiss = null;
                },
                returnTo: back
            );
        });
}
