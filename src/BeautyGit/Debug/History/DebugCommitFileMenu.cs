#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckCommitFileMenu(Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        Element[] ByClass(string cls) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ToArray();
        void Check(bool ok, string label)
        {
            if (!ok)
                throw new Exception("CommitFileMenu check failed: " + label);
        }
        async Task Idle()
        {
            for (var i = 0; i < 80; i++)
            {
                await Task.Delay(50);
                if (busy == "" && tabRead == null && (repo == null || !Transferring(repo.Root)))
                    break;
            }
            await Task.Delay(260);
        }
        var time = Environment.TickCount64;
        async Task RightClick(Element target)
        {
            var point = target.BoundingRect.Center;
            foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        type,
                        PointerType.Mouse,
                        1,
                        point,
                        PointerButtons.Right,
                        type == RawPointerEventType.Down ? PointerButtons.Right : PointerButtons.None,
                        KeyModifiers.None,
                        TimeSpan.FromMilliseconds(time += 45),
                        0,
                        0,
                        0,
                        false
                    )
                );
            await Task.Delay(300);
        }
        async Task SendKey(PhysicalKey key)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(time += 50)), key.ToString());
            await Task.Delay(240);
        }

        await Idle();

        // 1. Right-click file in Commit Details tab (提交详情)
        var detailRow = ByClass("deltaRow").First();
        await RightClick(detailRow);
        Check(ByClass("cmd-openCommitFile").Length == 1, "Detail menu has Open submenu");
        Check(ByClass("cmd-commitRevealFile").Length == 1, "Detail menu has Reveal in Explorer");
        Check(ByClass("cmd-commitFileHistory").Length == 1, "Detail menu has File History");
        Check(ByClass("cmd-commitFileBlame").Length == 1, "Detail menu has Blame");
        Check(ByClass("cmd-commitSavePatch").Length == 1, "Detail menu has Save as Patch");
        Check(ByClass("cmd-restoreThisVersion").Length == 1, "Detail menu has Restore This Version");
        Check(ByClass("cmd-restoreParentVersion").Length == 1, "Detail menu has Restore Parent Version");
        Check(ByClass("cmd-commitCopyPath").Length == 1, "Detail menu has Copy Path");
        Check(ByClass("cmd-commitCopyFull").Length == 1, "Detail menu has Copy Full Path");
        await capture("commit-detail-file-menu");

        // Open flyout submenu
        await click("cmd-openCommitFile", 0);
        await Task.Delay(220);
        Check(ByClass("cmd-openDefault").Length == 1 && ByClass("cmd-openNotepad").Length == 1, "Open submenu shows default app and notepad");
        await capture("commit-detail-open-submenu");

        // Click Restore Parent Version -> verify dialog & Esc cancel
        await click("cmd-restoreParentVersion", 0);
        await Task.Delay(250);
        Check(title == "重置文件到上一版本", "Restore parent dialog opens");
        await capture("restore-parent-dialog");
        await SendKey(PhysicalKey.Escape);
        Check(dialog == null, "Esc cancels restore dialog");

        // 2. Click file to enter File Changes tab (文件变更), then right-click reviewFile row
        await click("deltaRow", 0);
        await Idle();
        Check(detailTab == 1 && ByClass("reviewFile").Length > 0, "Switched to File Changes tab");
        await RightClick(ByClass("reviewFile").First());
        Check(ByClass("cmd-restoreThisVersion").Length == 1 && ByClass("cmd-commitFileBlame").Length == 1, "Review file menu opens");
        await capture("review-file-menu");

        // Open Blame from review file menu
        await click("cmd-commitFileBlame", 0);
        await Idle();
        Check(
            title.StartsWith("逐行追溯")
                && ByClass("fileLogDialog").Length == 1
                && ByClass("blameChoice").Length > 0
                && ByClass("blameGutter").Length > 0
                && ByClass("openBlameTreeBtn").Length == 1
                && ByClass("modalExpand").Length == 1,
            "Blame dialog uses wide fileLogDialog layout with blame gutter, expand and open-in-tree button"
        );
        await capture("blame-modal");
        await click("blameCode", 0);
        await Task.Delay(200);
        Check(dialog != null && title.StartsWith("逐行追溯"), "Clicking code inside blame modal keeps modal open");
        var normalW = ByClass("fileLogDialog").First().BoundingRect.Width;
        await click("modalExpand", 0);
        await Task.Delay(240);
        Check(ByClass("expandedDialog").Length == 1 && ByClass("fileLogDialog").First().BoundingRect.Width > normalW + 200, "Modal expand toggles large-screen browsing");
        await capture("blame-modal-expanded");
        await click("openBlameTreeBtn", 0);
        await Idle();
        Check(dialog == null && detailTab == 2 && ByClass("embeddedBlameList").Length == 1, "Open in file tree switches from blame modal into embedded tree blame");
        await capture("blame-opened-in-tree");
        await click("treeBlameBtn", 0);
        await Idle();
        Check(ByClass("embeddedBlameList").Length == 0, "Icon-only tree blame toggle returns to normal preview");

        // 3. Switch to File Tree tab (文件树) and test folder + file context menus
        InspectTab(2, data!.History[selected], details!);
        await Idle();
        var entries = ByClass("treeEntry");
        var folderEntry = entries.First(e => (e.AriaLabel ?? "").EndsWith('/'));
        var fileEntry = entries.First(e => !(e.AriaLabel ?? "").EndsWith('/'));

        await RightClick(folderEntry);
        Check(ByClass("cmd-treeRevealFolder").Length == 1 && ByClass("cmd-treeFolderHistory").Length == 1, "Tree folder menu has Reveal and Folder History");
        Check(ByClass("cmd-treeCopyPath").Length == 1 && ByClass("cmd-treeCopyFull").Length == 1, "Tree folder menu has Copy paths");
        await capture("tree-folder-menu");

        await click("cmd-treeFolderHistory", 0);
        await Idle();
        Check(
            title == "目录内容变更历史" && ByClass("fileLogDialog").Length == 1 && ByClass("historyChoice").Length > 0,
            "Directory history dialog uses wide fileLogDialog layout"
        );
        await capture("tree-folder-history");
        await SendKey(PhysicalKey.Escape);
        Check(dialog == null, "Esc closes directory history dialog");

        await RightClick(fileEntry);
        Check(
            ByClass("cmd-openTreeFile").Length == 1 && ByClass("cmd-treeSaveAs").Length == 1 && ByClass("cmd-treeRestoreFile").Length == 1,
            "Tree file menu has Open, Save As, and Restore"
        );
        await capture("tree-file-menu");
        CloseBranchMenu();

        // 3b. Toggle embedded Blame mode right inside File Tree preview pane
        await click("treeBlameBtn", 0);
        await Idle();
        Check(ByClass("embeddedBlameList").Length == 1 && ByClass("blameGutter").Length > 0 && ByClass("blameCode").Length > 0, "Embedded tree blame view renders gutter and code");
        await capture("tree-blame-inline");

        // 4. Compact 1080x660 window bounds check
        HostWindow!.Resize(new Size(1080, 660));
        await Task.Delay(400);
        await capture("tree-blame-compact");
        await click("treeBlameBtn", 0);
        await Idle();
        await RightClick(ByClass("treeEntry").First(e => !(e.AriaLabel ?? "").EndsWith('/')));
        var popup = ByClass("branchPopup").FirstOrDefault();
        Check(popup != null && popup.BoundingRect.Right <= 1080 && popup.BoundingRect.Bottom <= 660, "Compact tree file menu fits window");
        await capture("tree-file-menu-compact");
        CloseBranchMenu();
    }
}
#endif
