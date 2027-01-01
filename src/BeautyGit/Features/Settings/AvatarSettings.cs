namespace BeautyGit;

public sealed partial class MainPage
{
    Node AvatarSection(Preferences form, Action<Action> change, string days, Action<string> setDays, Action clear)
    {
        if (!form.Avatars && !form.DetailAvatars)
        {
            return Box(
                "column appearanceSection avatarSettings",
                T(Strings.AuthorAvatars, "strong"),
                Box("line avatarCollapsed", Icon(L.Info, 14, "muted"), T(Strings.EnableAvatarsAboveToConfigureTheirSource, "small muted grow wrap"))
            );
        }

        static string SourceLabel(AvatarSource source) =>
            source switch
            {
                AvatarSource.Default => Strings.DefaultGitHubAndGravatar,
                AvatarSource.Custom => Strings.Custom,
                _ => Strings.NoneLocalOnly,
            };
        static string StyleLabel(AvatarStyle style) =>
            style switch
            {
                AvatarStyle.MonsterId => Strings.MonsterID,
                AvatarStyle.Wavatar => Strings.Wavatar,
                AvatarStyle.Identicon => Strings.Identicon,
                AvatarStyle.Retro => Strings.Retro,
                AvatarStyle.Robohash => Strings.Robohash,
                _ => Strings.AuthorInitials,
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
        var help = Strings.ByDefaultGitHubOrGravatarUsesThe;
        var variables = Strings.VariablesEmailHashNameEmailImageSize;
        Node Label(string text, string hint) => Box("line", T(text, "small medium"), Hint(hint, Icon(L.Info, 14, "muted")));
        const string example = "lin@example.com";
        static Node Sample(AvatarStyle style) => AuthorBadge(Strings.LinXiao, example, 22, style);

        var sourceButton = DropdownButton(Dropdown.AvatarSource, "avatarSource", SourceLabel(form.AvatarSource), SourceIcon(form.AvatarSource));
        sourceButton.AriaLabel = Strings.AvatarSource;
        var styleButton = DropdownButton(Dropdown.AvatarStyle, "avatarStyle", StyleLabel(form.AvatarStyle), Sample(form.AvatarStyle));
        styleButton.AriaLabel = Strings.FallbackStyle;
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

        void Adjust(int by) => setDays(Math.Clamp((int.TryParse(days, out var n) ? Math.Clamp(n, 1, 365) : 13) + by, 1, 365).ToString());
        var input = Box(
            "line cacheDays",
            Tool(L.Minus, Strings.OneDayLess, () => Adjust(-1), "cacheMinus"),
            Txt("13", days, setDays, "cacheDays"),
            Tool(L.Plus, Strings.OneDayMore, () => Adjust(1), "cachePlus")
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
                    T(Strings.UseTheLocalStyleOnlyNoNetwork, "small muted grow wrap"),
                    Btn(Strings.ClearCache, clear, L.Trash2, "outline clearAvatars")
                )
                : Box(
                    "line avatarCacheBar",
                    T(Strings.CacheDuration, "small medium"),
                    input,
                    T(Strings.Days, "small muted"),
                    T(Strings.OnlineOnly1365Days, "tiny muted grow"),
                    Btn(Strings.ClearCache, clear, L.Trash2, "outline clearAvatars")
                );

        return Box(
            "column appearanceSection avatarSettings",
            T(Strings.AuthorAvatars, "strong"),
            Box(
                "line avatarFields",
                Box("column grow avatarField", Label(Strings.AvatarSource, help), source),
                Box("column grow avatarField", Label(Strings.FallbackStyle, Strings.UsedOfflineOrIfNoPhotoIs), style)
            ),
            form.AvatarSource == AvatarSource.Custom
                ? Box(
                    "column avatarField avatarUrls",
                    Label(Strings.CustomURLs, variables),
                    Txt("https://example.com/avatar/{sha256}?s={imageSize}", form.AvatarUrls, s => change(() => form.AvatarUrls = s), "avatarUrls"),
                    T(Strings.SeparateHTTPSURLsWithSemicolonsUsingOr, "tiny muted wrap")
                )
                : null,
            cacheBar
        );
    }
}
