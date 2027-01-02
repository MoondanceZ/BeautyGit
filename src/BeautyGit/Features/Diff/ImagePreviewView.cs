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
    readonly DiffState editorImage = new();

    ImagePreviewState EnsureImageState(DiffState key, FileVersion version, long extraStamp = 0)
    {
        if (!imageStates.TryGetValue(key, out var state))
        {
            if (imageStates.Count >= 16)
            {
                foreach (var old in imageStates.Keys.Where(k => k != mainDiff && k != treeDiff && k != editorImage).ToArray())
                {
                    imageStates[old].Cancel();
                    imageStates.Remove(old);
                }
            }
            imageStates[key] = state = new();
        }
        var live = version.Tree is null or FileVersion.Index || version.Before?.Tree is null or FileVersion.Index;
        long stamp = live ? HashCode.Combine(ActiveSnapshot?.Watch.Version ?? 0, data?.StagedVersion ?? "", extraStamp) : extraStamp;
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
                    var before =
                        data.Before != null
                            ? DecodeRasterImage(data.Before, $"{source.Root}|{version.Before?.Tree ?? version.Tree}|{version.Before?.Path ?? version.Path}|{stamp}|b")
                            : null;
                    var after = data.After != null ? DecodeRasterImage(data.After, $"{source.Root}|{version.Tree}|{version.Path}|{stamp}|a") : null;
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
            return new(null, 0, 0, data.Size, "", data.Message ?? Strings.CannotReadImage);
        try
        {
            var format = ImageDecoder.DetectFormat(bytes);
            if (format == ImageFormat.Unknown)
                return new(null, 0, 0, data.Size, "", Strings.UnknownImageFormat);
            using var bitmap = format == ImageFormat.Ico ? IcoCodec.Decode(bytes) : ImageDecoder.Decode(bytes, 36_000_000);
            if (bitmap.Width <= 0 || bitmap.Height <= 0)
                return new(null, 0, 0, data.Size, "", Strings.InvalidImageSize);
            // Normalize ICO and BMP to PNG bytes so AwAUI's ImageSource always renders crisply
            // while releasing the temporary native Bitmap immediately.
            var rendered = format is ImageFormat.Ico or ImageFormat.Bmp ? PngCodec.Encode(bitmap) : bytes;
            var label = format switch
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
            return new(null, 0, 0, data.Size, "", Strings.CannotDecodeImage);
        }
    }

    Node ImageZoomToggle()
    {
        var actual = prefs.ImageActualSize;
        var button = Hit("line imgZoomBtn" + (actual ? " modeOn" : ""), () => Update(() => prefs.ImageActualSize = !prefs.ImageActualSize, true), T(actual ? Strings.Fit : "100%"));
        button.AriaLabel = actual ? Strings.FitToWindow : Strings.ActualSize100;
        return button;
    }

    Node? TryImageDiffView(FileVersion version, DiffState state, Change? file, bool history, Div? workToolbar)
    {
        if (!ImageFiles.IsRasterImage(version.Path))
            return null;
        if (state.Original is { Hunks.Length: > 0 })
            return null;
        var img = EnsureImageState(state, version);
        var path = version.Path;
        var hasBoth = version.Before != null && !version.Deleted && !version.Added;
        var hasLoaded = img.Before?.Ready == true || img.After?.Ready == true;

        var zoom =
            file != null
                ? Tool(focusDiff ? RestoreCodeIcon : FocusCodeIcon, focusDiff ? Strings.ExitFocusMode : Strings.ZoomIn, () => Update(() => focusDiff = !focusDiff), "zoomDiff")
            : history ? HistoryZoom()
            : null;
        var copy = file == null ? CopyButton(path, Strings.CopyFilePath) : null;

        Node ModePill(string css, string label, bool active, Action click)
        {
            var btn = Hit("imgModeBtn " + css + (active ? " modeOn" : ""), click, T(label));
            btn.AriaLabel = label;
            return btn;
        }
        var modeSwitch = hasBoth
            ? Box(
                "modes",
                ModePill("imgModeSide", Strings.Split, img.Mode == ImageViewMode.SideBySide, () => Update(() => img.Mode = ImageViewMode.SideBySide)),
                ModePill("imgModeAfter", Strings.New, img.Mode == ImageViewMode.AfterOnly, () => Update(() => img.Mode = ImageViewMode.AfterOnly)),
                ModePill("imgModeBefore", Strings.Old, img.Mode == ImageViewMode.BeforeOnly, () => Update(() => img.Mode = ImageViewMode.BeforeOnly))
            )
            : null;
        var zoomToggle = hasLoaded ? ImageZoomToggle() : null;

        var width = state.Width > 0 ? state.Width : 600;
        var controlsWidth = (hasBoth ? 126 : 0) + (zoomToggle != null ? 66 : 0) + (zoom != null ? 36 : 0) + (copy != null ? 36 : 0);
        var stacked = width - controlsWidth < 220;
        if (stacked && workToolbar != null)
            workToolbar.Class += " stackedHead";

        var badgeText =
            version.Deleted ? Strings.Deleted
            : version.Added ? Strings.Added
            : hasBoth ? Strings.ImagePreviewViewModified
            : Strings.Image;
        var badgeCss =
            version.Deleted ? "imgBadge imgDeleted"
            : version.Added ? "imgBadge imgAdded"
            : "imgBadge imgModified";
        var caption = Path.GetFileName(path);
        var labels =
            history && details != null ? HistoryLabels(details.Files)
            : file != null && data != null ? WorkLabels(data.Changes)
            : null;
        if (labels != null && labels.TryGetValue(path, out var unique))
            caption = unique;
        var nameBudget = Math.Max(90, width - (stacked ? 96 : controlsWidth + 118));
        var fitted = FitLabel(caption, nameBudget, prefs.Fonts.UiSize - 1, 600);

        var heading = Box("line grow diffHeading", FileIcon(path), DiffFileName(path, fitted), Box("line " + badgeCss, T(badgeText)));
        var controls = Box("line diffControls", modeSwitch, modeSwitch != null && zoomToggle != null ? Box("controlDivider") : null, zoomToggle);
        var head = stacked ? Box("compareHead stackedHead", Box("line titleRow", heading, copy, zoom), controls) : Box("compareHead", heading, controls, copy, zoom);
        var headRef = new Ref<Element>();
        head.Ref = headRef;
        Root!.RequestAfterLayout(() =>
        {
            if (!IsMounted || headRef.Current is not { } bar)
                return;
            var measured = (int)bar.BoundingRect.Width;
            if (measured > 0 && Math.Abs(state.Width - measured) > 2)
            {
                state.Width = measured;
                Invalidate();
            }
        });

        return Box("column grow", head, ImageStageBody(img, version, path));
    }

    ImagePreviewState EnsureEditorImageState(LocalEditor file) => EnsureImageState(editorImage, new FileVersion(file.Path, null), file.Revision);

    void ReleaseEditorImage()
    {
        if (imageStates.TryGetValue(editorImage, out var state))
        {
            state.Cancel();
            state.Repository = null;
            state.Version = null;
            state.Before = null;
            state.After = null;
            state.Error = null;
            state.Loading = false;
        }
    }

    ImagePreviewState EnsureTreeImageState(FileVersion version)
    {
        treeDiff ??= new DiffState();
        return EnsureImageState(treeDiff, version);
    }

    Node ImageTreeBody(FileVersion version, ImagePreviewState? state = null)
    {
        var img = state ?? EnsureTreeImageState(version);
        return ImageStageBody(img, version, version.Path);
    }

    Node ImageStageBody(ImagePreviewState img, FileVersion version, string path)
    {
        if (img.Loading)
            return Box("empty grow", Icon(L.LoaderCircle, 20, "actionRing muted"), T(Strings.LoadingImage, "small muted"));
        if (img.Error is { } err)
            return Box("empty grow", Icon(L.Image, 28, "muted"), T(Strings.CannotLoadImage, "medium"), T(err, "small muted wrap"));

        var actualSize = prefs.ImageActualSize;
        var hasBoth = img.Before != null && img.After != null;
        var stageW = img.StageWidth > 0 ? img.StageWidth : 720;
        var stageH = img.StageHeight > 0 ? img.StageHeight : 520;
        var sideBySideImages = hasBoth && img.Mode == ImageViewMode.SideBySide;
        var stackPair = sideBySideImages && stageW < 620;
        var compactStage = panelWindowWidth <= 1250;
        var stagePad = compactStage ? 28 : 40;
        var cardChromeX = compactStage ? 40 : 44;
        var cardChromeY = compactStage ? 72 : 76;
        var pairGap = compactStage ? 12 : 16;

        static (int W, int H, int Percent) FitBox(int imgW, int imgH, int availW, int availH, bool actual)
        {
            if (actual)
                return (imgW, imgH, 100);
            var scale = Math.Min(1.0, Math.Min((double)Math.Max(80, availW) / imgW, (double)Math.Max(80, availH) / imgH));
            return (Math.Max(1, (int)Math.Round(imgW * scale)), Math.Max(1, (int)Math.Round(imgH * scale)), Math.Max(1, (int)Math.Round(scale * 100)));
        }

        Node RenderCard(DecodedImage pic, string role, string? dotCss, int availW, int availH, out int renderedW, out int renderedH, string? extraMeta = null)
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
                renderedW = 200;
                renderedH = 120;
                return Box("column imageCard", headRow, Box("empty", Icon(L.Image, 24, "muted"), T(pic.Message ?? Strings.CannotPreviewImage, "small muted wrap")));
            }
            var (w, h, pct) = FitBox(pic.Width, pic.Height, availW, availH, actualSize);
            renderedW = w;
            renderedH = h;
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
                        pct < 100 || actualSize ? T("·", "tiny muted") : null,
                        pct < 100 || actualSize ? T($"{pct}%", "tiny mono muted") : null
                    )
                    : null;
            return Box("column imageCard", headRow, Box("imageBackdrop", bitmap), meta);
        }

        Node content;
        int contentW,
            contentH;
        if (sideBySideImages)
        {
            var availW = stackPair ? Math.Max(160, stageW - 96) : Math.Max(140, (stageW - 164) / 2);
            var availH = stackPair ? Math.Max(140, (stageH - 152) / 2) : Math.Max(140, stageH - 140);
            var delta = img.Before!.Bytes > 0 && img.After!.Bytes > 0 ? ImageFiles.FormatDelta(img.Before.Bytes, img.After.Bytes) : null;
            var beforeCard = RenderCard(img.Before!, Strings.Before, "beforeDot", availW, availH, out var w1, out var h1);
            var afterCard = RenderCard(img.After!, Strings.After, "afterDot", availW, availH, out var w2, out var h2, delta);
            content = Box("line imagePair" + (stackPair ? " stackedPair" : ""), beforeCard, afterCard);
            if (stackPair)
            {
                contentW = Math.Max(w1, w2) + cardChromeX + 4;
                contentH = h1 + h2 + cardChromeY * 2 + pairGap + 8;
            }
            else
            {
                contentW = w1 + w2 + cardChromeX * 2 + pairGap + 8;
                contentH = Math.Max(h1, h2) + cardChromeY + 4;
            }
        }
        else
        {
            var chosen = img.Mode == ImageViewMode.BeforeOnly && img.Before != null ? img.Before : img.After ?? img.Before;
            if (chosen == null)
                return Box("empty grow", Icon(L.Image, 28, "muted"), T(Strings.NoImageToPreview, "muted"));
            var role =
                version.Deleted ? Strings.DiffViewerBeforeDeletion
                : version.Added ? Strings.AddedImage
                : img.Mode == ImageViewMode.BeforeOnly ? Strings.Before
                : hasBoth ? Strings.After
                : Strings.CurrentVersion;
            var availW = Math.Max(160, stageW - 96);
            var availH = Math.Max(140, stageH - 132);
            content = RenderCard(chosen, role, null, availW, availH, out var w, out var h);
            contentW = w + cardChromeX + 4;
            contentH = h + cardChromeY + 4;
        }

        var overflowX = contentW > stageW - stagePad;
        var overflowY = contentH > stageH - stagePad;
        var stageClass = (overflowX ? " stageStartX" : " stageCenterX") + (overflowY ? " stageStartY" : " stageCenterY") + (actualSize ? " actualStage" : "");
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
