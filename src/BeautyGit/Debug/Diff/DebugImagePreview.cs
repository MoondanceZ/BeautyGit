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
            for (var y = 0; y < Math.Min(48, h); y++)
            {
                var row = bmp.GetRow(y);
                for (var x = 0; x < w; x++)
                {
                    var o = x * 4;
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
            for (var y = by1; y < by2; y++)
            {
                var row = bmp.GetRow(y);
                for (var x = bx1; x < bx2; x++)
                {
                    var o = x * 4;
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
            var full = source.WorkPath(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }

        // Initial commit with two images + nested WebP assets so we can test Modify, Delete, History, and File Tree
        var webpLossless = Convert.FromBase64String("UklGRh4AAABXRUJQVlA4TBEAAAAvAAAAAAfQ//73v/+BiOh/AAA=");
        var webpLossy = Convert.FromBase64String("UklGRiQAAABXRUJQVlA4IBgAAAAwAQCdASoBAAEAAwA0JaQAA3AA/vuUAAA=");
        WriteBytes("design/modified-card.png", MakePng(640, 400, Color.Parse("#eef3f8"), Color.Parse("#3b82f6"), Color.Parse("#1e293b")));
        WriteBytes("design/deleted-banner.png", MakePng(480, 260, Color.Parse("#fff5f5"), Color.Parse("#ef4444"), Color.Parse("#7f1d1d")));
        WriteBytes("public/template-library/sample-lossless.webp", webpLossless);
        WriteBytes("public/template-library/sample-lossy.webp", webpLossy);
        await Git("add", "-A");
        await Git("commit", "-m", "chore: 添加初始设计图");

        // Workspace staged changes: Added large screenshot, Tall portrait, Modified image, Deleted image, Small 32x32 icon, Corrupted PNG & WebP
        WriteBytes("18-分支管理.png", MakePng(1280, 720, Color.Parse("#f8fafc"), Color.Parse("#00a18b"), Color.Parse("#0f172a")));
        WriteBytes("19-portrait-tall.png", MakePng(360, 960, Color.Parse("#fdf2f8"), Color.Parse("#ec4899"), Color.Parse("#831843")));
        WriteBytes("design/modified-card.png", MakePng(800, 480, Color.Parse("#ecfdf5"), Color.Parse("#059669"), Color.Parse("#064e3b")));
        File.Delete(source.WorkPath("design/deleted-banner.png"));
        WriteBytes("icons/tiny-32.png", MakePng(32, 32, Color.Parse("#fef3c7"), Color.Parse("#d97706"), Color.Parse("#78350f")));
        WriteBytes("broken.png", System.Text.Encoding.UTF8.GetBytes("not a real png file\0\0\0"));
        WriteBytes("broken.webp", System.Text.Encoding.UTF8.GetBytes("not a real webp file\0\0\0"));
        await Git("add", "-A");

        prefs.Avatars = prefs.DetailAvatars = false;
        await Open(repoDir, "work");
        StopWorkspaceWatch();

        var time = Environment.TickCount64;
        async Task Settle()
        {
            for (var pass = 0; pass < 4; pass++)
            {
                for (var i = 0; i < 200 && (busy != "" || tabRead != null || previewRead != null || imageStates.Values.Any(s => s.Loading)); i++)
                    await Task.Delay(25);
                if (error != null)
                    throw new Exception("Image preview UI error: " + error);
                var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Root!.RequestAfterLayout(() => frame.TrySetResult());
                Invalidate();
                await Task.WhenAny(frame.Task, Task.Delay(250));
            }
            for (var i = 0; i < 200 && (busy != "" || tabRead != null || previewRead != null || imageStates.Values.Any(s => s.Loading)); i++)
                await Task.Delay(25);
            await Task.Delay(80);
        }
        Element Find(string css) => walk(Root!.RootElement).First(e => e.HasClass(css));
        Element? TryFind(string css) => walk(Root!.RootElement).FirstOrDefault(e => e.HasClass(css));
        async Task TapElement(Element el)
        {
            var container = el.GetScrollContainer();
            if (container != null && container.Element is { } viewport)
            {
                var rect = el.BoundingRect;
                var box = viewport.BoundingRect;
                if (rect.Bottom > box.Bottom || rect.Top < box.Top)
                {
                    container.JumpTo(container.OffsetX, Math.Clamp(container.OffsetY + rect.Center.Y - box.Center.Y, 0, container.MaxOffset.Y));
                    await Settle();
                }
            }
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

        foreach (var compact in new[] { false, true })
        {
            var sz = compact ? "compact" : "normal";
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

            // Toggle 100% actual size via mouse click — verify it persists across switching to tall portrait image and centers portrait horizontally!
            await TapElement(Find("imgZoomBtn"));
            var fullRect = Find("previewBitmap").BoundingRect;
            if (Math.Abs(fullRect.Width - 1280) > 2 || Math.Abs(fullRect.Height - 720) > 2)
                throw new Exception($"{sz} 100% actual size mismatch: {fullRect}");
            if (!prefs.ImageActualSize || !Preferences.Load(SettingsPath).ImageActualSize)
                throw new Exception($"{sz} ImageActualSize preference was not persisted");

            var portraitRow = walk(Root!.RootElement).First(e => e.HasClass("changeItem") && e.AriaLabel == "19-portrait-tall.png");
            await TapElement(portraitRow);
            var portraitRect = Find("previewBitmap").BoundingRect;
            var stageRect = Find("imageStage").BoundingRect;
            if (!prefs.ImageActualSize || Math.Abs(portraitRect.Width - 360) > 2 || Math.Abs(portraitRect.Height - 960) > 2)
                throw new Exception($"{sz} switching images reset 100% zoom mode: actual={prefs.ImageActualSize}, rect={portraitRect}");
            var portraitCenterOffset = Math.Abs(portraitRect.Center.X - stageRect.Center.X);
            if (portraitCenterOffset > 20)
                throw new Exception($"{sz} tall portrait image at 100% was not horizontally centered: pic={portraitRect}, stage={stageRect}, dx={portraitCenterOffset:F1}");
            if (!compact)
                await Capture("normal-portrait-100pct");

            // Return to 18-分支管理.png and return to Fit via keyboard Enter
            await TapElement(walk(Root!.RootElement).First(e => e.HasClass("changeItem") && e.AriaLabel == "18-分支管理.png"));
            Find("imgZoomBtn").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Enter);
            var restoredRect = Find("previewBitmap").BoundingRect;
            if (prefs.ImageActualSize || restoredRect.Width >= 1280)
                throw new Exception($"{sz} keyboard Enter did not return to Fit mode");
            File.AppendAllText(
                Path.Combine(output, "image-ui.log"),
                $"{sz}-added-zoom-persist-and-portrait-center OK ({fitRect.Width:F0}x{fitRect.Height:F0} -> 1280x720, portrait dx={portraitCenterOffset:F1})\n"
            );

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

        // 7. Working-tree File Tree (nav-files) image preview for PNG, WebP (lossless/lossy) & corrupted WebP
        async Task WaitExplorerReady()
        {
            var tree = explorers[source.Root];
            for (var i = 0; i < 100 && tree.Loading != null; i++)
                await Task.Delay(30);
            await Settle();
        }
        async Task TapExplorer(string path)
        {
            for (var i = 0; i < 60; i++)
            {
                var row = walk(Root!.RootElement).FirstOrDefault(e => e.HasClass("explorerItem") && e.AriaLabel == path);
                if (row != null)
                {
                    await TapElement(row);
                    await WaitExplorerReady();
                    return;
                }
                await Task.Delay(40);
            }
            throw new Exception("Missing explorer item: " + path);
        }

        await TapElement(Find("nav-files"));
        await WaitExplorerReady();
        await TapExplorer("public");
        await TapExplorer("public/template-library");

        foreach (var compact in new[] { false, true })
        {
            var sz = compact ? "compact" : "normal";
            HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
            await Settle();

            // 7a. Lossless WebP in nested File Tree folder
            await TapExplorer("public/template-library/sample-lossless.webp");
            if (TryFind("editorWarning") != null)
                throw new Exception($"{sz} file tree WebP unexpectedly showed editorWarning");
            if (walk(Root!.RootElement).Count(e => e.HasClass("previewBitmap")) != 1)
                throw new Exception($"{sz} file tree lossless WebP did not render previewBitmap");
            await Capture($"{sz}-explorer-webp");

            // 7b. Lossy WebP in nested File Tree folder
            await TapExplorer("public/template-library/sample-lossy.webp");
            if (TryFind("editorWarning") != null || walk(Root!.RootElement).Count(e => e.HasClass("previewBitmap")) != 1)
                throw new Exception($"{sz} file tree lossy WebP did not render previewBitmap");

            // 7c. Large 1280x720 PNG in File Tree + 100% mouse toggle persists to portrait-tall.png (centered!) + keyboard Enter Fit toggle
            await TapExplorer("18-分支管理.png");
            var explorerFit = Find("previewBitmap").BoundingRect;
            if (explorerFit.Width <= 100 || explorerFit.Width >= 1280 || explorerFit.Height <= 50)
                throw new Exception($"{sz} file tree PNG unexpected fit size: {explorerFit}");
            await Capture($"{sz}-explorer-png");
            await TapElement(Find("imgZoomBtn"));
            var explorerFull = Find("previewBitmap").BoundingRect;
            if (Math.Abs(explorerFull.Width - 1280) > 2 || Math.Abs(explorerFull.Height - 720) > 2)
                throw new Exception($"{sz} file tree 100% actual size mismatch: {explorerFull}");
            await TapExplorer("19-portrait-tall.png");
            var expPortraitRect = Find("previewBitmap").BoundingRect;
            var expStageRect = Find("imageStage").BoundingRect;
            if (!prefs.ImageActualSize || Math.Abs(expPortraitRect.Width - 360) > 2 || Math.Abs(expPortraitRect.Height - 960) > 2)
                throw new Exception($"{sz} file tree switching images reset 100% mode: {expPortraitRect}");
            if (Math.Abs(expPortraitRect.Center.X - expStageRect.Center.X) > 20)
                throw new Exception($"{sz} file tree portrait at 100% not centered: pic={expPortraitRect}, stage={expStageRect}");
            Find("imgZoomBtn").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Enter);
            if (prefs.ImageActualSize || Find("previewBitmap").BoundingRect.Height >= 960)
                throw new Exception($"{sz} file tree keyboard Enter did not restore Fit mode");

            // 7d. Corrupted WebP degrades cleanly without text-encoding editorWarning, and offers Reload
            await TapExplorer("broken.webp");
            if (TryFind("editorWarning") != null || walk(Root!.RootElement).Any(e => e.HasClass("previewBitmap")) || TryFind("reloadDocument") == null)
                throw new Exception($"{sz} file tree corrupted WebP did not degrade cleanly");

            // 7e. Back button cleanly closes image preview
            await TapElement(Find("editorBack"));
            if (editor != null || TryFind("documentPane") != null)
                throw new Exception($"{sz} file tree Back button did not close image preview");
            File.AppendAllText(Path.Combine(output, "image-ui.log"), $"{sz}-explorer-images OK\n");
        }
    }
}
#endif
