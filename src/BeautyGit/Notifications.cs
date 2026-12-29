namespace BeautyGit;

public sealed partial class MainPage
{
    enum ToastKind { Success, Error, Warning, Info }
    sealed record Toast(ToastKind Kind,string Message);
    Toast? toast;

    void Notify(ToastKind kind,string message)
    {
        if(!IsMounted)return;
        toast=new(kind,message);
        Invalidate();
        _=ExpireToast(toast);
    }

    async Task ExpireToast(Toast item)
    {
        int duration=item.Kind switch{
            ToastKind.Success=>2400,ToastKind.Info=>3000,ToastKind.Warning=>4200,_=>5000};
        try{await Task.Delay(duration,lifetime.Token);}
        catch(OperationCanceledException){return;}
        // Repeating the same action still gives the latest notification its full duration.
        if(IsMounted&&ReferenceEquals(toast,item))Update(()=>toast=null);
    }

    Node? Notification()
    {
        if(toast is not {} item)return null;
        var icon=item.Kind switch{
            ToastKind.Success=>L.CircleCheck,ToastKind.Error=>L.CircleX,
            ToastKind.Warning=>L.TriangleAlert,_=>L.Info};
        var close=Hit("clear closeToast",()=>Update(()=>toast=null),Icon(L.X,14));
        close.AriaLabel="关闭提示";
        var view=Box("line toast toast"+item.Kind,Icon(icon,18),T(item.Message,"medium toastText"),close);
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
