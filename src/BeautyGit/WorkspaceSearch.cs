using System.Text.RegularExpressions;
using Input = AwAUI.UI.Input;

namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class ContentSearch
    {
        public readonly Ref<Element> Find = new(),
            Replace = new();
        public string Query = "",
            Replacement = "";
        public bool Replacing,
            MatchCase,
            WholeWord,
            UseRegex,
            PreserveCase;
        public readonly HashSet<string> Collapsed = [];
        public int Limit = 100;
        public CancellationTokenSource? Read;
        public EditorSearch? Pattern;
        public WorkspaceResults? Results;
        public string? Error;
        public WorkspaceHit? Selected;
    }

    bool WorkspaceSearchKey(KeyEvent key)
    {
        if (dialog != null || merge != null || InPreferences || home || repo == null || data == null || tabRead != null)
            return false;
        if (key.Modifiers == (KeyModifiers.Control | KeyModifiers.Shift) && key.PhysicalKey is PhysicalKey.KeyF or PhysicalKey.KeyH)
            OpenWorkspaceSearch(key.PhysicalKey == PhysicalKey.KeyH);
        else if (ExplorerVisible && explorers[repo.Root] is { Content: { } search } tree)
        {
            var input = search.Find.Current?.IsFocused == true || search.Replace.Current?.IsFocused == true;
            if (key.Key == "Escape" && (input || editor?.Finding != true) && (input || search.Query.Length != 0 || tree.Details || search.Replacing))
                CloseWorkspaceSearch(tree);
            else if (input && search.Replacing && key.Modifiers == KeyModifiers.Alt && key.PhysicalKey == PhysicalKey.KeyP)
                Update(() => search.PreserveCase = !search.PreserveCase);
            else if (input && key.Modifiers == KeyModifiers.Alt && key.PhysicalKey is PhysicalKey.KeyC or PhysicalKey.KeyW or PhysicalKey.KeyR)
                ToggleWorkspaceOption(tree, search, key.PhysicalKey);
            else if (input && key.Key == "Enter" && search.Replacing && key.Modifiers == (KeyModifiers.Control | KeyModifiers.Alt))
                ReplaceWorkspace(tree, search);
            else if (input && key.Key == "Enter" && key.Modifiers == KeyModifiers.None && search.Results?.Files.FirstOrDefault() is { } first)
                GoToHit(tree, search, first, first.Hits[0]);
            else
                return false;
        }
        else
            return false;
        key.PreventDefault();
        key.StopPropagation();
        return true;
    }

    void OpenWorkspaceSearch(bool replace)
    {
        var tree = ShowExplorer();
        var search = tree.Content ??= new();
        search.Replacing = replace;
        if (editor is { Finding: true } file)
        {
            file.Finding = file.Replacing = false;
            RefreshSearch(file);
        }
        // Changing the replace row should not restart the search or lose the current result.
        if (search.Read == null && search.Query.Length != 0 && search.Results == null)
            ScanWorkspace(tree, search);
        Root!.RequestAfterLayout(() =>
        {
            var field = replace && search.Query.Length != 0 ? search.Replace : search.Find;
            if (field.Current is InputElement input)
            {
                input.Focus(new FocusOptions { PreventScroll = true });
                input.SelectAll();
            }
        });
    }

    void CloseWorkspaceSearch(ExplorerState tree)
    {
        if (editor is { Finding: false } active)
            active.Marks?.Clear();
        tree.Content?.Read?.Cancel();
        tree.Content = new();
        tree.Details = false;
        if (!tree.Scope.Empty)
            FilterExplorer(tree, tree.Content, "", "");
        editor?.View?.FocusEditor();
        Invalidate();
    }

    void ToggleWorkspaceOption(ExplorerState tree, ContentSearch search, PhysicalKey key)
    {
        switch (key)
        {
            case PhysicalKey.KeyC:
                search.MatchCase = !search.MatchCase;
                break;
            case PhysicalKey.KeyW:
                search.WholeWord = !search.WholeWord;
                break;
            case PhysicalKey.KeyR:
                search.UseRegex = !search.UseRegex;
                break;
        }
        ScanWorkspace(tree, search);
    }

    async void ScanWorkspace(ExplorerState tree, ContentSearch search)
    {
        if (editor is { Finding: false } active)
            active.Marks?.Clear();
        search.Read?.Cancel();
        search.Error = null;
        search.Pattern = null;
        search.Results = null;
        search.Selected = null;
        search.Limit = 100;
        search.Collapsed.Clear();
        if (search.Query.Length == 0)
        {
            search.Read = null;
            Invalidate();
            return;
        }
        var source = repo!;
        using var read = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        search.Read = read;
        Invalidate();
        try
        {
            await Task.Delay(250, read.Token);
            var pattern = new EditorSearch(search.Query, search.MatchCase, search.WholeWord, search.UseRegex);
            var draft = editor is { Dirty: true } ? editor : null;
            var path = draft?.Path;
            var text = draft?.Text;
            var ignored = tree.IncludeIgnored;
            var scope = tree.Scope;
            var result = await Task.Run(() => source.SearchWorkspace(pattern, ignored, path, text, read.Token, scope), read.Token);
            if (!read.IsCancellationRequested)
            {
                search.Results = result;
                search.Pattern = pattern;
            }
        }
        catch (Exception ex)
        {
            if (!read.IsCancellationRequested)
                search.Error = ex switch
                {
                    RegexMatchTimeoutException => "搜索超时，请简化表达式",
                    RegexParseException => "正则表达式无效",
                    _ => ex.Message,
                };
        }
        finally
        {
            if (search.Read == read)
            {
                search.Read = null;
                if (IsMounted && tree.Content == search)
                    Invalidate();
            }
        }
    }

    void GoToHit(ExplorerState tree, ContentSearch search, WorkspaceFile file, WorkspaceHit hit)
    {
        if (editor?.Path != file.Path && LeaveDocument(() => GoToHit(tree, search, file, hit)))
            return;
        OpenDocument(file.Path);
        var active = editor;
        if (active?.Path != file.Path || active.Buffer is not { } buffer)
            return;
        if (!file.Matches(active.Text))
        {
            Notify(ToastKind.Warning, "内容已变化，正在重新搜索");
            ScanWorkspace(tree, search);
            return;
        }
        if (active.Finding)
        {
            active.Finding = active.Replacing = false;
            active.ClearSearch();
        }
        search.Selected = hit;
        var version = buffer.Version;
        Invalidate();
        Root!.RequestAfterLayout(() =>
        {
            if (editor != active || active.View is not { IsMounted: true } view || active.Finding || tree.Content != search || search.Selected != hit || buffer.Version != version)
                return;
            active.Marks ??= new();
            active.Marks.PaintWorkspace(view, buffer, file, hit);
            var start = buffer.GetPositionAt(hit.Offset);
            view.SetSelection(new(start, buffer.GetPositionAt(hit.Offset + hit.Length)), "find");
            view.RevealPositionInCenterIfOutsideViewport(start);
            view.FocusEditor();
        });
    }

    void ReplaceWorkspace(ExplorerState tree, ContentSearch search, WorkspaceFile? one = null, WorkspaceHit? hit = null)
    {
        if (search.Results is not { } results || search.Pattern is not { } pattern || results.Count == 0 || one == null && results.Truncated)
            return;
        var source = repo!;
        var replacement = search.Replacement;
        var preserveCase = search.PreserveCase;
        var files = one != null ? [one] : results.Files;
        var count = hit == null ? results.Count : 1;
        var opened = editor;
        if (opened is { Dirty: true } && files.Any(f => Projects.Paths.Equals(f.Path, opened.Path)))
        {
            Notify(ToastKind.Warning, "请先保存或放弃当前文件的修改，再重新搜索");
            return;
        }
        Show(
            "替换文件内容",
            () =>
                Box(
                    "column form",
                    T(hit == null ? $"将修改 {files.Count} 个文件中的 {count} 处匹配" : $"{one!.Path} · 第 {hit.Line} 行", "medium wrap"),
                    T($"查找  {search.Query}", "small wrap"),
                    T(replacement.Length == 0 ? "删除匹配内容" : $"替换为  {replacement}", "small wrap"),
                    T("直接写入工作目录，不自动暂存。搜索后发生变化的文件会跳过。", "small muted wrap")
                ),
            hit == null ? "全部替换" : "替换",
            async () =>
            {
                var changed = 0;
                List<string> skipped = [];
                var reload = false;
                await Task.Run(() =>
                {
                    foreach (var file in files)
                    {
                        try
                        {
                            if (!source.ReplaceWorkspaceFile(file, pattern, replacement, hit, preserveCase))
                                continue;
                            changed++;
                            if (Projects.Paths.Equals(file.Path, opened?.Path))
                                reload = true;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or RegexMatchTimeoutException)
                        {
                            skipped.Add(file.Path);
                        }
                    }
                });
                if (reload && opened != null && editor == opened && !opened.Dirty)
                {
                    opened.Close();
                    editor = null;
                    Root!.RequestAfterLayout(() =>
                    {
                        if (repo == source && editor == null)
                            OpenDocument(opened.Path);
                    });
                }
                checkWorkspace = true;
                ScanWorkspace(tree, search);
                if (skipped.Count > 0)
                    Notify(ToastKind.Warning, $"已修改 {changed} 个文件，跳过 {skipped.Count} 个文件", string.Join("\n", skipped.Take(10)));
                else
                    Notify(ToastKind.Success, $"已修改 {changed} 个文件");
            }
        );
    }

    void FilterExplorer(ExplorerState tree, ContentSearch search, string include, string exclude)
    {
        tree.Query = include;
        tree.Exclude = exclude;
        tree.Scope = new(include, exclude);
        tree.Matches = null;
        tree.Limit = 120;
        tree.Scroll.JumpTo(0, 0);
        ReloadExplorer();
        if (search.Query.Length > 0)
            ScanWorkspace(tree, search);
        else
            Invalidate();
    }

    Node WorkspaceSearchPane(int width, ExplorerState tree, ContentSearch search)
    {
        var searching = search.Query.Length > 0;
        var results = search.Results;
        void Scan() => ScanWorkspace(tree, search);
        void Collapse()
        {
            if (searching)
            {
                if (results == null)
                    return;
                var expand = search.Collapsed.Count == results.Files.Count;
                search.Collapsed.Clear();
                if (!expand)
                    foreach (var file in results.Files)
                        search.Collapsed.Add(file.Path);
            }
            else
            {
                tree.Expanded.Clear();
                tree.Children.Clear();
                ReloadExplorer();
            }
            Invalidate();
        }
        void ToggleIgnored()
        {
            tree.IncludeIgnored = !tree.IncludeIgnored;
            ReloadExplorer();
            if (searching)
                Scan();
            else
                Invalidate();
        }
        Node Option(string label, string title, PhysicalKey key, bool active) =>
            SearchOption(label, title, key, active, "workspace" + key, () => ToggleWorkspaceOption(tree, search, key));
        var header = Box(
            "line workspaceSearchBar",
            T("搜索", "small grow"),
            Tool(
                L.RefreshCw,
                searching ? "重新搜索" : "刷新文件树",
                () =>
                {
                    if (searching)
                        Scan();
                    else
                        ReloadExplorer();
                },
                "workspaceRefresh"
            ),
            Tool(ClearSearchIcon, "清空搜索 (Esc)", () => CloseWorkspaceSearch(tree), "workspaceClose"),
            Tool(tree.IncludeIgnored ? L.Eye : L.EyeOff, tree.IncludeIgnored ? "隐藏忽略文件" : "显示忽略文件", ToggleIgnored, tree.IncludeIgnored ? "chosen" : ""),
            Tool(
                CollapseFoldersIcon,
                searching && results is { Files.Count: > 0 } && search.Collapsed.Count == results.Files.Count ? "全部展开" : "全部折叠",
                Collapse,
                "collapseFolders"
            )
        );
        var find = Box(
            "line findShell",
            new Input
            {
                Class = "searchInput",
                Ref = search.Find,
                Placeholder = "搜索",
                AriaLabel = "搜索文件内容 (Ctrl + Shift + F)",
                Value = search.Query,
                OnInput = e =>
                {
                    search.Query = e.Value;
                    Scan();
                },
            },
            Option("Aa", "区分大小写 (Alt + C)", PhysicalKey.KeyC, search.MatchCase),
            Option("ab", "全字匹配 (Alt + W)", PhysicalKey.KeyW, search.WholeWord),
            Option(".*", "使用正则表达式 (Alt + R)", PhysicalKey.KeyR, search.UseRegex)
        );
        var replace = search.Replacing
            ? Box(
                "line workspaceReplace",
                Box(
                    "line findShell",
                    new Input
                    {
                        Class = "searchInput",
                        Ref = search.Replace,
                        Placeholder = search.UseRegex ? "替换 ($1, $2…)" : "替换",
                        Value = search.Replacement,
                        OnInput = e => search.Replacement = e.Value,
                    },
                    PreserveCaseOption(search.PreserveCase, () => Update(() => search.PreserveCase = !search.PreserveCase))
                ),
                ReplaceTool(true, results is { Count: > 0, Truncated: false }, () => ReplaceWorkspace(tree, search), "workspaceAll")
            )
            : null;
        var fields = Box(
            "line workspaceFields",
            ReplaceToggle(search.Replacing, () => OpenWorkspaceSearch(!search.Replacing), true),
            Box("column grow workspaceInputs", find, replace)
        );
        var status = search.Error
            ?? (
                search.Read != null ? "正在搜索…"
                : results == null ? ""
                : results.Truncated ? "仅显示前 2000 处，请缩小范围"
                : results.Count == 0 ? "无匹配"
                : $"{results.Count} 处结果，涉及 {results.Files.Count} 个文件"
            );
        var summary = Box(
            "line workspaceSummary",
            T(status, search.Error == null ? "tiny muted grow wrap" : "tiny error grow wrap"),
            Tool(L.Ellipsis, "切换搜索详细信息", () => Update(() => tree.Details = !tree.Details), "workspaceDetails" + (tree.Details || !tree.Scope.Empty ? " chosen" : ""))
        );
        var details = tree.Details
            ? Box(
                "column explorerFilter",
                T("包含的文件", "tiny muted"),
                Search("文件名或路径，如 *.cs, *.js", tree.Query, q => FilterExplorer(tree, search, q, tree.Exclude), "explorerInclude", icon: L.File),
                T("排除的文件", "tiny muted"),
                Search("如 bin/, obj/", tree.Exclude, q => FilterExplorer(tree, search, tree.Query, q), "explorerExclude", icon: L.File)
            )
            : null;
        return Box("column grow explorerBody workspaceSearch", header, fields, summary, details, searching ? WorkspaceRows(width, tree, search) : ExplorerRows(width, tree));
    }

    Node WorkspaceRows(int width, ExplorerState tree, ContentSearch search)
    {
        var results = search.Results;
        var list = Box("refTree workspaceHits");
        if (results != null)
        {
            var left = search.Limit;
            foreach (var file in results.Files)
            {
                if (left == 0)
                    break;
                var label = FitLabel(file.Path, Math.Max(50, width - 82), prefs.Fonts.UiSize - 1, path: true);
                var folded = search.Collapsed.Contains(file.Path);
                list.Children.Add(
                    Hit(
                        "line workspaceGroup",
                        () =>
                            Update(() =>
                            {
                                if (!search.Collapsed.Add(file.Path))
                                    search.Collapsed.Remove(file.Path);
                            }),
                        Icon(folded ? L.ChevronRight : L.ChevronDown, 13, "muted"),
                        FileIcon(file.Path),
                        FileHint(file.Path, T(label, "grow small medium")),
                        CountBadge(file.Hits.Count)
                    )
                );
                if (folded)
                {
                    left--;
                    continue;
                }
                foreach (var hit in file.Hits)
                {
                    if (left == 0)
                        break;
                    left--;
                    var end = Math.Min(hit.Preview.Length, hit.PreviewStart + hit.Length);
                    var preview = Box(
                        "line grow workspaceSnippet",
                        hit.PreviewStart > 0 ? T(hit.Preview[..hit.PreviewStart], "tiny") : null,
                        T(end > hit.PreviewStart ? hit.Preview[hit.PreviewStart..end] : "↵", "tiny workspaceMatch"),
                        end < hit.Preview.Length ? T(hit.Preview[end..], "tiny grow") : null
                    );
                    var row = Hit(
                        "line workspaceHit" + (hit == search.Selected && editor?.Path == file.Path ? " chosen" : ""),
                        () => GoToHit(tree, search, file, hit),
                        T(hit.Line.ToString(), "tiny muted"),
                        FileHint(hit.Preview, preview),
                        search.Replacing ? Tool(ReplaceIcon, "替换此处", () => ReplaceWorkspace(tree, search, file, hit), "workspaceSingle") : null
                    );
                    row.AriaLabel = $"{file.Path} · {hit.Line}";
                    list.Children.Add(row);
                }
            }
            if (left == 0 && results.Files.Sum(f => search.Collapsed.Contains(f.Path) ? 1 : f.Hits.Count) > search.Limit)
                GrowAtEnd(list, () => search.Limit += 100);
            if (results.Skipped > 0)
                list.Children.Add(T($"已跳过 {results.Skipped} 个无法编辑的文件", "tiny muted wrap"));
        }
        return list;
    }
}
