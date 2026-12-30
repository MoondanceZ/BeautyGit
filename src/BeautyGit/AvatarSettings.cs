namespace BeautyGit;

public sealed partial class MainPage
{
    Node AvatarSection(Preferences form, Action<Action> change, string days, Action<string> setDays, Action clear)
    {
        if (!form.Avatars && !form.DetailAvatars)
        {
            return Box(
                "column appearanceSection avatarSettings",
                T("作者头像", "strong"),
                Box("line avatarCollapsed", Icon(L.Info, 14, "muted"), T("已在上方关闭所有头像显示位置，开启后可配置头像来源、默认样式与缓存。", "small muted grow wrap"))
            );
        }

        static string SourceLabel(AvatarSource source) =>
            source switch
            {
                AvatarSource.Default => "默认（GitHub 和 Gravatar）",
                AvatarSource.Custom => "自定义",
                _ => "无（仅本地）",
            };
        static string StyleLabel(AvatarStyle style) =>
            style switch
            {
                AvatarStyle.MonsterId => "小怪兽 · MonsterID",
                AvatarStyle.Wavatar => "卡通脸 · Wavatar",
                AvatarStyle.Identicon => "几何图案 · Identicon",
                AvatarStyle.Retro => "像素风 · Retro",
                AvatarStyle.Robohash => "机器人 · Robohash",
                _ => "姓名首字 · Author initials",
            };
        static Node SourceIcon(AvatarSource source) =>
            Icon(
                source switch
                {
                    AvatarSource.Default => L.Globe,
                    AvatarSource.Custom => L.Link,
                    _ => L.User,
                },
                15,
                "muted"
            );
        const string help = "默认按提交邮箱从 GitHub 或 Gravatar 获取照片。\n自定义按地址顺序查找。选择「无」时不联网。";
        const string variables = "可用变量\n{sha256}、{sha1}、{md5}  邮箱哈希\n{name}  姓名    {email}  邮箱    {imageSize}  图片尺寸";
        Node Label(string text, string hint) => Box("line", T(text, "small medium"), Hint(hint, Icon(L.Info, 14, "muted")));
        const string example = "lin@example.com";
        static Node Sample(AvatarStyle style) => AuthorBadge("林晓", example, 22, style);

        var sourceButton = DropdownButton(Dropdown.AvatarSource, "avatarSource", SourceLabel(form.AvatarSource), SourceIcon(form.AvatarSource));
        sourceButton.AriaLabel = "头像来源";
        var styleButton = DropdownButton(Dropdown.AvatarStyle, "avatarStyle", StyleLabel(form.AvatarStyle), Sample(form.AvatarStyle));
        styleButton.AriaLabel = "默认头像样式";
        AvatarSource[] sources = [AvatarSource.Default, AvatarSource.Custom, AvatarSource.None];
        var source = DropdownField(Dropdown.AvatarSource, sourceButton, () =>
            ListBox(
                "picker avatarSources",
                sources.Select(value =>
                    DropdownChoice(SourceLabel(value), form.AvatarSource == value, () => change(() => form.AvatarSource = value), SourceIcon(value), "sourceOption")
                )
            )
        );
        var style = DropdownField(Dropdown.AvatarStyle, styleButton, () =>
            ListBox(
                "picker avatarStyles",
                Enum.GetValues<AvatarStyle>()
                    .Select(value => DropdownChoice(StyleLabel(value), form.AvatarStyle == value, () => change(() => form.AvatarStyle = value), Sample(value), "styleOption"))
            )
        );

        void Adjust(int by) => setDays(Math.Clamp((int.TryParse(days, out int n) ? Math.Clamp(n, 1, 365) : 13) + by, 1, 365).ToString());
        var input = Box(
            "line cacheDays",
            Tool(L.Minus, "减少一天", () => Adjust(-1), "cacheMinus"),
            Txt("13", days, setDays, "cacheDays"),
            Tool(L.Plus, "增加一天", () => Adjust(1), "cachePlus")
        );
        input.OnKeyDown = e =>
        {
            if (e.IsComposing || e.Key is not ("ArrowUp" or "ArrowDown"))
                return;
            e.PreventDefault();
            e.StopPropagation();
            Adjust(e.Key == "ArrowUp" ? 1 : -1);
        };

        var cacheBar =
            form.AvatarSource == AvatarSource.None
                ? Box(
                    "line avatarCacheBar",
                    Icon(L.Info, 14, "muted"),
                    T("仅使用本地默认样式，不联网请求照片。", "small muted grow wrap"),
                    Btn("清除头像缓存", clear, L.Trash2, "outline clearAvatars")
                )
                : Box(
                    "line avatarCacheBar",
                    T("缓存时长", "small medium"),
                    input,
                    T("天", "small muted"),
                    T("· 仅联网头像，1–365 天", "tiny muted grow"),
                    Btn("清除头像缓存", clear, L.Trash2, "outline clearAvatars")
                );

        return Box(
            "column appearanceSection avatarSettings",
            T("作者头像", "strong"),
            Box(
                "line avatarFields",
                Box("column grow avatarField", Label("头像来源", help), source),
                Box("column grow avatarField", Label("默认头像样式", "未找到照片或离线时使用。上方预览仅在本地生成。"), style)
            ),
            form.AvatarSource == AvatarSource.Custom
                ? Box(
                    "column avatarField avatarUrls",
                    Label("自定义地址", variables),
                    Txt("https://example.com/avatar/{sha256}?s={imageSize}", form.AvatarUrls, s => change(() => form.AvatarUrls = s), "avatarUrls"),
                    T("多个 HTTPS 地址用分号分隔，按顺序尝试。使用 {name} 或 {email} 会将姓名或邮箱发送给该服务。", "tiny muted wrap")
                )
                : null,
            cacheBar
        );
    }
}
