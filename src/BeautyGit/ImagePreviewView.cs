using AwAUI.Imaging;

namespace BeautyGit;

public sealed partial class MainPage
{
    enum ImageViewMode
    {
        SideBySide,
        AfterOnly,
        BeforeOnly,
    }

    sealed record DecodedImage(ImageSource? Source, int Width, int Height, long Bytes, string Format, string? Message)
    {
        public bool Ready => Source != null && Width > 0 && Height > 0;
    }

    sealed class ImagePreviewState
    {
        public Repository? Repository;
        public FileVersion? Version;
        public long Stamp;
        public bool Loading;
        public string? Error;
        public DecodedImage? Before,
            After;
        public ImageViewMode Mode = ImageViewMode.SideBySide;
        public bool ActualSize;
        public int StageWidth,
            StageHeight;
        public CancellationTokenSource? Request;

        public void Cancel()
        {
            var old = Request;
            Request = null;
            if (old != null)
                _ = old.CancelAsync();
        }
    }

    readonly Dictionary<DiffState, ImagePreviewState> imageStates = [];

    ImagePreviewState EnsureImageState(DiffState key, FileVersion version)
    {
        if (!imageStates.TryGetValue(key, out var state))
        {
            if (imageStates.Count >= 16)
            {
                foreach (var old in imageStates.Keys.Where(k => k != mainDiff && k != treeDiff).ToArray())
                {
                    imageStates[old].Cancel();
                    imageStates.Remove(old);
                }
            }
            imageStates[key] = state = new();
        }
        bool live = version.Tree is null or FileVersion.Index || version.Before?.Tree is null or FileVersion.Index;
        long stamp = live ? HashCode.Combine(ActiveSnapshot?.Watch.Version ?? 0, data?.StagedVersion ?? "") : 0;
        if (state.Repository != repo || state.Version != version || state.Stamp != stamp)
        {
            state.Cancel();
            state.Repository = repo;
            state.Version = version;
            state.Stamp = stamp;
            state.Loading = true;
            state.Error = null;
            state.Before = null;
            state.After = null;
            state.Mode = ImageViewMode.SideBySide;
            state.ActualSize = false;
            StartImageLoad(state, repo!, version, stamp);
        }
        return state;
    }

    async void StartImageLoad(ImagePreviewState state, Repository source, FileVersion version, long stamp)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        state.Request = cts;
        var ct = cts.Token;
        bool Current() => IsMounted && !ct.IsCancellationRequested && state.Request == cts && state.Repository == source && state.Version == version && state.Stamp == stamp;
        try
        {
            var pair = await Task.Run(
                async () =>
                {
                    var data = await source.ReadImageDiff(version, ct);
                    ct.ThrowIfCancellationRequested();
                    DecodedImage? before =
                        data.Before != null
                            ? DecodeRasterImage(data.Before, $"{source.Root}|{version.Before?.Tree ?? version.Tree}|{version.Before?.Path ?? version.Path}|{stamp}|b")
                            : null;
                    DecodedImage? after = data.After != null ? DecodeRasterImage(data.After, $"{source.Root}|{version.Tree}|{version.Path}|{stamp}|a") : null;
                    return (before, after);
                },
                ct
            );
            if (!Current())
                return;
            state.Before = pair.before;
            state.After = pair.after;
            state.Loading = false;
            Invalidate();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!Current())
                return;
            state.Error = ex.Message;
            state.Loading = false;
            Invalidate();
        }
        finally
        {
            if (state.Request == cts)
                state.Request = null;
        }
    }

    static DecodedImage DecodeRasterImage(BinaryFileData data, string key)
    {
        if (data.Bytes is not { Length: > 0 } bytes)
            return new(null, 0, 0, data.Size, "", data.Message ?? "无法读取图片。");
        try
        {
            var format = ImageDecoder.DetectFormat(bytes);
            if (format == ImageFormat.Unknown)
                return new(null, 0, 0, data.Size, "", "无法识别的图片格式");
            using var bitmap = format == ImageFormat.Ico ? IcoCodec.Decode(bytes) : ImageDecoder.Decode(bytes, 36_000_000);
            if (bitmap.Width <= 0 || bitmap.Height <= 0)
                return new(null, 0, 0, data.Size, "", "图片尺寸无效");
            // Normalize ICO and BMP to PNG bytes so AwAUI's ImageSource always renders crisply
            // while releasing the temporary native Bitmap immediately.
            byte[] rendered = format is ImageFormat.Ico or ImageFormat.Bmp ? PngCodec.Encode(bitmap) : bytes;
            string label = format switch
            {
                ImageFormat.Png => "PNG",
                ImageFormat.Jpeg => "JPEG",
                ImageFormat.WebP => "WebP",
                ImageFormat.Gif => "GIF",
                ImageFormat.Bmp => "BMP",
                ImageFormat.Ico => "ICO",
                _ => "",
            };
            return new(ImageSource.FromBytes(rendered, key), bitmap.Width, bitmap.Height, data.Size, label, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new(null, 0, 0, data.Size, "", "无法解码此图片文件");
        }
    }

    Node? TryImageDiffView(FileVersion version, DiffState state, Change? file, bool history, Div? workToolbar)
    {
        if (!ImageFiles.IsRasterImage(version.Path))
            return null;
        if (state.Original is { Hunks.Length: > 0 })
            return null;
        var img = EnsureImageState(state, version);
        string path = version.Path;
        bool hasBoth = version.Before != null && !version.Deleted && !version.Added;
        bool hasLoaded = img.Before?.Ready == true || img.After?.Ready == true;

        var zoom =
            file != null ? Tool(focusDiff ? RestoreCodeIcon : FocusCodeIcon, focusDiff ? "退出专注模式" : "放大预览", () => Update(() => focusDiff = !focusDiff), "zoomDiff")
            : history ? HistoryZoom()
            : null;
        var copy = file == null ? CopyButton(path, "复制文件路径") : null;

        Node ModePill(string css, string label, bool active, Action click)
        {
            var btn = Hit("imgModeBtn " + css + (active ? " modeOn" : ""), click, T(label));
            btn.AriaLabel = label;
            return btn;
        }
        var modeSwitch = hasBoth
            ? Box(
                "modes",
                ModePill("imgModeSide", "并排", img.Mode == ImageViewMode.SideBySide, () => Update(() => img.Mode = ImageViewMode.SideBySide)),
                ModePill("imgModeAfter", "新版", img.Mode == ImageViewMode.AfterOnly, () => Update(() => img.Mode = ImageViewMode.AfterOnly)),
                ModePill("imgModeBefore", "旧版", img.Mode == ImageViewMode.BeforeOnly, () => Update(() => img.Mode = ImageViewMode.BeforeOnly))
            )
            : null;
        var zoomToggle = hasLoaded
            ? Hit("line imgZoomBtn" + (img.ActualSize ? " modeOn" : ""), () => Update(() => img.ActualSize = !img.ActualSize), T(img.ActualSize ? "适应窗口" : "100%"))
            : null;
        if (zoomToggle != null)
            zoomToggle.AriaLabel = img.ActualSize ? "适应窗口大小" : "查看原始尺寸 (100%)";

        int width = state.Width > 0 ? state.Width : 600;
        int controlsWidth = (hasBoth ? 126 : 0) + (zoomToggle != null ? 66 : 0) + (zoom != null ? 36 : 0) + (copy != null ? 36 : 0);
        bool stacked = width - controlsWidth < 220;
        if (stacked && workToolbar != null)
            workToolbar.Class += " stackedHead";

        string badgeText =
            version.Deleted ? "已删除"
            : version.Added ? "新增"
            : hasBoth ? "已修改"
            : "图片";
        string badgeCss =
            version.Deleted ? "imgBadge imgDeleted"
            : version.Added ? "imgBadge imgAdded"
            : "imgBadge imgModified";
        string caption = Path.GetFileName(path);
        var labels =
            history && details != null ? HistoryLabels(details.Files)
            : file != null && data != null ? WorkLabels(data.Changes)
            : null;
        if (labels != null && labels.TryGetValue(path, out var unique))
            caption = unique;
        int nameBudget = Math.Max(90, width - (stacked ? 96 : controlsWidth + 118));
        string fitted = FitLabel(caption, nameBudget, prefs.Fonts.UiSize - 1, 600);

        var heading = Box("line grow diffHeading", FileIcon(path), Hint(path, T(fitted, "small strong diffName")), Box("line " + badgeCss, T(badgeText)));
        var controls = Box("line diffControls", modeSwitch, modeSwitch != null && zoomToggle != null ? Box("controlDivider") : null, zoomToggle);
        var head = stacked ? Box("compareHead stackedHead", Box("line titleRow", heading, copy, zoom), controls) : Box("compareHead", heading, controls, copy, zoom);
        var headRef = new Ref<Element>();
        head.Ref = headRef;
        Root!.RequestAfterLayout(() =>
        {
            if (!IsMounted || headRef.Current is not { } bar)
                return;
            int measured = (int)bar.BoundingRect.Width;
            if (measured > 0 && Math.Abs(state.Width - measured) > 2)
            {
                state.Width = measured;
                Invalidate();
            }
        });

        return Box("column grow", head, ImageStageBody(img, version, path));
    }

    Node ImageTreeBody(FileVersion version)
    {
        treeDiff ??= new DiffState();
        var img = EnsureImageState(treeDiff, version);
        return ImageStageBody(img, version, version.Path);
    }

    Node ImageStageBody(ImagePreviewState img, FileVersion version, string path)
    {
        if (img.Loading)
            return Box("empty grow", Icon(L.LoaderCircle, 20, "actionRing muted"), T("正在加载图片", "small muted"));
        if (img.Error is { } err)
            return Box("empty grow", Icon(L.Image, 28, "muted"), T("无法加载图片", "medium"), T(err, "small muted wrap"));

        bool hasBoth = img.Before != null && img.After != null;
        int stageW = img.StageWidth > 0 ? img.StageWidth : 720;
        int stageH = img.StageHeight > 0 ? img.StageHeight : 520;
        bool sideBySideImages = hasBoth && img.Mode == ImageViewMode.SideBySide;
        bool stackPair = sideBySideImages && stageW < 620;

        static (int W, int H, int Percent) FitBox(int imgW, int imgH, int availW, int availH, bool actual)
        {
            if (actual)
                return (imgW, imgH, 100);
            double scale = Math.Min(1.0, Math.Min((double)Math.Max(80, availW) / imgW, (double)Math.Max(80, availH) / imgH));
            return (Math.Max(1, (int)Math.Round(imgW * scale)), Math.Max(1, (int)Math.Round(imgH * scale)), Math.Max(1, (int)Math.Round(scale * 100)));
        }

        Node RenderCard(DecodedImage pic, string role, string? dotCss, int availW, int availH, string? extraMeta = null)
        {
            var headRow =
                dotCss != null
                    ? Box(
                        "line imageCardHead",
                        Box("imageDot " + dotCss),
                        T(role, "small strong"),
                        Gap(),
                        pic.Ready ? T($"{pic.Width} × {pic.Height}", "tiny mono muted") : null,
                        pic.Bytes > 0 ? T(ImageFiles.FormatBytes(pic.Bytes), "tiny muted") : null,
                        extraMeta != null ? T(extraMeta, "tiny mono imageDelta") : null
                    )
                    : null;
            if (!pic.Ready)
            {
                return Box("column imageCard", headRow, Box("empty", Icon(L.Image, 24, "muted"), T(pic.Message ?? "无法预览图片", "small muted wrap")));
            }
            var (w, h, pct) = FitBox(pic.Width, pic.Height, availW, availH, img.ActualSize);
            var bitmap = new Image
            {
                Source = pic.Source!,
                Alt = Path.GetFileName(path),
                Width = w,
                Height = h,
                Class = "previewBitmap",
            };
            var meta =
                dotCss == null
                    ? Box(
                        "line imageMetaBar",
                        T(role, "tiny medium muted"),
                        T("·", "tiny muted"),
                        T($"{pic.Width} × {pic.Height}", "tiny mono muted"),
                        T("·", "tiny muted"),
                        T(ImageFiles.FormatBytes(pic.Bytes), "tiny muted"),
                        pic.Format.Length > 0 ? T("·", "tiny muted") : null,
                        pic.Format.Length > 0 ? T(pic.Format, "tiny mono muted") : null,
                        pct < 100 || img.ActualSize ? T("·", "tiny muted") : null,
                        pct < 100 || img.ActualSize ? T($"{pct}%", "tiny mono muted") : null
                    )
                    : null;
            return Box("column imageCard", headRow, Box("imageBackdrop", bitmap), meta);
        }

        Node content;
        if (sideBySideImages)
        {
            int availW = stackPair ? Math.Max(160, stageW - 96) : Math.Max(140, (stageW - 164) / 2);
            int availH = stackPair ? Math.Max(140, (stageH - 152) / 2) : Math.Max(140, stageH - 140);
            string? delta = img.Before!.Bytes > 0 && img.After!.Bytes > 0 ? ImageFiles.FormatDelta(img.Before.Bytes, img.After.Bytes) : null;
            content = Box(
                "line imagePair" + (stackPair ? " stackedPair" : ""),
                RenderCard(img.Before!, "修改前", "beforeDot", availW, availH),
                RenderCard(img.After!, "修改后", "afterDot", availW, availH, delta)
            );
        }
        else
        {
            var chosen = img.Mode == ImageViewMode.BeforeOnly && img.Before != null ? img.Before : img.After ?? img.Before;
            if (chosen == null)
                return Box("empty grow", Icon(L.Image, 28, "muted"), T("没有可预览的图片内容", "muted"));
            string role =
                version.Deleted ? "删除前"
                : version.Added ? "新增图片"
                : img.Mode == ImageViewMode.BeforeOnly ? "修改前"
                : hasBoth ? "修改后"
                : "当前版本";
            int availW = Math.Max(160, stageW - 96);
            int availH = Math.Max(140, stageH - 132);
            content = RenderCard(chosen, role, null, availW, availH);
        }

        string stageClass =
            img.ActualSize ? " actualStage"
            : stackPair ? " stackedStage"
            : " centeredStage";
        var stage = Box("column imageStage" + stageClass, content);
        var stageRef = new Ref<Element>();
        stage.Ref = stageRef;
        Root!.RequestAfterLayout(() =>
        {
            if (!IsMounted || stageRef.Current is not { } area)
                return;
            int w = (int)area.BoundingRect.Width,
                h = (int)area.BoundingRect.Height;
            if (w > 0 && h > 0 && (Math.Abs(img.StageWidth - w) > 4 || Math.Abs(img.StageHeight - h) > 4))
            {
                img.StageWidth = w;
                img.StageHeight = h;
                Invalidate();
            }
        });
        return stage;
    }
}
