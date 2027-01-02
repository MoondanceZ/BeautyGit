#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    // Fixture: a multi-file commit with a long line in src/request.ts and "lastNeedle"
    // near the end of that file and in the following tests/request.test.ts.
    async Task CheckPatchReader(string output, Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        IEnumerable<Element> All(string css) => walk(Root!.RootElement).Where(e => e.HasClass(css));
        Element Find(string css) => All(css).FirstOrDefault() ?? throw new InvalidOperationException("Missing " + css);
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new InvalidOperationException(message);
            File.AppendAllText(Path.Combine(output, "patch.log"), message + "\n");
        }
        async Task Key(PhysicalKey key, KeyModifiers mods = KeyModifiers.None)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, mods, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), key.ToString().Replace("Key", ""));
            await Task.Delay(210);
        }
        async Task Tap(string css)
        {
            await click(css, 0);
            await Task.Delay(135);
        }
        var row = Array.FindIndex(details!.Files, f => f.Path == "src/request.ts");
        SelectDelta(data!.History[selected], details.Files[row]);
        for (var i = 0; i < 120 && previewRead != null; i++)
            await Task.Delay(50);
        Check(detailPath == "src/request.ts", "selected file in history");

        var original = await repo!.Patch(data!.History[selected].Id);
        var selectedPath = detailPath;
        string? copied = null;
        testClipboard = text => copied = text;
        try
        {
            HostWindow!.Resize(new Size(2048, 1104));
            UiLocale.Use(UiLocale.Simplified);
            await Task.Delay(300);
            await Tap("openFullPatch");
            await capture("wide");
            var wide = Find("patchDialog").BoundingRect;
            Check(
                Math.Abs(wide.Width - Math.Max(840, HostWindow.ClientSize.Width * .6)) < 2 && Math.Abs(wide.Height - Math.Max(480, HostWindow.ClientSize.Height * .7)) < 2,
                $"wide {wide.Width} x {wide.Height} in {HostWindow.ClientSize}"
            );
            await Key(PhysicalKey.Escape);
            foreach (var compact in new[] { false, true })
            {
                HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                await Task.Delay(350);
                foreach (var lang in new[] { UiLocale.English, UiLocale.Traditional, UiLocale.Simplified })
                {
                    UiLocale.Use(lang);
                    Invalidate();
                    await Task.Delay(170);
                    await Tap("openFullPatch");
                    var tag = (compact ? "small-" : "regular-") + lang;
                    await capture(tag);
                    var rect = Find("patchDialog").BoundingRect;
                    var size = HostWindow.ClientSize;
                    Check(
                        Math.Abs(rect.Width - Math.Max(size.Width * .60, 840)) <= 2
                            && Math.Abs(rect.Height - Math.Max(size.Height * .70, 480)) <= 2
                            && Math.Abs(rect.Center.X - size.Width / 2) <= 2
                            && Math.Abs(rect.Center.Y - size.Height / 2) <= 2,
                        $"{tag} centered {rect.Width} x {rect.Height} in {size}"
                    );
                    Check(Find("patchPinned").TextContent.Contains("src/request.ts") && All("patchRow").Count() < 150, tag + " starts at selected file with bounded rows");
                    Check(
                        Find("patchRaw").BoundingRect.Right <= rect.Right
                            && Find("modalClose").BoundingRect.Right <= rect.Right
                            && Find("patchTitle").TextContent.Contains(Strings.FullPatch),
                        tag + " toolbar fits"
                    );
                    if (lang != UiLocale.Simplified)
                    {
                        await Key(PhysicalKey.Escape);
                        continue;
                    }
                    var scroll = Find("patchScroll").ScrollController!;
                    Check(Find("patchScroll").BoundingRect.Top >= Find("patchPinned").BoundingRect.Bottom - 1, tag + " pinned title leaves scrollbar accessible");
                    Check(scroll.MaxOffset.X > 0, tag + " long lines scroll horizontally");
                    await Tap("patchWrap");
                    await capture(tag + "-wrap");
                    Check(scroll.MaxOffset.X < 1 && All("patchRow").Any(e => e.BoundingRect.Height > 40), tag + " wrap reflows long lines");
                    await Tap("patchWrap");
                    copied = null;
                    await Tap("patchCopy");
                    Check(copied == original, tag + " copied unmodified output");
                    await Tap("patchNext");
                    Check(Find("patchPinned").TextContent.Contains("tests/request.test.ts"), tag + " next jumps to short last file");
                    scroll.JumpTo(0, 0);
                    await Task.Delay(260);
                    Check(Find("patchPinned").TextContent.Contains("README.md"), tag + " scroll updates pinned file");
                    await Tap("patchPrev");
                    await Tap("patchPrev");
                    await Tap("patchRaw");
                    await capture(tag + "-raw");
                    Check(Find("patchScroll").TextContent.Contains("diff --git a/src/request.ts") && !All("patchPinned").Any(), tag + " raw mode has Git headers");
                    await Tap("patchGrouped");
                    await Tap("patchFilePicker");
                    await capture(tag + "-picker");
                    await Key(PhysicalKey.Escape);
                    Check(dropdown == Dropdown.None && dialog != null, tag + " Esc dismisses picker first");
                    await Tap("patchFilePicker");
                    Root!.Input.DispatchTextInput("README");
                    await Task.Delay(250);
                    await Key(PhysicalKey.Enter);
                    Check(Find("patchPinned").TextContent.Contains("README.md"), tag + " filtered picker jumps by keyboard");
                    await Tap("patchNext");
                    await Tap("patchNext");
                    Root.Input.DispatchClick(walk(Find("patchPinned")).First(e => e.HasClass("patchName")));
                    await Task.Delay(280);
                    Check(scroll.MaxOffset.Y < 500, tag + " collapsed long file");
                    await Key(PhysicalKey.KeyF, KeyModifiers.Control);
                    Root.Input.DispatchTextInput("lastNeedle");
                    await Task.Delay(350);
                    await capture(tag + "-search");
                    Check(Find("patchScroll").TextContent.Contains("lastNeedle") && scroll.OffsetY > 6000, tag + " search opens collapsed file beyond 600 lines");
                    await Key(PhysicalKey.Enter);
                    Check(Find("patchPinned").TextContent.Contains("tests/request.test.ts"), tag + " search crosses file boundary");
                    await Key(PhysicalKey.Escape);
                    Check(!walk(Find("patchDialog")).Any(e => e.HasClass("diffTools")) && dialog != null, tag + " Esc closes search");
                    await Tap("modalExpand");
                    Check(Find("patchDialog").BoundingRect.Width > rect.Width, tag + " maximize");
                    await Key(PhysicalKey.Escape);
                    Check(dialog != null && !dialogExpanded, tag + " restore");
                    if (compact)
                        await Tap("modalClose");
                    else
                        await Key(PhysicalKey.Escape);
                    Check(dialog == null && detailPath == selectedPath, tag + " dismiss keeps file selection");
                }
            }
            var revision = data!.History[selected];
            OpenPatch(revision, FullPatch.Parse(original, details.Files), "tests/request.test.ts");
            await Task.Delay(400);
            Check(Find("patchPinned").TextContent.Contains("tests/request.test.ts"), "opens directly on short final file");
            await Key(PhysicalKey.Escape);
            OpenPatch(revision, FullPatch.Parse("diff --git a/icon.png b/icon.png\nBinary files a/icon.png and b/icon.png differ\n", []), null);
            await Task.Delay(240);
            Check(Find("patchScroll").TextContent.Contains("Binary files") && !All("patchNext").Any(), "single binary file keeps metadata and omits navigation arrows");
            await Key(PhysicalKey.Escape);
            OpenPatch(revision, FullPatch.Parse("", []), null);
            await Task.Delay(240);
            Check(Find("patchDialog").TextContent.Contains(Strings.NoDiffToDisplayForThisCommit) && !All("patchCopy").Any(), "empty commit has no copy or navigation controls");
            await Key(PhysicalKey.Escape);
        }
        finally
        {
            UiLocale.Use(prefs.UiLanguage);
            testClipboard = null;
        }
    }
}
#endif
