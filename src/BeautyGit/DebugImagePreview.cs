#if DEBUG
using AwAUI.Imaging;

namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckImagePreviewUi(string output, Func<Element, IEnumerable<Element>> walk)
    {
        var repoDir = Path.Combine(output, "Demo");
        if (Directory.Exists(repoDir))
            throw new IOException("请使用新的图片预览测试目录。");
        var source = await Repository.Init(repoDir);
        async Task<string> Git(params string[] args) => (await Runner.Run(repoDir, GitInstallation.Executable, args)).Require().Trim();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await Git("config", "core.hooksPath", Path.Combine(output, "nohooks"));
        await source.SetIdentity("林雨", "demo@example.invalid");

        static byte[] MakePng(int w, int h, Color bg, Color accent, Color bar)
        {
            static byte C(float v) => (byte)Math.Clamp((int)Math.Round(v * 255f), 0, 255);
            using var bmp = new AwAUI.Graphics.Bitmap(new PixelSize(w, h));
            bmp.Clear(bg);
            byte barR = C(bar.R),
                barG = C(bar.G),
                barB = C(bar.B);
            byte accR = C(accent.R),
                accG = C(accent.G),
                accB = C(accent.B);
            for (int y = 0; y < Math.Min(48, h); y++)
            {
                var row = bmp.GetRow(y);
                for (int x = 0; x < w; x++)
                {
                    int o = x * 4;
                    row[o] = barR;
                    row[o + 1] = barG;
                    row[o + 2] = barB;
                    row[o + 3] = 255;
                }
            }
            int bx1 = w / 8,
                bx2 = w * 7 / 8,
                by1 = h / 4,
                by2 = h * 3 / 4;
            for (int y = by1; y < by2; y++)
            {
                var row = bmp.GetRow(y);
                for (int x = bx1; x < bx2; x++)
                {
                    int o = x * 4;
                    row[o] = accR;
                    row[o + 1] = accG;
                    row[o + 2] = accB;
                    row[o + 3] = 255;
                }
            }
            return PngCodec.Encode(bmp);
        }

        void WriteBytes(string rel, byte[] bytes)
        {
            string full = source.WorkPath(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }

        // Initial commit with two images so we can test Modify, Delete, History, and Tree
        WriteBytes("design/modified-card.png", MakePng(640, 400, Color.Parse("#eef3f8"), Color.Parse("#3b82f6"), Color.Parse("#1e293b")));
        WriteBytes("design/deleted-banner.png", MakePng(480, 260, Color.Parse("#fff5f5"), Color.Parse("#ef4444"), Color.Parse("#7f1d1d")));
        await Git("add", "-A");
        await Git("commit", "-m", "chore: 添加初始设计图");

        // Workspace staged changes: Added large screenshot, Modified image, Deleted image, Small 32x32 icon, Corrupted PNG
        WriteBytes("18-分支管理.png", MakePng(1280, 720, Color.Parse("#f8fafc"), Color.Parse("#00a18b"), Color.Parse("#0f172a")));
        WriteBytes("design/modified-card.png", MakePng(800, 480, Color.Parse("#ecfdf5"), Color.Parse("#059669"), Color.Parse("#064e3b")));
        File.Delete(source.WorkPath("design/deleted-banner.png"));
        WriteBytes("icons/tiny-32.png", MakePng(32, 32, Color.Parse("#fef3c7"), Color.Parse("#d97706"), Color.Parse("#78350f")));
        WriteBytes("broken.png", System.Text.Encoding.UTF8.GetBytes("not a real png file\0\0\0"));
        await Git("add", "-A");

        prefs.Avatars = prefs.DetailAvatars = false;
        await Open(repoDir, "work");
        StopWorkspaceWatch();

        long time = Environment.TickCount64;
        async Task Settle()
        {
            for (int pass = 0; pass < 4; pass++)
            {
                for (int i = 0; i < 200 && (busy != "" || tabRead != null || previewRead != null || imageStates.Values.Any(s => s.Loading)); i++)
                    await Task.Delay(25);
                if (error != null)
                    throw new Exception("Image preview UI error: " + error);
                var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Root!.RequestAfterLayout(() => frame.TrySetResult());
                Invalidate();
                await Task.WhenAny(frame.Task, Task.Delay(250));
            }
            for (int i = 0; i < 200 && (busy != "" || tabRead != null || previewRead != null || imageStates.Values.Any(s => s.Loading)); i++)
                await Task.Delay(25);
            await Task.Delay(80);
        }
        Element Find(string css) => walk(Root!.RootElement).First(e => e.HasClass(css));
        Element? TryFind(string css) => walk(Root!.RootElement).FirstOrDefault(e => e.HasClass(css));
        async Task TapElement(Element el)
        {
            var point = el.BoundingRect.Center;
            time += 700;
            foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        type,
                        PointerType.Mouse,
                        1,
                        point,
                        PointerButtons.Left,
                        type == RawPointerEventType.Down ? PointerButtons.Left : PointerButtons.None,
                        KeyModifiers.None,
                        TimeSpan.FromMilliseconds(time += 45),
                        0,
                        0,
                        0,
                        false
                    )
                );
            await Settle();
        }
        async Task Key(PhysicalKey key)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(time += 45)), key.ToString());
            await Settle();
        }
        async Task Capture(string name)
        {
            await Settle();
            using var img = Root!.CaptureSnapshot()!;
            PngCodec.Save(img, Path.Combine(output, name + ".png"));
        }

        foreach (bool compact in new[] { false, true })
        {
            string sz = compact ? "compact" : "normal";
            HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
            await Settle();

            // 1. Added 1280x720 screenshot ("18-分支管理.png")
            var addRow = walk(Root!.RootElement).First(e => e.HasClass("changeItem") && e.AriaLabel == "18-分支管理.png");
            await TapElement(addRow);
            var previewImgs = walk(Root!.RootElement).Where(e => e.HasClass("previewBitmap")).ToArray();
            if (previewImgs.Length != 1)
                throw new Exception($"{sz} added image did not render bitmap");
            var fitRect = previewImgs[0].BoundingRect;
            if (fitRect.Width <= 100 || fitRect.Width >= 1280 || fitRect.Height <= 50)
                throw new Exception($"{sz} added image unexpected fit size: {fitRect}");
            await Capture($"{sz}-added-png");

            // Toggle 100% actual size via mouse click, then back to Fit via keyboard Enter
            await TapElement(Find("imgZoomBtn"));
            var fullRect = Find("previewBitmap").BoundingRect;
            if (Math.Abs(fullRect.Width - 1280) > 2 || Math.Abs(fullRect.Height - 720) > 2)
                throw new Exception($"{sz} 100% actual size mismatch: {fullRect}");
            Find("imgZoomBtn").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Enter);
            var restoredRect = Find("previewBitmap").BoundingRect;
            if (restoredRect.Width >= 1280)
                throw new Exception($"{sz} keyboard Enter did not return to Fit mode");
            File.AppendAllText(Path.Combine(output, "image-ui.log"), $"{sz}-added-and-zoom OK ({fitRect.Width:F0}x{fitRect.Height:F0} -> 1280x720)\n");

            // 2. Modified image (Before + After comparison)
            var modRow = walk(Root!.RootElement).First(e => e.HasClass("changeItem") && e.AriaLabel == "design/modified-card.png");
            await TapElement(modRow);
            var pairImgs = walk(Root!.RootElement).Where(e => e.HasClass("previewBitmap")).ToArray();
            if (pairImgs.Length != 2)
                throw new Exception($"{sz} modified image should show 2 bitmaps side-by-side, got {pairImgs.Length}");
            var stageScroll = Find("imageStage").ScrollController ?? Find("imageStage").GetScrollContainer();
            if (stageScroll != null && stageScroll.MaxOffset.X > 1)
                throw new Exception($"{sz} side-by-side fit mode had horizontal overflow: {stageScroll.MaxOffset}");
            await Capture($"{sz}-modified-side");

            // Switch modes: AfterOnly -> BeforeOnly -> keyboard Back to SideBySide
            await TapElement(Find("imgModeAfter"));
            if (walk(Root!.RootElement).Count(e => e.HasClass("previewBitmap")) != 1)
                throw new Exception($"{sz} AfterOnly did not switch to 1 bitmap");
            await TapElement(Find("imgModeBefore"));
            if (walk(Root!.RootElement).Count(e => e.HasClass("previewBitmap")) != 1)
                throw new Exception($"{sz} BeforeOnly did not switch to 1 bitmap");
            Find("imgModeSide").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Space);
            if (walk(Root!.RootElement).Count(e => e.HasClass("previewBitmap")) != 2)
                throw new Exception($"{sz} keyboard Space did not return to SideBySide");
            File.AppendAllText(Path.Combine(output, "image-ui.log"), $"{sz}-modified-modes OK\n");

            // 3. Deleted image
            var delRow = walk(Root!.RootElement).First(e => e.HasClass("changeItem") && e.AriaLabel == "design/deleted-banner.png");
            await TapElement(delRow);
            if (walk(Root!.RootElement).Count(e => e.HasClass("previewBitmap")) != 1 || TryFind("imgDeleted") == null)
                throw new Exception($"{sz} deleted image preview failed");
            if (!compact)
                await Capture("normal-deleted-png");

            // 4. Tiny 32x32 icon stays exact 32x32 (never upscaled)
            var tinyRow = walk(Root!.RootElement).First(e => e.HasClass("changeItem") && e.AriaLabel == "icons/tiny-32.png");
            await TapElement(tinyRow);
            var tinyRect = Find("previewBitmap").BoundingRect;
            if (Math.Abs(tinyRect.Width - 32) > 1 || Math.Abs(tinyRect.Height - 32) > 1)
                throw new Exception($"{sz} small 32x32 icon was unexpectedly scaled: {tinyRect}");

            // 5. Corrupted PNG degrades gracefully without crashing
            var badRow = walk(Root!.RootElement).First(e => e.HasClass("changeItem") && e.AriaLabel == "broken.png");
            await TapElement(badRow);
            if (walk(Root!.RootElement).Any(e => e.HasClass("previewBitmap")))
                throw new Exception($"{sz} corrupted PNG should not render bitmap");
            File.AppendAllText(Path.Combine(output, "image-ui.log"), $"{sz}-deleted-tiny-broken OK\n");
        }

        // 6. History commit Changes + File Tree preview
        HostWindow!.Resize(new Size(1440, 900));
        await TapElement(walk(Root!.RootElement).First(e => e.HasClass("nav")));
        await Settle();
        await TapElement(Find("inspect1"));
        if (walk(Root!.RootElement).Count(e => e.HasClass("previewBitmap")) != 1)
            throw new Exception("History file changes did not render image");
        await TapElement(Find("inspect2"));
        await Settle();
        if (walk(Root!.RootElement).Count(e => e.HasClass("previewBitmap")) != 1)
            throw new Exception("History file tree did not render image");
        await Capture("normal-history-tree-png");
        File.AppendAllText(Path.Combine(output, "image-ui.log"), "history-changes-and-tree OK\n");
    }
}
#endif
