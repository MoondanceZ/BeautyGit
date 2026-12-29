namespace BeautyGit;

public sealed partial class MainPage
{
    DiffState? visibleDiff;
    readonly record struct CodeMatch(int Row,int Side,int Offset);

    bool DiffKey(KeyEvent e)
    {
        if(visibleDiff is not {} state||dialog!=null&&title!="比较分支"||state.Layout==null)return false;
        if(e.Modifiers==KeyModifiers.Control&&e.Key.ToUpperInvariant()=="F")
        {
            Update(()=>{
                state.FindOpen=true;
                if(state.Full==null&&state.Collapsed.Count>0)
                {
                    state.Collapsed.Clear();state.Layout=new(state,sideBySide,prefs.Fonts);
                }
                FindCode(state,state.Query);
            });
            Root!.RequestAfterLayout(()=>state.Input.Current?.Focus());
        }
        else if(e.Key=="Escape"&&state.FindOpen)CloseFind(state);
        else if(e.Key=="Escape"&&state.Selected.Count>0)Update(()=>{state.Selected.Clear();state.Anchor=-1;});
        else if(state.FindOpen&&e.Key=="F3")StepFind(state,e.Modifiers.HasFlag(KeyModifiers.Shift)?-1:1);
        else return false;
        e.StopPropagation();e.PreventDefault();return true;
    }
    void CloseFind(DiffState state)=>Update(()=>{
        state.FindOpen=false;state.Hits.Clear();state.FindJump=null;
    });

    void FindCode(DiffState state,string query)
    {
        state.Query=query;
        state.Hits.Clear();state.MatchAt=0;state.FindJump=null;
        if(string.IsNullOrEmpty(query)||state.Layout==null)return;
        var rows=state.Layout.Rows;
        for(int i=0;i<rows.Count;i++)
        {
            var row=rows[i];
            void Scan(string? source,int side)
            {
                if(source==null)return;
                var value=source.Replace("\t","    ");
                for(int pos=0;(pos=value.IndexOf(query,pos,StringComparison.OrdinalIgnoreCase))>=0;pos+=query.Length)
                    state.Hits.Add(new(i,side,pos));
            }
            Scan(row.File??row.Left?.Text,0);
            if(row.Right!=row.Left)Scan(row.Right?.Text,1);
        }
        if(state.Hits.Count>0)state.FindJump=state.Hits[0].Row;
    }

    void StepFind(DiffState state,int delta)=>Update(()=>{
        int count=state.Hits.Count;
        if(count==0)return;
        state.MatchAt=(state.MatchAt+delta+count)%count;
        state.FindJump=state.Hits[state.MatchAt].Row;
    });

    Node FindBar(DiffState state)
    {
        var input=new Input{Key="diffFind",Ref=state.Input,Class="searchInput grow codeFindInput",
            Placeholder="在代码中查找",Value=state.Query,OnInput=e=>Update(()=>FindCode(state,e.Value))};
        input.OnKeyDown=e=>{
            if(e.IsComposing||e.Key!="Enter")return;
            e.PreventDefault();e.StopPropagation();
            StepFind(state,e.Modifiers.HasFlag(KeyModifiers.Shift)?-1:1);
        };
        int count=state.Hits.Count;
        return Box("line diffTools",Icon(L.Search,14,"muted"),input,
            T(count>0?$"{state.MatchAt+1} / {count}":state.Query.Length>0?"无结果":"","tiny muted"),
            Tool(L.ArrowUp,"上一个匹配",()=>StepFind(state,-1),"prevMatch"),
            Tool(L.ArrowDown,"下一个匹配",()=>StepFind(state,1),"nextMatch"),
            Tool(L.X,"关闭查找",()=>CloseFind(state),"closeFind"));
    }

    static Text MarkedLine(DiffState state,string source,SourceHighlighter syntax,int row,int side)
    {
        var text=SourceLine(source,syntax);
        if(!state.FindOpen||state.Hits.Count==0)return text;
        var value=source.Replace("\t","    ");
        var marks=new List<TextHighlightSpan>();
        var current=state.Hits[state.MatchAt];
        for(int at=0;(at=value.IndexOf(state.Query,at,StringComparison.OrdinalIgnoreCase))>=0;at+=state.Query.Length)
        {
            bool focus=current.Row==row&&current.Offset==at&&current.Side==side;
            marks.Add(new(at,at+state.Query.Length,Color.Parse(focus?"#ffb761":"#ffe79b"),Color.Parse("#342412")));
        }
        if(marks.Count>0)text.HighlightSpans=marks;
        return text;
    }

    Node CodeCell(DiffState state,DiffLine? line,bool? right,SourceHighlighter syntax,int row,bool partial)
    {
        string style=line?.Kind switch{'+'=>" plusCell",'-'=>" minusCell",'\\'=>" noteCell",_=>line==null?" blankCell":""};
        bool selectable=partial&&line is {Number:>=0};
        int n=line?.Number??-1;
        bool selected=selectable&&state.Selected.Contains(n);
        void Choose(bool range)=>Update(()=>{
            if(range&&state.Anchor>=0)
                for(int i=Math.Min(n,state.Anchor);i<=Math.Max(n,state.Anchor);i++)state.Selected.Add(i);
            else
            {
                if(!state.Selected.Add(n))state.Selected.Remove(n);
                state.Anchor=n;
            }
        });
        Node Gutter(string text,string css)
        {
            var item=T(text,css+(selectable?" selectableLine":""));
            if(selectable)
            {
                item.AriaLabel=selected?"取消选择此行":"选择此行，Shift 连选";
                item.OnClick=e=>{
                    e.StopPropagation();
                    if(e.Button is PointerButtons.Left or PointerButtons.None)Choose(e.Modifiers.HasFlag(KeyModifiers.Shift));
                };
            }
            return item;
        }
        Node Number(int? value)=>Gutter(value?.ToString()??"","lineNo");
        string sign=selected?"✓":line?.Kind switch{'-'=>"−",'+'=>"+",_=>""};
        var cell=Box("codeCell"+style+(right==false?" leftCell":"")+(selected?" pickedLine":""),
            right!=true?Number(line?.Before):null,right!=false?Number(line?.After):null,Gutter(sign,"sign"),
            line==null?null:line.Kind=='\\'?T(line.Text,"sourceLine"):MarkedLine(state,line.Text,syntax,row,right==true?1:0));
        return cell;
    }

    Node LineActions(DiffState state,Change file)
    {
        bool reverse=stagedSide;
        string label=reverse?"取消暂存选中行":"暂存选中行";
        void ApplyLines()=>Run(label,async()=>{
            await repo!.StageLines(file,reverse,state.Source!,state.Selected.ToArray(),lifetime.Token);
            state.Selected.Clear();state.Anchor=-1;
            await RefreshFiles();
        });
        return Box("line diffTools",T($"已选 {state.Selected.Count} 行","small accent medium"),Gap(),
            Btn(label,ApplyLines,reverse?L.Minus:L.Plus,"flat accent stageLines"),
            Tool(L.X,"取消选中",()=>Update(()=>{state.Selected.Clear();state.Anchor=-1;}),"clearLines"));
    }
}
