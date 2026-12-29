namespace BeautyGit;

public sealed partial class MainPage
{
    enum ToastKind { Success, Error, Warning, Info }
    sealed record Toast(ToastKind Kind,string Message,string? Details)
    {
        public int Remaining=Kind switch{
            ToastKind.Success=>2400,ToastKind.Info=>3000,ToastKind.Warning=>4200,_=>5000};
        public long Started;
        public CancellationTokenSource? Timer;
        public bool Fading;
    }
    readonly Ref<Element> toastFrame=new();
    Toast? toast
    {
        get;
        set{field?.Timer?.Cancel();field=value;}
    }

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
        // Replacing a hovered notification may reuse its element without another pointer enter.
        bool hovered=toastFrame.Current?.States.HasFlag(PseudoStates.Hover)==true;
        toast=new(kind,message,details);
        Invalidate();
        if(!hovered)_=ExpireToast(toast);
    }

    void PauseToast(Toast item)
    {
        if(!ReferenceEquals(item,toast)||item.Timer==null)return;
        item.Remaining=(int)Math.Max(0,item.Remaining-(Environment.TickCount64-item.Started));
        item.Timer.Cancel();
        item.Timer=null;
        if(item.Fading)Update(()=>item.Fading=false);
    }

    async Task ExpireToast(Toast item)
    {
        if(!ReferenceEquals(item,toast)||item.Timer!=null)return;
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
            if(!timer.IsCancellationRequested)Update(()=>toast=null);
        }
        catch(OperationCanceledException) when(timer.IsCancellationRequested){}
    }

    Node? Notification()
    {
        if(toast is not {} item)return null;
        var close=Hit("clear closeToast",()=>Update(()=>{
            toast=null;
            dialogFrame.Current?.Focus();
        }),Icon(L.X,14));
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
        view.Ref=toastFrame;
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
