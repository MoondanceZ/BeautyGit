namespace BeautyGit;

public sealed partial class MainPage
{
    static string Resource(string name)
    {
        using var stream=typeof(MainPage).Assembly.GetManifestResourceStream(name)!;
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd();
    }
    static readonly Dictionary<string,SvgDocument> Art=[];
    static SvgDocument Graphic(string name)
    {
        if(!Art.TryGetValue(name,out var svg))
            Art[name]=svg=SvgDocument.Parse(Resource("Icons."+name));
        return svg;
    }
    static Node Icon(SvgDocument doc,int size=16,string css="")=>new Icon(doc){Size=size+"px",Class=css};
    static Node Logo(string id,int size=18)=>Icon(Graphic(id),size);
    static Text T(string s,string css="")=>new(s){Class=css};
    static Div Box(string css,params Node?[] children)=>new(){Class=css,Children=[..children.OfType<Node>()]};
    static Div ListBox(string css,IEnumerable<Node> items)=>new(){Class=css,Children=[..items]};
    static Node Gap()=>Box("grow");
    static Div Hit(string css,Action click,params Node?[] nodes)=>new(){
        Class=css,Children=[..nodes.OfType<Node>()],TabIndex=0,
        OnClick=e=>{e.StopPropagation();click();},
        OnKeyDown=e=>{if(e.Key=="Enter"||e.Key==" "){e.StopPropagation();click();}}
    };
    static Node Hint(string title,Node child)=>new AwAUI.Controls.ToolTip{Content=title,ShowDelay=400,Children=[child is ElementNode?child:Box("line",child)]};
    static Node Tool(SvgDocument icon,string name,Action click,string css="")
    {
        var button=Hit("tool "+css,click,Icon(icon,16));
        button.AriaLabel=name;
        return Hint(name,button);
    }
    static Node LabeledTool(SvgDocument icon,string label,Action click,string css="",string? hint=null)
    {
        var button=Hit("btn flat labeledTool "+css,click,Icon(icon,15),T(label));
        button.AriaLabel=hint??label;
        return hint==null?button:Hint(hint,button);
    }
    static Node Btn(string name,Action click,SvgDocument? icon=null,string css="outline")=>
        Hit("btn "+css,click,icon==null?null:Icon(icon,16),T(name));
    static Node Txt(string placeholder,string value,Action<string> edit,string key,bool multi=false,bool secret=false)
    {
        if(multi)return new TextArea{Key=key,Class="edit multi",Value=value,Placeholder=placeholder,OnInput=e=>edit(e.Value)};
        return new Input{Key=key,Class="edit",InputType=secret?"password":"text",IsSensitive=secret,Value=value,Placeholder=placeholder,OnInput=e=>edit(e.Value)};
    }
    static Div Search(string label,string value,Action<string> edit,string key)=>
        Box("find",Icon(L.Search,15),new Input{Class="searchInput",Key=key,Placeholder=label,Value=value,OnInput=e=>edit(e.Value)},
            value.Length>0?Hit("clear",()=>edit(""),Icon(L.X,13)):null);
    static string Shorten(string s,int n)=>s.Length<=n?s:s[..(n-1)]+"…";
    static string Since(DateTime when)
    {
        var t=DateTime.Now-when;
        return t.TotalMinutes<1?"刚刚":t.TotalHours<1?$"{(int)t.TotalMinutes} 分钟前":
            t.TotalDays<1?$"{(int)t.TotalHours} 小时前":when.ToString("MM-dd HH:mm");
    }
}

