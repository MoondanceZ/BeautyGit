#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class TestImages(byte[] picture) : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(80, ct);
            if (!request.RequestUri!.AbsolutePath.EndsWith(AvatarProvider.Hash("lin@example.invalid")))
                throw new HttpRequestException("Offline fixture");
            var content = new ByteArrayContent(picture);
            content.Headers.ContentType = new("image/png");
            return new(System.Net.HttpStatusCode.OK) { Content = content };
        }
    }

    async Task CheckAvatars(string output, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk, Func<string, int, Task> click, Action<bool, string> check)
    {
        Element[] Rows(string cls) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ToArray();
        Element Find(string cls) => Rows(cls).First();
        var time = Environment.TickCount64;
        async Task Tap(string cls, int index = 0)
        {
            var point = Rows(cls)[index].BoundingRect.Center;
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
            await Task.Delay(190);
            while (busy != "")
                await Task.Delay(50);
        }
        async Task Key(string cls, PhysicalKey key)
        {
            Find(cls).Focus();
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(time += 50)), key.ToString());
            await Task.Delay(180);
        }
        void Days(string value)
        {
            var field = walk(Find("cacheDays")).OfType<InputElement>().Single();
            field.Focus();
            field.SelectAll();
            Root!.Input.DispatchTextInput(value);
        }
        async Task ScrollAppearance(bool bottom)
        {
            var panel = Find("appearance");
            var scroller = panel.ScrollController ?? panel.GetScrollContainer();
            if (scroller != null)
                scroller.JumpTo(0, bottom ? scroller.MaxOffset.Y : 0);
            await Task.Delay(150);
        }
        async Task SettingsView(bool toAvatars = true)
        {
            Settings();
            await Task.Delay(180);
            if (toAvatars)
                await ScrollAppearance(true);
        }
        using var icon = new AwAUI.Graphics.Bitmap(new PixelSize(96, 96), AwAUI.Graphics.PixelFormat.Rgba8888);
        icon.Clear(Color.FromRgb(30, 141, 126));
        var images = new TestImages(AwAUI.Imaging.PngCodec.Encode(icon));
        using var http = new HttpClient(images);
        var directory = Path.Combine(output, "avatars");
        avatarCache = new(directory, DecodePhoto, http);
        await Open(Path.Combine(output, "sample"), "history");
        await Task.Delay(350);
        await click("commitRow", 0);
        for (var i = 0; details == null && i < 60; i++)
            await Task.Delay(50);
        await capture("history");
        var authors = data!.History.Select(r => r.Mail).Distinct().Count();
        check(
            prefs.AvatarSource == AvatarSource.Default && images.Calls == authors && Rows("authorPhoto").Length == 3 && Rows("avatar").Length == data.History.Length + 1,
            "初始列表与提交详情默认从 GitHub 和 Gravatar 加载头像"
        );
        await SettingsView();
        await capture("authors");
        await Tap("avatarStyle");
        await capture("styles");
        check(Math.Abs(Find("avatarStyle").BoundingRect.Width - Find("avatarStyles").BoundingRect.Width) < 1, "样式菜单与输入框等宽");
        await Key("avatarStyle", PhysicalKey.Escape);
        check(InPreferences && dropdown == Dropdown.None, "Esc 仅关闭下拉框");
        await Tap("avatarSource");
        await capture("sources");
        check(Rows("sourceOption").Length == 3 && Rows("sourceOption")[0].HasClass("chosen"), "初次打开已选中默认来源");
        await Tap("sourceOption", 0);
        await capture("default");
        await Tap("avatarStyle");
        await capture("default-styles");
        check(Rows("styleOption").Last().BoundingRect.Bottom <= Find("avatarStyles").BoundingRect.Bottom, "六种样式完整显示");
        await Key("avatarStyle", PhysicalKey.Escape);
        await Tap("avatarStyle");
        await Tap("styleOption", 2);
        await Tap("cachePlus");
        await Tap("avatarSource");
        await Tap("sourceOption", 2);
        check(Rows("cachePlus").Length == 0 && Rows("clearAvatars").Length == 1, "选择仅本地时隐藏缓存时长并保留清除缓存按钮");
        await Tap("avatarCheck");
        await capture("draft");
        await Tap("cancelPrefs");
        await Tap("discardPrefs");
        check(
            prefs.AvatarSource == AvatarSource.Default && prefs.AvatarCacheDays == 13 && prefs.Avatars && images.Calls == authors,
            "取消丢弃来源、显示位置、默认样式和天数，预览不联网"
        );
        HostWindow!.Resize(new Size(1080, 660));
        await Task.Delay(300);
        await SettingsView();
        await capture("compact");
        check(Find("clearAvatars").BoundingRect.Bottom < Find("savePrefs").BoundingRect.Top, "小窗口滚动后可直接清除缓存");
        await Tap("avatarSource");
        await Tap("sourceOption", 1);
        await Tap("savePrefs");
        check(InPreferences && error?.Contains("自定义头像地址") == true, "自定义来源必须填写地址");
        await ScrollAppearance(true);
        var field = walk(Find("avatarUrls")).OfType<InputElement>().Single();
        field.Focus();
        Root!.Input.DispatchTextInput("https://example.invalid/avatar/{sha256}?s={imageSize}");
        await capture("custom");
        await Tap("avatarSource");
        await Tap("sourceOption", 0);
        await ScrollAppearance(true);
        await Tap("avatarStyle");
        check(Rows("styleOption").Length == 6, "提供六种默认头像样式");
        await capture("compact-styles");
        await Tap("styleOption", 5);
        await capture("robot");
        check(dropdown == Dropdown.None, "小窗口可直接选中最后一项 Robohash");
        await Tap("avatarStyle");
        await Tap("styleOption", 1);
        await ScrollAppearance(true);
        await Tap("cachePlus");
        Days("0");
        await Tap("savePrefs");
        check(InPreferences && error?.Contains("365") == true && images.Calls == authors, "非法天数阻止保存和额外请求");
        Days("20");
        await Tap("savePrefs");
        check(InPreferences && toast?.Kind == ToastKind.Success && Rows("prefsChanged").Length == 0, "保存后仍在外观与布局页");
        await Tap("closeToast");
        check(InPreferences && toast == null, "鼠标关闭提示不影响设置页面");
        await Tap("closePrefs");
        await capture("online");
        var saved = Preferences.Load(SettingsPath);
        check(
            saved is { AvatarCacheDays: 20, AvatarSource: AvatarSource.Default, AvatarStyle: AvatarStyle.MonsterId } && images.Calls == 2 * authors,
            "修改默认头像样式后每位作者只重新请求一次"
        );
        var pictures = walk(Root!.RootElement).OfType<ImageElement>().ToArray();
        check(
            pictures.Length == 3 && pictures.All(e => e.LoadState == ImageLoadState.Ready) && Rows("avatar").Length == data.History.Length + 1,
            "列表与详情同时加载图片，离线作者使用本地样式"
        );
        await SettingsView(false);
        await ScrollAppearance(true);
        await Key("avatarCheck", PhysicalKey.Enter);
        await Tap("savePrefs");
        await Tap("closePrefs");
        await capture("details-only");
        check(Rows("avatar").Length == 1 && Rows("largeAvatar").Length == 1, "可只在详情显示");
        await SettingsView(false);
        await ScrollAppearance(true);
        await Tap("avatarCheck");
        await Tap("detailAvatarCheck");
        await Tap("savePrefs");
        await Tap("closePrefs");
        await capture("history-only");
        check(Rows("avatar").Length == data.History.Length && Rows("largeAvatar").Length == 0, "可只在列表显示");
        await SettingsView();
        await Tap("avatarSource");
        await Tap("sourceOption", 2);
        await ScrollAppearance(true);
        await Tap("clearAvatars");
        check(photos.Count == 0 && Directory.GetFiles(directory, "*.avatar").Length == 0, "清除本机图片和内存缓存");
        var before = images.Calls;
        await Tap("savePrefs");
        await Tap("closePrefs");
        check(Rows("authorPhoto").Length == 0 && images.Calls == before && Preferences.Load(SettingsPath).AvatarSource == AvatarSource.None, "手动选择仅本地后保存选择并停止请求");
    }
}
#endif
