namespace BeautyGit;

public sealed partial class MainPage
{
    bool sideBySide,focusDiff;
    sealed class DiffState
    {
        public Repository? Repository;
        public FileVersion? Version;
        public string? Source;
        public PatchView? Patch;
        public ScrollController Scroll=new(){ScrollAnchoring=false};
        public FullFile? Full;
        public ScrollController ActiveScroll=>Full?.Scroll??Scroll;
        public int Current=-1;
        public bool JumpPending;
        public readonly List<int> ChangeRows=[];
        public int Limit=400;
        public readonly HashSet<int> Collapsed=[];
    }
    sealed class FullFile(FilePreview preview,double diffOffset)
    {
        public readonly ScrollController Scroll=new(){ScrollAnchoring=false};
        public bool Navigated;
        public readonly double DiffOffset=diffOffset;
        public readonly string? Message=preview.Message;
        public readonly string[] Lines=SplitLines(preview.Text);
        public int Limit=400;

        static string[] SplitLines(string text)
        {
            if(text.Length==0)return [];
            text=text.Replace("\r\n","\n").Replace('\r','\n');
            return (text.EndsWith('\n')?text[..^1]:text).Split('\n');
        }
    }
    DiffState mainDiff=new();
    static readonly SvgDocument InlineIcon=SvgDocument.Parse("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><rect x="3" y="3" width="18" height="18" rx="3" fill="none" stroke="currentColor" stroke-width="1.7"/><path d="M3 12H21" stroke="currentColor" stroke-width="1.7"/></svg>""");
    static readonly SvgDocument SplitIcon=SvgDocument.Parse("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><rect x="3" y="3" width="18" height="18" rx="3" fill="none" stroke="currentColor" stroke-width="1.7"/><path d="M12 3V21" stroke="currentColor" stroke-width="1.7"/></svg>""");

    static readonly Dictionary<SourceKind,Color> TokenColors=new()
    {
        [SourceKind.Comment]=Color.Parse("#697d82"),[SourceKind.Literal]=Color.Parse("#007766"),
        [SourceKind.Keyword]=Color.Parse("#8b36bc"),[SourceKind.Number]=Color.Parse("#b44f0b"),
        [SourceKind.Name]=Color.Parse("#1762bd"),[SourceKind.Tag]=Color.Parse("#a02b50"),
        [SourceKind.Property]=Color.Parse("#875916")
    };
    static Text SourceLine(string source,SourceHighlighter? syntax=null,string css="sourceLine")
    {
        string value=source.Replace("\t","    ");
        var line=T(value.Length==0?" ":value,css);
        var tokens=(syntax??new SourceHighlighter("sample.ts")).Highlight(value);
        if(tokens.Count>0)line.HighlightSpans=tokens.ConvertAll(t=>new TextHighlightSpan(t.Start,t.End,null,TokenColors[t.Kind]));
        return line;
    }

    static Node CodeCell(DiffLine? line,bool? right,SourceHighlighter syntax)
    {
        string style=line?.Kind switch{'+'=>" plusCell",'-'=>" minusCell",'\\'=>" noteCell",_=>line==null?" blankCell":""};
        Node Number(int? n)=>T(n?.ToString()??"","lineNo");
        return Box("codeCell"+style+(right==false?" leftCell":""),
            right!=true?Number(line?.Before):null,right!=false?Number(line?.After):null,
            T(line?.Kind switch{'-'=>"−",'+'=>"+",_=>""},"sign"),
            line==null?null:line.Kind=='\\'?T(line.Text,"sourceLine"):SourceLine(line.Text,syntax));
    }

    Node FullFileBody(DiffState state,FullFile full)
    {
        if(full.Message!=null)return Box("empty",Icon(L.File,28),T(full.Message,"muted"));
        var body=Box("column grow scroll codeScroll fullFileBody");
        body.Key="fullFile";
        body.ScrollController=full.Scroll;
        int count=Math.Min(full.Limit,full.Lines.Length);
        bool deleted=state.Version!.Deleted;
        var syntax=new SourceHighlighter(state.Version.Path);
        foreach(var change in state.Patch!.Changes)
        {
            int row=FileRow(change,deleted,full.Lines.Length);
            if(row>=count)break;
            state.ChangeRows.Add(row);
        }
        var target=state.Current<0?default:state.Patch.Changes[state.Current];
        int first=state.Current<0?-1:state.ChangeRows[state.Current];
        int length=deleted?target.Deleted:target.Added;
        for(int i=0;i<count;i++)
        {
            bool active=first>=0&&i>=first&&i<first+Math.Max(1,length);
            string style=!active?"":length==0?(target.After>full.Lines.Length?" deletedBelow":" deletedAbove"):
                deleted?" minusCell":" selectedFileLine";
            body.Children.Add(Box("codePair"+(active?" currentChange":"")+style,
                Box("codeCell fileLine",T((i+1).ToString(),"lineNo"),SourceLine(full.Lines[i],syntax))));
        }
        if(full.Lines.Length>full.Limit)GrowAtEnd(body,()=>full.Limit+=400);
        return body;
    }

    Node DiffView(FileVersion version,string source,Change? file=null,DiffState? state=null)
    {
        state??=mainDiff;
        string path=version.Path;
        var collapsedHunks=state.Collapsed;
        if(state.Repository!=repo||state.Version!=version||state.Source!=source||state.Patch==null)
        {
            state.Repository=repo;state.Version=version;state.Full=null;state.Current=-1;state.JumpPending=false;
            state.Scroll=new(){ScrollAnchoring=false};
            state.Patch=PatchView.Parse(source);state.Source=source;
            collapsedHunks.Clear();state.Limit=400;
        }
        var diff=state.Patch;
        var full=state.Full;
        state.ChangeRows.Clear();
        void ShowDiff(bool side)=>Update(()=>{
            bool switched=sideBySide!=side;
            sideBySide=side;
            var previous=state.Full;
            state.Full=null;
            if(state.Current>=0&&(switched||previous?.Navigated==true))RevealChange(state,state.Current);
            else if(previous!=null)Root!.RequestAfterLayout(()=>{
                if(IsMounted&&ReferenceEquals(state.Patch,diff)&&state.Full==null)state.Scroll.JumpTo(0,previous.DiffOffset);
            });
        });
        void ShowFile()
        {
            if(state.Full!=null){ShowDiff(sideBySide);return;}
            var repository=repo!;
            var offset=state.Scroll.OffsetY;
            Run("读取完整文件",async()=>{
                var result=await repository.ReadFile(version,lifetime.Token);
                if(repo!=repository||!ReferenceEquals(state.Patch,diff))return;
                state.Full=new(result,offset);
                if(state.Current>=0&&result.Message==null)RevealChange(state,state.Current);
            });
        }
        Node Toggle(bool side)=>Hit("modeBtn"+(full==null&&sideBySide==side?" modeOn":"")+(side?" parallelMode":" inlineMode"),
            ()=>ShowDiff(side),Icon(side?SplitIcon:InlineIcon,14),T(side?"并排":"行内"));
        string location=version.Tree switch{null=>"工作区",FileVersion.Index=>"暂存区",var id=>id[..Math.Min(8,id.Length)]};
        string origin=version.Deleted?"删除前 · "+location:location;
        var read=Hit("modeBtn fullMode"+(full!=null?" modeOn":""),ShowFile,Icon(L.FileText,14),T("完整文件"));
        read.AriaLabel=full==null?"查看完整文件 · "+origin:"返回差异";
        bool counts=full==null&&diff.Hunks.Length>0;
        var head=Box("compareHead"+(file!=null&&RailVisible?" workWithRail":""),
            Box("line grow diffHeading",FileIcon(path),Hint(path,T(Path.GetFileName(path),"small strong diffName")),
                full!=null&&version.Deleted?T("删除前","tiny muted deletedOrigin"):null,
                full!=null?T(location,"tiny muted mono"):null,
                counts?T("+"+diff.Added,"addedText mono"):null,counts?T("−"+diff.Deleted,"deletedText mono"):null),
            diff.Changes.Length>0&&full?.Message==null?ChangeNavigation(state):null,
            Box("modes",Hint(read.AriaLabel,read),Toggle(false),Toggle(true)),
            file!=null?Tool(focusDiff?L.Minimize2:L.Maximize2,focusDiff?"退出专注模式":"放大差异",()=>Update(()=>focusDiff=!focusDiff),"zoomDiff"):
                CopyButton(path,"复制文件路径"));
        if(full!=null)return Box("column grow",head,FullFileBody(state,full));
        if(diff.Hunks.Length==0)
        {
            bool binary=source.Contains("Binary files")||source.StartsWith("二进制");
            return Box("column grow",head,binary||source.Length==0?
                Box("empty",Icon(L.File,28),T(binary?"二进制文件，无法显示文本差异":
                    prefs.IgnoreCrAtEol?"忽略 CRLF 与 LF 后没有文本差异":"文件没有文本差异","muted")):Document(source,false,path));
        }
        bool partial=file!=null&&diff.SupportsPartial&&(stagedSide?file.Index:file.Tree)=='M';
        var body=Box("column grow scroll codeScroll");
        body.ScrollController=state.Scroll;
        body.Key=path+"|"+stagedSide;
        void Row(int changeIndex,Node left,Node? right=null)
        {
            if(changeIndex==state.ChangeRows.Count)state.ChangeRows.Add(body.Children.Count);
            bool active=changeIndex>=0&&changeIndex==state.Current;
            body.Children.Add(Box(active?"codePair currentChange":"codePair",left,right));
        }
        int remaining=state.Limit;
        for(int i=0;i<diff.Hunks.Length&&remaining>0;i++)
        {
            int n=i;
            var hunk=diff.Hunks[i];
            bool folded=collapsedHunks.Contains(i);
            body.Children.Add(Box("chunkHead",
                Hit("line grow foldChunk",()=>Update(()=>{if(!collapsedHunks.Add(n))collapsedHunks.Remove(n);}),
                    Icon(folded?L.ChevronRight:L.ChevronDown,13),T(hunk.Label,"mono grow")),
                partial?Btn(stagedSide?"取消暂存此块":"暂存此块",()=>StageChunk(file!,n),stagedSide?L.Minus:L.Plus,"flat accent stageChunk"):null));
            if(folded)
            {
                while(state.ChangeRows.Count<diff.Changes.Length&&diff.Changes[state.ChangeRows.Count].Hunk==i)
                    state.ChangeRows.Add(body.Children.Count-1);
                continue;
            }
            // A deleted comment or tag must not affect the new file. Hunks can omit arbitrary lines.
            var before=new SourceHighlighter(path);
            var after=new SourceHighlighter(path);
            if(sideBySide)
            {
                foreach(var pair in hunk.SideBySide())
                {
                    if(remaining--<=0)break;
                    Row((pair.Left??pair.Right)!.ChangeIndex,CodeCell(pair.Left,false,before),CodeCell(pair.Right,true,after));
                }
            }
            else foreach(var line in hunk.Lines)
            {
                if(remaining--<=0)break;
                if(line.Kind==' ')before.Highlight(line.Text);
                Row(line.ChangeIndex,CodeCell(line,null,line.Kind=='-'?before:after));
            }
            if(remaining<=0&&(remaining<0||i+1<diff.Hunks.Length))
                GrowAtEnd(body,()=>state.Limit+=400);
        }
        return Box("column grow",head,body);
    }
}
