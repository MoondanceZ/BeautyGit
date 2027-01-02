#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    // Isolated fixture with two working hunks, one staged edit, and a different
    // committed version at the tip. The caller checks the fixture and profile paths.
    async Task CheckHunkContext(string output, Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        Element[] All(string css) => walk(Root!.RootElement).Where(e => e.HasClass(css)).ToArray();
        Element Find(string css, int index = 0) => All(css).ElementAtOrDefault(index) ?? throw new InvalidOperationException("Missing " + css);
        void Check(bool ok, string text)
        {
            if (!ok)
                throw new InvalidOperationException(text);
            File.AppendAllText(Path.Combine(output, "context.log"), text + "\n");
        }
        async Task Idle()
        {
            await Task.Delay(150);
            for (var n = 0; n < 150 && (mainDiff.ContextRequest != null || previewRead != null || busy != ""); n++)
                await Task.Delay(50);
            await Task.Delay(140);
        }
        async Task Tap(string css, int index = 0)
        {
            await click(css, index);
            await Idle();
        }
        async Task Key(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, modifiers, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), key.ToString().Replace("Key", ""));
            await Idle();
        }
        void Visible(string tag)
        {
            var layout = mainDiff.Layout!;
            var panel = mainDiff.Scroll.Element!;
            var index = Math.Max(0, mainDiff.Current);
            var at = layout.Changes[index];
            Check(at >= layout.Start && at < layout.End, $"{tag} navigation target {index} in mounted rows");
            var rect = panel.Children[layout.ElementIndex(at)].BoundingRect;
            Check(rect.Top >= panel.BoundingRect.Top - 1 && rect.Bottom <= panel.BoundingRect.Bottom + 1, tag + " current change stays visible");
        }
        var original = await repo!.StagedPatch();
        var working = File.ReadAllText(Path.Combine(repo.Root, "Inspector.cs"));
        Check(original.Contains("StageOnly") && working.Contains("WorkingFirst") && working.Contains("WorkingSecond"), "isolated partly staged fixture");
        var boundary = PatchView.Parse("@@ -999 +999 @@\n-a\n+b\n");
        var prefix = new string('\n', 998);
        var context = new HunkContext(boundary, prefix + "a\nend", prefix + "b\nend");
        context.Expand(boundary.Hunks[0]);
        var expanded = new DiffRows(new("Inspector.cs", null), boundary, null, null, true, prefs.Fonts, context);
        Check(expanded.Digits == 4 && expanded.Rows[^1].Right?.After == 1000, "line numbers widen when context crosses line 1000");
        if (page != "history")
            await Tap("nav");
        await Tap("inspect1");
        await Tap("parallelMode");
        await Tap("hunkContext");
        Check(mainDiff.Context != null && All("contextCode").Length == 20 && All("stageChunk").Length == 0, "read-only history expands without staging");
        await capture("history");
        await Tap("nav", 1);
        await Tap("changeItem");
        foreach (var compact in new[] { false, true })
        {
            HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
            await Idle();
            foreach (var lang in new[] { UiLocale.English, UiLocale.Traditional, UiLocale.Simplified })
            {
                UiLocale.Use(lang);
                Invalidate();
                await Idle();
                var tag = (compact ? "small-" : "regular-") + lang;
                var head = Find("chunkHead").BoundingRect;
                var toggle = Find("hunkContext");
                var stage = Find("stageChunk").BoundingRect;
                Check(toggle.BoundingRect.Right <= stage.Left + 1 && stage.Right <= head.Right + 1 && toggle.BoundingRect.Width >= 24, tag + " actions fit header");
                Check(All("collapseContext").Length == 0, tag + " reset hidden before expansion");
                Find("codeScroll").Focus(new FocusOptions { Origin = FocusOrigin.Programmatic });
                await Idle();
                await capture(tag);
                var center = toggle.BoundingRect.Center;
                async Task ClickMore()
                {
                    foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
                        Root!.Input.DispatchPointer(
                            new RawPointerEvent(
                                type,
                                PointerType.Mouse,
                                1,
                                center,
                                PointerButtons.Left,
                                type == RawPointerEventType.Down ? PointerButtons.Left : PointerButtons.None,
                                KeyModifiers.None,
                                TimeSpan.FromMilliseconds(Environment.TickCount64),
                                1,
                                0,
                                0,
                                false
                            )
                        );
                    await Idle();
                }
                if (lang == UiLocale.Simplified)
                    await ClickMore();
                else
                {
                    toggle.Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
                    await Key(PhysicalKey.Enter);
                }
                var patch = mainDiff.Patch!;
                var first = patch.Hunks[0];
                Check(
                    mainDiff.Context?.Bounds(first) is { Above: 10, Below: 10 } && All("contextCode").Length == 20 && !mainDiff.Context.Bounds(patch.Hunks[1]).Expanded,
                    tag + " expands just one block"
                );
                Visible(tag);
                Check(
                    Find("contextAbove").TextContent == Strings.ExpandHunkContext && Find("contextBelow").TextContent == Strings.ExpandHunkContext,
                    tag + " both context edges show the same short label"
                );
                var more = Find("hunkContext").BoundingRect;
                var reset = Find("collapseContext").BoundingRect;
                Check(
                    Find("collapseContext").TextContent.Length == 0 && Find("hunkContext").TextContent.Length == 0 && Find("stageChunk").TextContent.Contains(Strings.StageHunk),
                    tag + " context controls use icons only while stage keeps its label"
                );
                Check(
                    reset.Left >= head.Left && reset.Right <= more.Left + 1 && center.X > more.Left && center.X < more.Right && center.Y > more.Top && center.Y < more.Bottom,
                    tag + " independent collapse appears left of more without moving the click target"
                );
                if (lang != UiLocale.Simplified)
                {
                    await Key(PhysicalKey.Enter);
                    Check(mainDiff.Context!.Bounds(first) is { Above: 20, Below: 20 }, tag + " Enter repeats expansion without losing focus");
                    await Key(PhysicalKey.Escape);
                    Check(All("contextCode").Length == 0, tag + " Esc collapses focused context");
                    continue;
                }
                await capture(tag + "-expanded");
                await ClickMore();
                Check(mainDiff.Context!.Bounds(first) is { Above: 20, Below: 20 }, tag + " second click on same point expands both sides again");
                await Tap("collapseContext");
                Check(!mainDiff.Context.Bounds(first).Expanded && All("collapseContext").Length == 0, tag + " one click resets repeated expansions");
                await Tap("hunkContext");
                await Tap("contextAbove");
                Check(mainDiff.Context!.Bounds(first) is { Above: 20, Below: 10 }, tag + " only top expands");
                await Tap("contextBelow");
                Check(mainDiff.Context.Bounds(first) is { Above: 20, Below: 20 }, tag + " only bottom expands");
                await Tap("inlineMode");
                Check(!mainDiff.Layout!.Split && mainDiff.Context.Bounds(first).Above == 20 && mainDiff.Patch == patch, tag + " inline retains context and original patch");
                await Tap("foldChunk");
                Check(mainDiff.Collapsed.Contains(0) && !All("contextCode").Any(), tag + " original fold hides entire block");
                await Tap("foldChunk");
                Check(All("contextCode").Length == 40, tag + " reopening folded block restores context");
                await Tap("collapseContext");
                Check(!All("contextCode").Any(), tag + " restore compact view");
                await Tap("parallelMode");
            }
        }
        await Tap("changeItem", 1);
        await Tap("hunkContext");
        Check(mainDiff.Version!.Tree == FileVersion.Index && All("contextCode").Length == 20 && All("stageChunk").Length == 1, "index version expands before unstage button");
        await Tap("changeItem");
        await Tap("hunkContext");
        for (var n = 0; n < 8; n++)
            await Tap("contextBelow");
        Check(mainDiff.Layout!.Virtual && mainDiff.Context!.Bounds(mainDiff.Patch!.Hunks[0]).Below == 90, "large expansion uses virtual scroll");
        await Tap("nextChange");
        await Idle();
        Visible("virtual navigation");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root!.Input.DispatchTextInput("anchorForSearch");
        await Idle();
        Check(mainDiff.Hits.Count == 1, "search includes expanded code");
        await Key(PhysicalKey.Escape);
        Check(!mainDiff.FindOpen && mainDiff.Context!.Bounds(mainDiff.Patch!.Hunks[0]).Expanded, "Esc dismisses search first");
        Check(await repo.StagedPatch() == original && File.ReadAllText(Path.Combine(repo.Root, "Inspector.cs")) == working, "reading context preserves both versions");
        mainDiff.Scroll.JumpTo(0, 0);
        await Idle();
        for (var n = 0; n < 3; n++)
            await Tap("hunkContext");
        var exhausted = mainDiff.Context!.Bounds(mainDiff.Patch!.Hunks[0]);
        Check(!exhausted.CanExpand && Find("hunkContext").HasClass("disabled") && All("collapseContext").Length == 1, "exhausted more stays disabled next to collapse");
        await Tap("hunkContext");
        Check(mainDiff.Context.Bounds(mainDiff.Patch.Hunks[0]) == exhausted && await repo.StagedPatch() == original, "exhausted clicks neither reset nor stage");
        await Tap("stageChunk");
        var staged = await repo.StagedPatch();
        Check(staged.Contains("WorkingFirst") && !staged.Contains("WorkingSecond") && staged.Contains("StageOnly"), "expanded staging affects only original first hunk");
        await Tap("changeItem", 1);
        await Tap("hunkContext");
        await Tap("stageChunk");
        Check(await repo.StagedPatch() == original && File.ReadAllText(Path.Combine(repo.Root, "Inspector.cs")) == working, "expanded unstage exactly restores original index");
    }
}
#endif
