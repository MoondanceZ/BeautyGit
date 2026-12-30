#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckDiffScroll(Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new Exception(message);
        }
        Element Find(string cls, int index = 0) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ElementAt(index);
        Element? FindOrDefault(string cls, int index = 0) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ElementAtOrDefault(index);
        async Task Idle()
        {
            for (var i = 0; i < 2; i++)
            {
                var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Root!.RequestAfterLayout(() => frame.TrySetResult());
                Invalidate();
                await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            await Task.Delay(60);
        }
        var time = Environment.TickCount64;
        async Task Pointer(RawPointerEventType type, Point pos, PointerButtons button = PointerButtons.Left, PointerButtons pressed = PointerButtons.Left, int clicks = 1)
        {
            Root!.Input.DispatchPointer(
                new RawPointerEvent(type, PointerType.Mouse, 1, pos, button, pressed, KeyModifiers.None, TimeSpan.FromMilliseconds(time += 35), clicks, 0, 0, false)
            );
            await Idle();
        }
        async Task Key(PhysicalKey key, KeyModifiers mods = KeyModifiers.None)
        {
            var name = key switch
            {
                PhysicalKey.ArrowLeft => "ArrowLeft",
                PhysicalKey.ArrowRight => "ArrowRight",
                PhysicalKey.Home => "Home",
                PhysicalKey.Escape => "Escape",
                _ => key.ToString(),
            };
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, mods, false, 0, TimeSpan.FromMilliseconds(time += 35)), name);
            await Idle();
        }

        if (page != "work")
        {
            await click("nav", 1);
            await Idle();
        }
        await click("changeItem", 0);
        await Idle();
        await click("parallelMode", 0);
        await Idle();

        foreach (var compact in new[] { false, true })
        {
            var tag = compact ? "1080" : "1440";
            HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
            await Idle();
            await Task.Delay(120);
            await Idle();

            var codeScroll = Find("codeScroll");
            var vScroll = codeScroll.ScrollController ?? codeScroll.GetScrollContainer();
            Check(vScroll != null && vScroll.MaxOffset.X <= 0.5, $"{tag}: vertical codeScroll must not overflow horizontally ({vScroll?.MaxOffset})");

            // Every code cell must remain single-line (no auto-wrapping).
            var cellHeights = walk(codeScroll).Where(e => e.HasClass("codeCell")).Select(e => e.BoundingRect.Height).ToArray();
            Check(cellHeights.Length >= 8, $"{tag}: expected diff code cells");
            double minHeight = cellHeights.Min(),
                maxHeight = cellHeights.Max();
            Check(maxHeight - minHeight <= 1.5, $"{tag}: code cells wrapped! heights {minHeight:F1}..{maxHeight:F1}");

            var leftTrack = Find("leftHScroll");
            var rightTrack = Find("rightHScroll");
            var leftThumb = Find("leftHThumb");
            var rightThumb = Find("rightHThumb");
            Check(
                leftThumb.BoundingRect.Width >= 20 && leftThumb.BoundingRect.Width < leftTrack.BoundingRect.Width - 20,
                $"{tag}: left thumb width {leftThumb.BoundingRect.Width:F1}"
            );
            Check(
                rightThumb.BoundingRect.Width >= 20 && rightThumb.BoundingRect.Width < rightTrack.BoundingRect.Width - 20,
                $"{tag}: right thumb width {rightThumb.BoundingRect.Width:F1}"
            );

            var leftCell = Find("leftCell");
            var rightCell = Find("rightCell");
            Check(
                Math.Abs(leftTrack.BoundingRect.Width - leftCell.BoundingRect.Width) <= 1.5,
                $"{tag}: left scrollbar width {leftTrack.BoundingRect.Width:F1} != leftCell {leftCell.BoundingRect.Width:F1}"
            );

            await capture($"split-initial-{tag}");

            var leftLineNo0 = walk(leftCell).First(e => e.HasClass("lineNo")).BoundingRect.Left;
            var leftText0 = walk(leftCell).First(e => e.HasClass("sourceLine")).BoundingRect.Left;
            var rightText0 = walk(rightCell).First(e => e.HasClass("sourceLine")).BoundingRect.Left;

            // Drag left horizontal scrollbar thumb right by +70px; both panes must scroll in sync.
            var ltPos = leftThumb.BoundingRect.Center;
            await Pointer(RawPointerEventType.Down, ltPos, PointerButtons.Left, PointerButtons.Left);
            await Pointer(RawPointerEventType.Move, new Point(ltPos.X + 70, ltPos.Y), PointerButtons.None, PointerButtons.Left);
            await Pointer(RawPointerEventType.Up, new Point(ltPos.X + 70, ltPos.Y), PointerButtons.Left, PointerButtons.None);

            var leftCellAfterL = Find("leftCell");
            var rightCellAfterL = Find("rightCell");
            double leftLineNo1 = walk(leftCellAfterL).First(e => e.HasClass("lineNo")).BoundingRect.Left;
            double leftText1 = walk(leftCellAfterL).First(e => e.HasClass("sourceLine")).BoundingRect.Left;
            double rightText1 = walk(rightCellAfterL).First(e => e.HasClass("sourceLine")).BoundingRect.Left;
            Check(Math.Abs(leftLineNo1 - leftLineNo0) <= 0.5, $"{tag}: left line number moved on horizontal scroll");
            Check(leftText0 - leftText1 > 80, $"{tag}: left text did not shift on thumb drag (moved {leftText0 - leftText1:F1}, offset {mainDiff.Layout!.LeftOffsetX:F1})");
            Check(
                Math.Abs((rightText0 - rightText1) - (leftText0 - leftText1)) <= 2,
                $"{tag}: right pane did not sync with left pane (left {leftText0 - leftText1:F1}, right {rightText0 - rightText1:F1})"
            );

            // Click right track -> both panes jump in sync, then Shift+Wheel on right pane moves both further.
            var rightTrackRect = Find("rightHScroll").BoundingRect;
            var trackClickPos = new Point(rightTrackRect.Left + rightTrackRect.Width * 0.45f, rightTrackRect.Center.Y);
            await Pointer(RawPointerEventType.Down, trackClickPos, PointerButtons.Left, PointerButtons.Left);
            await Pointer(RawPointerEventType.Up, trackClickPos, PointerButtons.Left, PointerButtons.None);
            var rightAfterClick = mainDiff.Layout!.RightOffsetX;
            var leftAfterClick = mainDiff.Layout!.LeftOffsetX;
            Check(
                rightAfterClick > 80 && Math.Abs(leftAfterClick - rightAfterClick) <= 2,
                $"{tag}: clicking right track did not sync both panes ({leftAfterClick:F1}, {rightAfterClick:F1})"
            );

            var rightPoint = Find("rightCell").BoundingRect.Center;
            Root!.Input.DispatchPointer(
                RawPointerEvent.CreateWheel(
                    rightPoint,
                    0,
                    -60,
                    WheelDeltaMode.Pixel,
                    false,
                    ScrollPhase.None,
                    ScrollPhase.None,
                    PointerButtons.None,
                    KeyModifiers.Shift,
                    TimeSpan.FromMilliseconds(time += 35),
                    PointerType.Mouse,
                    1
                )
            );
            await Idle();
            var rightAfterWheel = mainDiff.Layout!.RightOffsetX;
            var leftAfterWheel = mainDiff.Layout!.LeftOffsetX;
            Check(
                rightAfterWheel > rightAfterClick + 20 && Math.Abs(leftAfterWheel - rightAfterWheel) <= 2,
                $"{tag}: Shift+Wheel did not sync both panes ({leftAfterWheel:F1}, {rightAfterWheel:F1})"
            );

            await capture($"split-scrolled-{tag}");

            // Reset horizontal offsets to 0 before splitter tests.
            mainDiff.Layout!.LeftOffsetX = 0;
            mainDiff.Layout!.RightOffsetX = 0;
            await Idle();

            // Drag middle splitter right by +110px.
            var splitter = Find("splitDiffSplit");
            double initialLeft = Find("leftCell").BoundingRect.Width;
            var startPos = splitter.BoundingRect.Center;
            await Pointer(RawPointerEventType.Down, startPos, PointerButtons.Left, PointerButtons.Left);
            await Pointer(RawPointerEventType.Move, new Point(startPos.X + 110, startPos.Y), PointerButtons.None, PointerButtons.Left);
            await Pointer(RawPointerEventType.Up, new Point(startPos.X + 110, startPos.Y), PointerButtons.Left, PointerButtons.None);

            double draggedLeft = Find("leftCell").BoundingRect.Width;
            Check(draggedLeft > initialLeft + 80, $"{tag}: dragging middle splitter failed ({initialLeft:F1} -> {draggedLeft:F1})");
            Check(
                Math.Abs(Find("leftHScroll").BoundingRect.Width - draggedLeft) <= 1.5,
                $"{tag}: leftHScroll did not follow dragged splitter ({Find("leftHScroll").BoundingRect.Width:F1} vs {draggedLeft:F1})"
            );
            Check(prefs.DiffSplitRatio is > 0.55, $"{tag}: DiffSplitRatio was not saved ({prefs.DiffSplitRatio})");

            await capture($"split-dragged-{tag}");

            // Cancel path: start drag, move left, then press Escape -> restores draggedLeft.
            var savedRatio = prefs.DiffSplitRatio!.Value;
            var cancelStart = Find("splitDiffSplit").BoundingRect.Center;
            await Pointer(RawPointerEventType.Down, cancelStart, PointerButtons.Left, PointerButtons.Left);
            await Pointer(RawPointerEventType.Move, new Point(cancelStart.X - 90, cancelStart.Y), PointerButtons.None, PointerButtons.Left);
            await Key(PhysicalKey.Escape);
            Check(panelDrag == null, $"{tag}: Escape did not cancel splitter drag");
            Check(Math.Abs(Find("leftCell").BoundingRect.Width - draggedLeft) <= 1.5, $"{tag}: Escape did not restore width");
            Check(Math.Abs(prefs.DiffSplitRatio!.Value - savedRatio) < 0.001, $"{tag}: Escape modified saved ratio");

            // Keyboard ArrowLeft and Home reset.
            Find("splitDiffSplit").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Idle();
            await Key(PhysicalKey.ArrowLeft);
            await Key(PhysicalKey.ArrowLeft);
            await Key(PhysicalKey.ArrowLeft);
            double keyLeft = Find("leftCell").BoundingRect.Width;
            Check(keyLeft < draggedLeft - 20, $"{tag}: keyboard ArrowLeft did not resize splitter ({draggedLeft:F1} -> {keyLeft:F1})");

            await Key(PhysicalKey.Home);
            double resetLeft = Find("leftCell").BoundingRect.Width;
            Check(prefs.DiffSplitRatio == null && Math.Abs(resetLeft - initialLeft) <= 2, $"{tag}: Home did not reset splitter ({resetLeft:F1} vs {initialLeft:F1})");

            // Double-click reset after drag.
            var dblDrag = Find("splitDiffSplit").BoundingRect.Center;
            await Pointer(RawPointerEventType.Down, dblDrag, PointerButtons.Left, PointerButtons.Left);
            await Pointer(RawPointerEventType.Move, new Point(dblDrag.X - 90, dblDrag.Y), PointerButtons.None, PointerButtons.Left);
            await Pointer(RawPointerEventType.Up, new Point(dblDrag.X - 90, dblDrag.Y), PointerButtons.Left, PointerButtons.None);
            Check(prefs.DiffSplitRatio is < 0.45, $"{tag}: drag left did not save ratio");
            var dblPos = Find("splitDiffSplit").BoundingRect.Center;
            await Pointer(RawPointerEventType.Down, dblPos, PointerButtons.Left, PointerButtons.Left, clicks: 2);
            await Pointer(RawPointerEventType.Up, dblPos, PointerButtons.Left, PointerButtons.None, clicks: 2);
            Check(prefs.DiffSplitRatio == null && Math.Abs(Find("leftCell").BoundingRect.Width - initialLeft) <= 2, $"{tag}: double-click did not reset splitter");

            // Inline mode: no wrap + single horizontal scrollbar.
            await click("inlineMode", 0);
            await Idle();
            Check(FindOrDefault("singleHScroll") != null && FindOrDefault("leftHThumb") != null, $"{tag}: inline mode missing horizontal scrollbar");
            Check(FindOrDefault("splitDiffSplit") == null, $"{tag}: inline mode should not render split divider");
            var inlineThumb = Find("leftHThumb").BoundingRect.Center;
            await Pointer(RawPointerEventType.Down, inlineThumb, PointerButtons.Left, PointerButtons.Left);
            await Pointer(RawPointerEventType.Move, new Point(inlineThumb.X + 80, inlineThumb.Y), PointerButtons.None, PointerButtons.Left);
            await Pointer(RawPointerEventType.Up, new Point(inlineThumb.X + 80, inlineThumb.Y), PointerButtons.Left, PointerButtons.None);
            Check(mainDiff.Layout!.LeftOffsetX > 80, $"{tag}: inline thumb drag did not scroll");
            await capture($"inline-scrolled-{tag}");

            // Full file mode: no wrap + single horizontal scrollbar.
            await click("fullMode", 0);
            await Idle();
            Check(FindOrDefault("singleHScroll") != null && FindOrDefault("leftHThumb") != null, $"{tag}: full file mode missing horizontal scrollbar");

            // Return to parallel mode for next window size.
            await click("parallelMode", 0);
            await Idle();
        }

        // Short-line file should hide bottom horizontal scrollbar row.
        await click("changeItem", 1);
        await Idle();
        Check(FindOrDefault("diffScrollRow") == null, "Short-line file should not show bottom horizontal scrollbar row");
        Check(FindOrDefault("splitDiffSplit") != null, "Short-line file in side-by-side mode still has draggable divider");
        await capture("split-short-1080");
    }
}
#endif
