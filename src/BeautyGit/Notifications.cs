namespace BeautyGit;

public sealed partial class MainPage
{
    enum ToastKind { Success, Error, Warning, Info }
    const int VisibleToastLimit=4;
    sealed class Toast(ToastKind kind,string message,string? details)
    {
        public readonly ToastKind Kind=kind;
        public readonly string Message=message;
        public readonly string? Details=details;
        public (Func<Node> Dialog,string Action)? Retry;
        public int Remaining;
        public long Started;
        public CancellationTokenSource? Timer;
        public bool Fading;
    }
    readonly List<Toast> toasts=[];
    Toast? toast=>toasts.LastOrDefault();

    void NotifyError(string message)
    {
        string caption=message.Contains("index.lock",StringComparison.OrdinalIgnoreCase)
            ?"Git 无法锁定暂存区，请稍后重试。":message.Trim().Split(['\r','\n'],2)[0];
        caption=caption.Length==0?"操作失败，请检查命令日志。":Shorten(caption,80);
        Notify(ToastKind.Error,caption,caption==message?null:message);
    }

    void Notify(ToastKind kind,string message,string? details=null)
    {
        if(!IsMounted)return;
        (Func<Node>,string)? retry=kind==ToastKind.Error&&dialog!=null&&busy!=""?(dialog,busy):null;
        int duration=kind switch{
            ToastKind.Success=>2400,ToastKind.Info=>3000,ToastKind.Warning=>4200,_=>5000};
        // A repeated action refreshes its last message without disturbing a hover or a queued item.
        if(toast is {} last&&last.Kind==kind&&last.Message==message&&last.Details==details&&last.Retry==retry)
        {
            bool running=last.Timer!=null;
            PauseToast(last);
            last.Remaining=duration;
            if(running)_=ExpireToast(last);
            return;
        }
        var item=new Toast(kind,message,details){Remaining=duration,Retry=retry};
        toasts.Add(item);
        if(toasts.Count>VisibleToastLimit)return;
        _=ExpireToast(item);
        Invalidate();
    }

    void RemoveToast(Toast item)
    {
        int index=toasts.IndexOf(item);
        if(index<0)return;
        item.Timer?.Cancel();
        item.Timer=null;
        toasts.RemoveAt(index);
        // Only visible messages consume their display time.
        if(index>=VisibleToastLimit)return;
        if(toasts.Count>=VisibleToastLimit)_=ExpireToast(toasts[VisibleToastLimit-1]);
        Invalidate();
    }

    void PauseToast(Toast item)
    {
        if(item.Timer==null)return;
        item.Remaining=(int)Math.Max(0,item.Remaining-(Environment.TickCount64-item.Started));
        item.Timer.Cancel();
        item.Timer=null;
        if(item.Fading)Update(()=>item.Fading=false);
    }

    async Task ExpireToast(Toast item)
    {
        if(item.Timer!=null||!toasts.Contains(item))return;
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        item.Timer=timer;
        item.Started=Environment.TickCount64;
        try
        {
            const int fade=140;
            await Task.Delay(Math.Max(0,item.Remaining-fade),timer.Token);
            if(timer.IsCancellationRequested)return;
            Update(()=>item.Fading=true);
            await Task.Delay(fade,timer.Token);
            if(!timer.IsCancellationRequested)RemoveToast(item);
        }
        catch(OperationCanceledException) when(timer.IsCancellationRequested){}
    }

    Node? Notifications()=>toasts.Count==0?null:
        ListBox("column toastStack",toasts.Take(VisibleToastLimit).Select(ToastView));

    Node ToastView(Toast item)
    {
        var close=Hit("clear closeToast",()=>{
            RemoveToast(item);
            dialogFrame.Current?.Focus();
        },Icon(L.X,14));
        close.AriaLabel="关闭提示";
        void PauseOnHover(ElementNode node)
        {
            node.OnPointerEnter=_=>PauseToast(item);
            node.OnPointerLeave=e=>_=ExpireToast(item);
        }
        Node message=T(item.Message,"medium toastText wrap");
        if(item.Details is {} details)
        {
            var content=T(details,"toastDetails");
            PauseOnHover(content);
            message=new AwAUI.Controls.ToolTip{
                Content=content,ShowDelay=400,Side=AwAUI.Controls.Primitives.Side.Bottom,
                SideOffset=12,Children=[message]};
        }
        var view=Box("line toast toast"+item.Kind+(item.Fading?" fading":""),message,close);
        view.Key=item;
        PauseOnHover(view);
        view.Role=item.Kind is ToastKind.Error or ToastKind.Warning?Role.Alert:Role.Status;
        view.AriaLabel=item.Message;
        return view;
    }

    async Task CopyToClipboard(string text,string success="已复制到剪贴板")
    {
        if(await Platform.Clipboard.SetTextAsync(text))Notify(ToastKind.Success,success);
        else Notify(ToastKind.Error,"剪贴板不可用");
    }
}
