namespace BeautyGit;

public sealed partial class MainPage
{
    Node AvatarSettings(Preferences form,Action<Action> change,string days,Action<string> setDays,Action clear,bool cleared)
    {
        static string SourceLabel(AvatarSource source)=>source switch{
            AvatarSource.Default=>"默认（GitHub 和 Gravatar）",AvatarSource.Custom=>"自定义",_=>"无（仅本地）"
        };
        static string StyleLabel(AvatarStyle style)=>style switch{
            AvatarStyle.MonsterId=>"小怪兽 · MonsterID",AvatarStyle.Wavatar=>"卡通脸 · Wavatar",
            AvatarStyle.Identicon=>"几何图案 · Identicon",AvatarStyle.Retro=>"像素风 · Retro",
            AvatarStyle.Robohash=>"机器人 · Robohash",_=>"姓名首字 · Author initials"
        };
        static Node SourceIcon(AvatarSource source)=>Icon(source switch{
            AvatarSource.Default=>L.Globe,AvatarSource.Custom=>L.Link, _=>L.User},16,"muted");
        const string help="默认按提交邮箱从 GitHub 或 Gravatar 获取照片。\n自定义按地址顺序查找。选择「无」时不联网。";
        const string variables="可用变量\n{sha256}、{sha1}、{md5}  邮箱哈希\n{name}  姓名    {email}  邮箱    {imageSize}  图片尺寸";
        Node Label(string text,string hint)=>Box("line",T(text,"medium"),Hint(hint,Icon(L.Info,14,"muted")));
        const string example="lin@example.com";
        static Node Sample(AvatarStyle style)=>AuthorBadge("林晓",example,22,style);
        Node Location(string label,string css,bool enabled,Action toggle,Node example)
        {
            var row=Hit("line prefCheck avatarLocation "+css,()=>change(toggle),
                Icon(enabled?L.CircleCheck:L.Circle,17,enabled?"accent":"muted"),T(label,"medium"),Gap(),example);
            row.AriaLabel=label;
            return row;
        }
        Node Author(string name,string address)=>Box("line",
            form.Avatars?AuthorBadge(name,address,22,form.AvatarStyle):null,T(name,"small"));
        var sourceButton=DropdownButton(Dropdown.AvatarSource,"avatarSource",SourceLabel(form.AvatarSource),SourceIcon(form.AvatarSource));
        sourceButton.AriaLabel="头像来源";
        var styleButton=DropdownButton(Dropdown.AvatarStyle,"avatarStyle",StyleLabel(form.AvatarStyle),Sample(form.AvatarStyle));
        styleButton.AriaLabel="默认头像样式";
        AvatarSource[] sources=[AvatarSource.Default,AvatarSource.Custom,AvatarSource.None];
        var source=DropdownField(Dropdown.AvatarSource,sourceButton,()=>ListBox("picker avatarSources",
            sources.Select(value=>DropdownChoice(SourceLabel(value),form.AvatarSource==value,
                ()=>change(()=>form.AvatarSource=value),SourceIcon(value),"sourceOption"))));
        var style=DropdownField(Dropdown.AvatarStyle,styleButton,()=>ListBox("picker avatarStyles",
            Enum.GetValues<AvatarStyle>().Select(value=>DropdownChoice(StyleLabel(value),form.AvatarStyle==value,
                ()=>change(()=>form.AvatarStyle=value),Sample(value),"styleOption"))));
        void Adjust(int by)=>setDays(Math.Clamp((int.TryParse(days,out int n)?Math.Clamp(n,1,365):13)+by,1,365).ToString());
        var input=Box("line cacheDays",Tool(L.Minus,"减少一天",()=>Adjust(-1),"cacheMinus"),
            Txt("13",days,setDays,"cacheDays"),Tool(L.Plus,"增加一天",()=>Adjust(1),"cachePlus"));
        input.OnKeyDown=e=>{
            if(e.IsComposing||e.Key is not ("ArrowUp" or "ArrowDown"))return;
            e.PreventDefault();e.StopPropagation();Adjust(e.Key=="ArrowUp"?1:-1);
        };
        return Box("column grow scroll avatarSettings",
            Box("column avatarSection",
                Box("line",T("显示位置","strong"),Gap(),T("默认样式预览","small muted")),
                Box("column avatarExamples",
                    Location("在提交历史中显示头像","avatarCheck",form.Avatars,()=>form.Avatars=!form.Avatars,
                        Box("line avatarPeople",Author("林晓",example),Author("Ada","ada@example.com"))),
                    Location("在提交详情中显示头像","detailAvatarCheck",form.DetailAvatars,()=>form.DetailAvatars=!form.DetailAvatars,
                        Box("line",form.DetailAvatars?AuthorBadge("林晓",example,40,form.AvatarStyle):null,
                            Box("column",T("林晓","medium"),T(example,"small muted")))))),
            Box("column avatarSection",
                Box("line avatarFields",
                    Box("column grow avatarField",Label("头像来源",help),source),
                    Box("column grow avatarField",Label("默认头像样式","未找到照片或离线时使用。上方示例仅在本地生成。"),style)),
                form.AvatarSource==AvatarSource.Custom?
                    Box("column avatarField avatarUrls",Label("自定义地址",variables),
                        Txt("https://example.com/avatar/{sha256}?s={imageSize}",form.AvatarUrls,
                            s=>change(()=>form.AvatarUrls=s),"avatarUrls"),
                        T("多个 HTTPS 地址用分号分隔，按顺序尝试。使用 {name} 或 {email} 会将姓名或邮箱发送给该服务。","small muted wrap")):
                    Box("line",Icon(L.Info,15,"muted"),T(form.AvatarSource==AvatarSource.None?
                        "只使用本地默认样式。选择「默认」可联网获取作者照片。":
                        "GitHub 匿名邮箱按账号查询，其他邮箱向 Gravatar 发送 SHA-256 哈希。","small muted wrap grow"))),
            Box("column avatarSection avatarStorage",T("图片缓存","strong"),
                Box("line",T("缓存时长","medium"),input,T("天","small muted"),Gap(),
                    Btn("清除头像缓存",clear,L.Trash2,"outline clearAvatars")),
                cleared?Box("line",Icon(L.CircleCheck,15,"accent"),T("已清除头像缓存","small accent")):
                    T("可设置 1 到 365 天，仅用于联网获取的头像。清除缓存会立即生效。","small muted wrap")));
    }
}
