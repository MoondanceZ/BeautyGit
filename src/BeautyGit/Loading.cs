namespace BeautyGit;

public sealed partial class MainPage
{
    // In-memory lists only need to create the next batch of controls as the user approaches it.
    void GrowAtEnd(Div list,Action grow)
    {
        bool handled=false;
        list.OnScroll=e=>{
            if(handled||e.Target!=e.CurrentTarget||(e.Controller??e.CurrentTarget?.ScrollController) is not {} scroller||scroller.MaxOffset.Y-e.Offset.Y>180)return;
            handled=true;
            Update(grow);
        };
    }

    bool readingHistory;
    Revision[]? failedPage;
    double? restoreHistoryY;
    int renderedFrom,renderedTo;

    Revision[]? visibleSource;
    string visibleFilter="";
    List<int> visibleIndices=[];
    List<int> VisibleHistory(Revision[] revisions)
    {
        if(visibleSource==revisions&&visibleFilter==historyFilter)return visibleIndices;
        visibleSource=revisions;
        visibleFilter=historyFilter;
        var indices=new List<int>(revisions.Length);
        bool all=string.IsNullOrWhiteSpace(historyFilter);
        for(int i=0;i<revisions.Length;i++)
        {
            var r=revisions[i];
            if(all||Match(r.Subject+" "+r.Author+" "+r.Id,historyFilter))indices.Add(i);
        }
        return visibleIndices=indices;
    }

    void BindHistoryScroll(Div list,Revision[] revisions,List<int> visible,Func<int,Node> row,bool filtered)
    {
        list.ScrollController=historyScroll;
        int target=centerCommit==null?-1:visible.FindIndex(i=>revisions[i].Id==centerCommit);
        int reveal=revealCommit==null?-1:
            selected>=0&&selected<revisions.Length&&revisions[selected].Id==revealCommit?
                visible.BinarySearch(selected):visible.FindIndex(i=>revisions[i].Id==revealCommit);
        revealCommit=null;
        centerCommit=null;
        var restore=restoreHistoryY;
        restoreHistoryY=null;
        double y=target>=0?target*RowHeight:restore??historyScroll.OffsetY;
        // Mount the destination in this frame even if a parent link, range selection
        // or cleared search moves us outside the currently rendered rows.
        double RevealTop(double top,double height)=>Math.Clamp(top,
            (reveal+1)*RowHeight-Math.Max(RowHeight,height),reveal*RowHeight);
        if(target<0&&restore==null&&reveal>=0)y=RevealTop(y,historyScroll.ViewportSize.Height);
        // Keep only a viewport plus a buffer mounted, even after browsing thousands of commits.
        int first=(int)(y/RowHeight);
        int rows=Math.Max(18,(int)Math.Ceiling(historyScroll.ViewportSize.Height/RowHeight));
        renderedFrom=Math.Clamp(first-rows,0,Math.Max(0,visible.Count-3*rows));
        renderedTo=Math.Min(visible.Count,renderedFrom+3*rows);
        void Space(int count,string key)
        {
            if(count<=0)return;
            list.Children.Add(new Div{Key=key,Style=$"height:{count*RowHeight}px"});
        }
        Space(renderedFrom,"topSpace");
        for(int n=renderedFrom;n<renderedTo;n++)list.Children.Add(row(visible[n]));
        Space(visible.Count-renderedTo,"bottomSpace");
        list.OnScroll=e=>{
            if(e.Target!=e.CurrentTarget)return;
            double top=e.Offset.Y/RowHeight;
            double bottom=top+historyScroll.ViewportSize.Height/RowHeight;
            if(renderedFrom>0&&top<renderedFrom+8||renderedTo<visible.Count&&bottom>renderedTo-8)
                Invalidate();
            if(!filtered)ReadNearEdge(revisions);
        };
        if(visible.Count==0)return;
        Root!.RequestAfterLayout(()=>{
            if(!IsMounted||data?.History!=revisions||home||page!="history")return;
            if(target>=0||restore!=null)
            {
                double to=target>=0?(target+.5)*RowHeight-historyScroll.ViewportSize.Height/2:restore!.Value;
                historyScroll.JumpTo(0,Math.Clamp(to,0,Math.Max(0,historyScroll.MaxOffset.Y)));
            }
            else if(reveal>=0&&historyScroll.ViewportSize.Height>=RowHeight)
            {
                // The comparison pane is taller than the single-commit inspector.
                var top=historyScroll.OffsetY;
                var next=RevealTop(top,historyScroll.ViewportSize.Height);
                if(Math.Abs(top-next)>0.5)historyScroll.JumpTo(0,Math.Clamp(next,0,Math.Max(0,historyScroll.MaxOffset.Y)));
            }
            if(!filtered)ReadNearEdge(revisions);
        });
    }

    async void ReadNearEdge(Revision[] revisions)
    {
        if(readingHistory||revisions.Length==0||failedPage==revisions||data?.History!=revisions||
            home||page!="history"||!string.IsNullOrWhiteSpace(historyFilter)||branchLookup!=null||
            busy!=""||tabRead!=null||dialog!=null||historyScroll.ViewportSize.Height<=0)return;
        const int threshold=RowHeight*7;
        bool newer=historyOffset>0&&historyScroll.OffsetY<=threshold;
        if(!newer&&(!hasOlder||historyScroll.MaxOffset.Y-historyScroll.OffsetY>threshold))return;
        readingHistory=true;
        try
        {
            var extra=await repo!.AdjacentHistory(historyOffset,revisions,newer,lifetime.Token);
            if(!IsMounted||data?.History!=revisions||home||page!="history"||branchLookup!=null||
                busy!=""||!string.IsNullOrWhiteSpace(historyFilter))return;
            if(!newer)hasOlder=extra.Length==Repository.HistoryPageSize;
            if(extra.Length==0)return;
            if(newer)
            {
                restoreHistoryY=historyScroll.OffsetY+extra.Length*RowHeight;
                historyOffset-=extra.Length;
                if(selected>=0)selected+=extra.Length;
            }
            data=data with{History=newer?[..extra,..revisions]:[..revisions,..extra]};
        }
        catch(OperationCanceledException) when(lifetime.IsCancellationRequested){}
        catch(Exception ex)
        {
            if(data?.History==revisions){failedPage=revisions;error=ex.Message;}
        }
        finally{readingHistory=false;if(IsMounted)Invalidate();}
    }
}
