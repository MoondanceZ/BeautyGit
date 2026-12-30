namespace BeautyGit;

public sealed partial class MainPage
{
    void ManageRemotes() => Run("读取远程仓库", async () =>
        {
            var list = await Task.WhenAll(data!.Remotes.Select(n => repo!.GetRemote(n)));
            Node RemoteRow(RemoteConfig remote) =>
                Box(
                    "column remoteCard",
                    Box(
                        "line",
                        Icon(L.Cloud, 16, "accent"),
                        T(remote.Name, "strong grow wrap"),
                        Tool(L.Pencil, "编辑远程仓库", () => RemoteEditor(remote.Name), "editRemote"),
                        Tool(L.Trash2, "移除远程仓库", () => RemoveRemote(remote.Name), "removeRemote")
                    ),
                    Box("line", T("获取", "tiny muted"), T(remote.Url, "small wrap grow"), CopyButton(remote.Url, "复制获取地址")),
                    remote.PushUrl == "" ? null : Box("line", T("推送", "tiny muted"), T(remote.PushUrl, "small wrap grow"), CopyButton(remote.PushUrl, "复制推送地址")),
                    remote.Multiple ? T("已配置多个地址，当前列出首个地址。", "tiny muted wrap") : null
                );
            Show("远程仓库", () =>
                Box(
                    "form opForm",
                    list.Length == 0 ? T("尚未添加远程仓库。", "muted small") : ListBox("column scroll remoteCards", list.Select(RemoteRow)),
                    Btn("添加远程仓库", () => RemoteEditor(null), L.Plus, "outline addRemote")
                )
            );
        });

    void RemoteEditor(string? remote) => Run("读取远程配置", async () =>
        {
            var original = remote == null ? null : await repo!.GetRemote(remote);
            string name = remote ?? (data!.Remotes.Contains("origin") ? "" : "origin");
            string url = original?.Url ?? "",
                push = original?.PushUrl ?? "";
            bool separate = push.Length > 0,
                fetch = original == null;
            Node Content() =>
                Box(
                    "form opForm",
                    Field("远程名称", Txt("例如 origin", name, v => name = v, "remoteName")),
                    Field("获取地址", Txt("HTTPS、SSH 或本地仓库路径", url, v => url = v, "remoteUrl")),
                    Option("separatePush", "使用独立的推送地址", separate, () => Update(() => separate = !separate)),
                    separate ? Field("推送地址", Txt("输入推送地址", push, v => push = v, "remotePushUrl")) : null,
                    original?.Multiple == true ? T("已配置多个地址，此处仅支持重命名。", "small wrap muted") : null,
                    Option("fetchAfterEdit", "保存后获取远程分支", fetch, () => Update(() => fetch = !fetch)),
                    T("认证沿用本机 Git 配置。地址中已保存的凭据不会显示。", "tiny wrap muted")
                );
            Show(original == null ? "添加远程仓库" : "编辑远程仓库", Content, original == null ? "添加" : "保存", async () =>
            {
                if (separate && string.IsNullOrWhiteSpace(push))
                    throw new InvalidOperationException("请填写推送地址。");
                try
                {
                    await repo!.SaveRemote(original, name, url, separate ? push : "", lifetime.Token);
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
            });
        });

    void RemoveRemote(string name) => Run("检查远程配置", async () =>
        {
            var config = await repo!.GetRemote(name);
            int count = data!.RemoteTrees.First(t => t.Name == name).Branches.Count;
            Show(
                "移除远程仓库",
                () =>
                    Box(
                        "form opForm",
                        Box("column planRefs", FlowRef("远程仓库", name, remote: true), T(config.Url, "small wrap muted addressLine")),
                        T($"将移除此仓库的远程配置和 {count} 条远程跟踪记录。服务器上的仓库和本地分支都会保留。", "wrap small")
                    ),
                "移除远程仓库",
                () => WithRefresh(() => repo.RemoveRemote(config, lifetime.Token))
            );
        });
}
