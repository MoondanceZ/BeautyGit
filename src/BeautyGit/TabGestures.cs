namespace BeautyGit;

public sealed partial class MainPage
{
    readonly ScrollController tabScroll=new(){ScrollAnchoring=false};
    string? revealTab;
    bool canScrollLeft,canScrollRight;
    double tabViewportWidth;
    bool suppressTabClick;
    TabPress? tabPress;

    sealed class TabPress(string path,Element source,PointerEvent down)
    {
        public readonly string Path=path;
        public readonly Element Source=source;
        public readonly long Pointer=down.PointerId;
        public readonly bool Middle=down.Button==PointerButtons.Middle;
        public readonly Point Start=down.Position;
        public Point Position=down.Position;
        public bool Moving;
        public int Slot=-1;
    }

    Node TabStrip()
    {
        var strip=ListBox("tabs",tabs.Select(RepositoryTab));
        strip.Key="repositories";
        strip.ScrollController=tabScroll;
        strip.OnScroll=_=>UpdateTabArrows();
        bool overflow=canScrollLeft||canScrollRight;
        var rail=Box("tabRail",overflow?TabArrow(false,canScrollLeft):null,
            strip,overflow?TabArrow(true,canScrollRight):null);
        rail.OnWheel=ScrollTabWheel;
        return rail;
    }

    Node TabArrow(bool right,bool enabled)
    {
        string title=right?"向右滚动标签页":"向左滚动标签页";
        string css="tool tabStep "+(right?"tabRight":"tabLeft");
        var icon=Icon(right?L.ChevronRight:L.ChevronLeft,16);
        var arrow=enabled?Hit(css,()=>StepTabs(right),icon):Box(css+" atEdge",icon);
        arrow.AriaLabel=title;
        arrow.AriaDisabled=!enabled;
        return arrow;
    }

    // Compare against the entire rail, including the space currently occupied by
    // the arrows. This lets them disappear as soon as the tabs fit again.
    void UpdateTabArrows()
    {
        if(!IsMounted||tabScroll.Element?.Parent is not {} rail)return;
        double available=rail.BoundingRect.Width;
        bool overflow=available>0&&tabScroll.ContentSize.Width>available+.5;
        bool left=overflow&&tabScroll.OffsetX>.5;
        bool right=overflow&&tabScroll.MaxOffset.X-tabScroll.OffsetX>.5;
        if(canScrollLeft==left&&canScrollRight==right)return;
        canScrollLeft=left;canScrollRight=right;
        Invalidate();
    }

    void LayoutTabs(UIRoot root)
    {
        bool hadArrows=canScrollLeft||canScrollRight;
        UpdateTabArrows();
        if(!IsMounted||tabScroll.Element is not {} panel)return;
        // Wait for the new viewport before revealing a newly opened/restored tab.
        if(hadArrows!=(canScrollLeft||canScrollRight))return;
        var view=panel.BoundingRect;
        bool narrower=view.Width<tabViewportWidth-.5;
        tabViewportWidth=view.Width;
        if(tabPress!=null||view.Width<=0)return;
        var path=revealTab??(narrower&&!home?repo?.Root:null);
        if(path==null)return;
        revealTab=null;
        int index=tabs.FindIndex(p=>Projects.Paths.Equals(p,path));
        if(index<0||index>=panel.Children.Count)return;
        var item=panel.Children[index].BoundingRect;
        double delta=item.Left<view.Left?item.Left-view.Left:Math.Max(0,item.Right-view.Right);
        if(Math.Abs(delta)>.5)ScrollTabsBy(delta);
    }

    void ScrollTabsBy(double delta)
    {
        double next=Math.Clamp(tabScroll.OffsetX+delta,0,tabScroll.MaxOffset.X);
        if(next!=tabScroll.OffsetX)tabScroll.JumpTo(next,0);
    }

    void StepTabs(bool right)
    {
        if(tabPress!=null||tabScroll.Element is not {} panel)return;
        var view=panel.BoundingRect;
        // Expose the first clipped tab in the requested direction, regardless of
        // caption length. The selected repository does not change.
        for(int i=0;i<panel.Children.Count;i++)
        {
            var item=panel.Children[right?i:panel.Children.Count-1-i].BoundingRect;
            double delta=right?item.Right-view.Right:item.Left-view.Left;
            if(right?delta>.5:delta<-.5){ScrollTabsBy(delta);return;}
        }
    }

    void ScrollTabWheel(WheelEvent e)
    {
        if(tabScroll.MaxOffset.X<=0||tabPress!=null||e.DefaultPrevented)return;
        double delta=Math.Abs(e.DeltaX)>Math.Abs(e.DeltaY)?e.DeltaX:e.DeltaY;
        if(delta==0||!double.IsFinite(delta))return;
        e.PreventDefault();e.StopPropagation();
        ScrollTabsBy(delta*(e.DeltaMode switch{
            WheelDeltaMode.Line=>WheelDeltas.PixelsPerLine,
            WheelDeltaMode.Page=>tabScroll.ViewportSize.Width,
            _=>1
        }));
    }

    void BindTabGestures(Div tab,string path,int index)
    {
        if(tabPress is {Moving:true} drag)
        {
            if(Projects.Paths.Equals(path,drag.Path))tab.Class+=" draggingTab";
            if(drag.Slot==index)tab.Children.Add(Box("tabInsert insertBefore"));
            if(drag.Slot==tabs.Count&&index==tabs.Count-1)tab.Children.Add(Box("tabInsert insertAfter"));
        }
        var context=tab.OnPointerDown;
        tab.OnPointerDown=e=>{
            if(tabPress!=null||busy!=""||MenuVisible||dialog!=null&&!InPreferences)return;
            suppressTabClick=false;
            if(e.Button==PointerButtons.Right){context?.Invoke(e);return;}
            if(e.Button is not (PointerButtons.Left or PointerButtons.Middle))return;
            if(e.Button==PointerButtons.Left)
            {
                if(tabs.Count<2)return;
                for(var node=e.Target;node!=null&&node!=e.CurrentTarget;node=node.Parent)
                    if(node.Classes.Contains("tabClose"))return;
            }
            else {e.PreventDefault();e.StopPropagation();suppressTabClick=true;}
            tabPress=new(path,e.CurrentTarget!,e);
            e.CurrentTarget!.SetPointerCapture(e.PointerId);
        };
        tab.OnPointerMove=e=>{
            if(tabPress is not {} press||press.Pointer!=e.PointerId||press.Middle)return;
            press.Position=e.Position;
            if(!press.Moving)
            {
                if(Math.Abs(e.Position.X-press.Start.X)<5&&Math.Abs(e.Position.Y-press.Start.Y)<5)return;
                press.Moving=true;suppressTabClick=true;
                Invalidate();
                _=ScrollWhileDragging(press);
            }
            e.PreventDefault();e.StopPropagation();
            UpdateTabSlot(press);
        };
        tab.OnPointerUp=e=>{
            if(tabPress is not {} press||press.Pointer!=e.PointerId)return;
            press.Position=e.Position;
            if(press.Moving)UpdateTabSlot(press);
            EndTabPress();
            if(!press.Middle&&!press.Moving)return;
            e.PreventDefault();e.StopPropagation();
            if(busy!=""||MenuVisible)return;
            if(press.Middle)
            {
                if(press.Source.BoundingRect.Contains(e.Position))CloseTab(press.Path);
            }
            else if(TabSession.Move(tabs,press.Path,press.Slot))
            {
                revealTab=press.Path;
                Save();Invalidate();
            }
        };
        tab.OnPointerCancel=e=>{if(tabPress?.Pointer==e.PointerId)EndTabPress();};
        tab.OnClickCapture=e=>{
            if(!suppressTabClick)return;
            e.PreventDefault();e.StopPropagation();
        };
    }

    void EndTabPress()
    {
        if(tabPress is not {} press)return;
        tabPress=null;
        if(press.Source.HasPointerCapture(press.Pointer))press.Source.ReleasePointerCapture(press.Pointer);
        if(press.Moving)Invalidate();
    }

    void UpdateTabSlot(TabPress press)
    {
        var strip=press.Source.Parent;
        if(strip==null)return;
        int slot=-1;
        var point=press.Position;
        var bounds=strip.BoundingRect;
        if(point.Y>=bounds.Top-10&&point.Y<=bounds.Bottom+10)
        {
            slot=0;
            int from=press.Source.IndexInParent;
            foreach(var child in strip.Children)
            {
                double center=child.BoundingRect.Center.X;
                if(point.X<center||point.X==center&&slot<=from)break;
                slot++;
            }
            if(slot==from||slot==from+1)slot=-1;
        }
        if(press.Slot!=slot){press.Slot=slot;Invalidate();}
    }

    async Task ScrollWhileDragging(TabPress press)
    {
        while(tabPress==press&&IsMounted&&tabScroll.MaxOffset.X>0)
        {
            await Task.Delay(32);
            if(tabPress!=press||!IsMounted||tabScroll.Element is not {} panel)return;
            var rect=panel.BoundingRect;
            var point=press.Position;
            if(point.Y<rect.Top-10||point.Y>rect.Bottom+10)continue;
            int step=point.X<rect.Left+22?-16:point.X>rect.Right-22?16:0;
            if(step==0)continue;
            double next=Math.Clamp(tabScroll.OffsetX+step,0,tabScroll.MaxOffset.X);
            if(next==tabScroll.OffsetX)continue;
            tabScroll.JumpTo(next,0);
            UpdateTabSlot(press);
        }
    }
}
