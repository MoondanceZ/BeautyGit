#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckTagMenu(Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        Element[] ByClass(string cls) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ToArray();
        void Check(bool ok, string label)
        {
            if (!ok)
                throw new Exception("TagMenu check failed: " + label);
        }
        async Task Idle()
        {
            for (var i = 0; i < 80; i++)
            {
                await Task.Delay(50);
                if (busy == "" && tabRead == null && (repo == null || !Transferring(repo.Root)))
                    break;
            }
            await Task.Delay(250);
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
            await Task.Delay(220);
        }

        await Idle();
        showTags = true;
        Invalidate();
        await Task.Delay(300);

        // 1. Create Tag Dialog (normal window)
        CreateTagFromHead();
        await Task.Delay(300);
        Check(title == "新建标签", "Create tag dialog opens");
        Check(ByClass("tagAnnotated").Length == 1 && ByClass("tagLightweight").Length == 1, "Annotated and lightweight type choices");
        Check(ByClass("multi").Length == 1, "Annotated description visible by default");
        Check(ByClass("pushTagAll").Length == 1, "Push to remote option visible");
        await capture("create-tag-annotated");

        // Switch to lightweight hides description
        await click("tagLightweight", 0);
        await Task.Delay(250);
        Check(ByClass("multi").Length == 0, "Lightweight hides description");
        await capture("create-tag-lightweight");

        // Esc cancels create dialog
        await SendKey(PhysicalKey.Escape);
        Check(dialog == null, "Esc closes create tag dialog");

        // 1b. Clicking a sidebar tag locates its commit in history (just like clicking a branch)
        var tagMeta = await repo!.ReadTag("v1.0.0", lifetime.Token);
        await click("tagRow", 0);
        await Idle();
        Check(dialog == null, "Clicking tag does not open modal");
        Check(page == "history" && locatedTag == "v1.0.0", "Clicking tag highlights tag in sidebar");
        Check(selected >= 0 && data!.History[selected].Id == tagMeta.CommitId, "Clicking tag selects tagged commit in history");
        Check(ByClass("tagRow").First().HasClass("branchFocus"), "Clicked tag row has branchFocus style");
        void CheckBadgeOrder()
        {
            var branches = data!.History[selected].Labels.Where(label => !label.Tag).Select(label => label.Name).ToHashSet();
            var badges = walk(ByClass("activeRev").Single()).Where(e => e.HasClass("refPill")).Select(e => e.TextContent).ToArray();
            Check(badges.Length > 0 && badges.Take(branches.Count).All(branches.Contains), "Local and remote branches precede the located tag");
        }
        CheckBadgeOrder();
        await capture("tag-located");
        await SendKey(PhysicalKey.F5);
        await Idle();
        CheckBadgeOrder();

        // 2. Sidebar tag right-click menu (SourceGit style)
        var tagRow = ByClass("tagRow").First();
        await RightClick(tagRow);
        Check(ByClass("cmd-newBranchFromTag").Length == 1, "Menu has new branch");
        Check(ByClass("cmd-pushTag").Length == 1, "Menu has push tag");
        Check(ByClass("cmd-mergeTag").Length == 1, "Menu has merge tag");
        Check(ByClass("cmd-deleteTag").Length == 1, "Menu has delete tag");
        Check(ByClass("cmd-compareTag").Length == 1, "Menu has compare HEAD");
        Check(ByClass("cmd-compareTagRef").Length == 1, "Menu has compare ref");
        Check(ByClass("cmd-archiveTag").Length == 1, "Menu has archive");
        Check(ByClass("cmd-copyTag").Length == 1, "Menu has copy submenu");
        await capture("tag-context-menu");

        // 3. Click delete opens Delete Tag Confirmation with remote checkbox
        await click("cmd-deleteTag", 0);
        await Task.Delay(300);
        Check(title == "删除标签确认", "Delete tag confirmation opens");
        Check(ByClass("deleteRemoteTag").Length == 1, "Delete remote tag checkbox visible");
        await capture("delete-tag-local");

        await click("deleteRemoteTag", 0);
        await Task.Delay(250);
        Check(accept == "删除本地和远程标签", "Delete button label updates when remote checked");
        await capture("delete-tag-remote");

        // Compact 1080x660 window check
        HostWindow!.Resize(new Size(1080, 660));
        await Task.Delay(400);
        await capture("delete-tag-compact");
        await SendKey(PhysicalKey.Escape);
        Check(dialog == null, "Esc closes delete dialog");
        await click("tagRow", 0);
        await Idle();
        CheckBadgeOrder();
        await capture("tag-located-compact");

        // Compact window right-click menu bounds check
        tagRow = ByClass("tagRow").First();
        await RightClick(tagRow);
        var popup = ByClass("branchPopup").FirstOrDefault();
        Check(popup != null && popup.BoundingRect.Right <= 1080 && popup.BoundingRect.Bottom <= 660, "Compact tag menu fits window");
        await capture("tag-menu-compact");
        CloseBranchMenu();
    }
}
#endif
