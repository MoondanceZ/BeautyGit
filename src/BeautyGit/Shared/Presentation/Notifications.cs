namespace BeautyGit;

public sealed partial class MainPage
{
    enum ToastKind
    {
        Success,
        Error,
        Warning,
        Info,
    }

    const int VisibleToastLimit = 4;

    sealed class Toast(ToastKind kind, string message, string? details)
    {
        public readonly ToastKind Kind = kind;
        public readonly string Message = message;
        public readonly string? Details = details;
        public string? Repository;
        public Repository.DiscardUndo? Undo;
        public readonly Ref<Element> Element = new();
        public double Shift;
        public (Func<Node> Dialog, string Action)? Retry;
        public int Remaining;
        public long Started;
        public CancellationTokenSource? Timer;
        public bool Fading;
    }

    readonly List<Toast> toasts = [];
    Toast? latestToast;
    Toast? toast => latestToast != null && toasts.Contains(latestToast) ? latestToast : toasts.LastOrDefault();

    void NotifyError(string message, string? path = null)
    {
        var caption = message.Contains("index.lock", StringComparison.OrdinalIgnoreCase) ? Strings.GitCannotLockTheIndexTryAgain : message.Trim().Split(['\r', '\n'], 2)[0];
        caption = caption.Length == 0 ? Strings.OperationFailedCheckTheCommandLog : Shorten(caption, 80);
        Notify(ToastKind.Error, caption, caption == message ? null : message, path);
    }

    void Notify(ToastKind kind, string message, string? details = null, string? path = null, Repository.DiscardUndo? undo = null)
    {
        if (!IsMounted)
            return;
        // Background failures carry their own repository and must not attach to an unrelated dialog.
        (Func<Node>, string)? retry = path == null && kind == ToastKind.Error && dialog != null && busy != "" ? (dialog, busy) : null;
        path ??= !home && tabs.Count > 1 ? repo?.Root : null;
        var duration =
            undo != null
                ? 6000
                : kind switch
                {
                    ToastKind.Success => 2400,
                    ToastKind.Info => 3000,
                    ToastKind.Warning => 4200,
                    _ => 5000,
                };
        // A repeated action refreshes its last message without disturbing a hover or a queued item.
        if (toast is { } last && last.Kind == kind && last.Message == message && last.Details == details && last.Retry == retry && last.Repository == path && last.Undo == undo)
        {
            var running = last.Timer != null;
            PauseToast(last);
            last.Remaining = duration;
            if (running)
                _ = ExpireToast(last);
            return;
        }
        var item = latestToast = new Toast(kind, message, details)
        {
            Remaining = duration,
            Retry = retry,
            Repository = path,
            Undo = undo,
        };
        if (kind == ToastKind.Error && toasts.Count >= VisibleToastLimit)
        {
            // Never evict a hovered message. Pause and requeue a low-priority one.
            var index = toasts.FindLastIndex(VisibleToastLimit - 1, VisibleToastLimit, t => t.Timer != null && t.Kind is ToastKind.Success or ToastKind.Info);
            if (index >= 0)
            {
                var displaced = toasts[index];
                PauseToast(displaced);
                toasts[index] = item;
                toasts.Insert(VisibleToastLimit, displaced);
                _ = ExpireToast(item);
                Invalidate();
                return;
            }
            var waiting = VisibleToastLimit;
            while (waiting < toasts.Count && toasts[waiting].Kind == ToastKind.Error)
                waiting++;
            toasts.Insert(waiting, item);
            return;
        }
        toasts.Add(item);
        if (toasts.Count > VisibleToastLimit)
            return;
        _ = ExpireToast(item);
        Invalidate();
    }

    void RemoveToast(Toast item)
    {
        var index = toasts.IndexOf(item);
        if (index < 0)
            return;
        var distance = (item.Element.Current?.BoundingRect.Height ?? 0) + 8 + item.Shift;
        item.Timer?.Cancel();
        item.Timer = null;
        toasts.RemoveAt(index);
        if (latestToast == item)
            latestToast = null;
        // Only visible messages consume their display time.
        if (index >= VisibleToastLimit)
            return;
        if (index < Math.Min(toasts.Count, VisibleToastLimit - 1) && distance > 8)
            _ = SlideToast(toasts[index], distance);
        if (toasts.Count >= VisibleToastLimit)
            _ = ExpireToast(toasts[VisibleToastLimit - 1]);
        Invalidate();
    }

    async Task SlideToast(Toast next, double distance)
    {
        var start = Environment.TickCount64;
        var previous = distance;
        next.Shift += distance;
        while (previous > 0)
        {
            await Task.Delay(16);
            if (!IsMounted || !toasts.Contains(next))
                return;
            var current = distance * Math.Pow(Math.Max(0, 1 - (Environment.TickCount64 - start) / 155.0), 3);
            next.Shift = Math.Max(0, next.Shift + current - previous);
            previous = current;
            Invalidate();
        }
    }

    void PauseToast(Toast item)
    {
        if (item.Timer == null)
            return;
        item.Remaining = (int)Math.Max(0, item.Remaining - (Environment.TickCount64 - item.Started));
        item.Timer.Cancel();
        item.Timer = null;
        if (item.Fading)
            Update(() => item.Fading = false);
    }

    async Task ExpireToast(Toast item)
    {
        if (item.Timer != null || !toasts.Contains(item))
            return;
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        item.Timer = timer;
        item.Started = Environment.TickCount64;
        try
        {
            const int fade = 140;
            await Task.Delay(Math.Max(0, item.Remaining - fade), timer.Token);
            if (timer.IsCancellationRequested)
                return;
            Update(() => item.Fading = true);
            await Task.Delay(fade, timer.Token);
            if (!timer.IsCancellationRequested)
                RemoveToast(item);
        }
        catch (OperationCanceledException) when (timer.IsCancellationRequested) { }
    }

    Node? Notifications() => toasts.Count == 0 ? null : ListBox("column toastStack", toasts.Take(VisibleToastLimit).Select(ToastView));

    Node ToastView(Toast item)
    {
        var close = Hit(
            "clear closeToast",
            () =>
            {
                RemoveToast(item);
                dialogFrame.Current?.Focus();
            },
            Icon(L.X, 14)
        );
        close.AriaLabel = Strings.Dismiss;
        void PauseOnHover(ElementNode node)
        {
            node.OnPointerEnter = _ => PauseToast(item);
            node.OnPointerLeave = e => _ = ExpireToast(item);
        }
        var prefix = item.Repository is { Length: > 0 } path ? projects.DisplayName(path) + " · " : "";
        Node message = T(prefix + item.Message, "medium toastText wrap");
        if (item.Details is { } details)
        {
            var content = T(details, "toastDetails");
            PauseOnHover(content);
            message = new AwAUI.Controls.ToolTip
            {
                Content = content,
                ShowDelay = 400,
                Side = AwAUI.Controls.Primitives.Side.Bottom,
                SideOffset = 12,
                Children = [message],
            };
        }
        bool CanUndo() => item.Undo != null && InWork && dialog == null && repo != null && discardBackups.GetValueOrDefault(repo.Root) == item.Undo;
        var undo = CanUndo()
            ? Btn(
                Strings.Undo,
                () =>
                {
                    if (!CanUndo())
                        return;
                    RemoveToast(item);
                    OfferUndo();
                },
                L.Undo2,
                "flat accent toastUndo"
            )
            : null;
        if (
            undo == null
            && item.Repository is { Length: > 0 } target
            && !IsActiveTab(target)
            && tabs.Contains(target, Projects.Paths)
            && dialog == null
            && merge == null
            && item.Kind is ToastKind.Warning or ToastKind.Error
        )
            undo = Btn(
                Strings.View,
                () =>
                {
                    if (dialog == null && merge == null && tabs.Contains(target, Projects.Paths))
                        SelectTab(target);
                },
                null,
                "flat accent toastRepo"
            );
        var view = Box("line toast toast" + item.Kind + (item.Fading ? " fading" : ""), message, undo, close);
        view.Key = item;
        view.Ref = item.Element;
        if (item.Shift > .1)
            view.Style = FormattableString.Invariant($"margin-top:{item.Shift:F2}px");
        if (item.Kind == ToastKind.Error)
            view.OnPointerDownCapture = e =>
            {
                if (e.Button != PointerButtons.Right)
                    return;
                e.PreventDefault();
                e.StopPropagation();
                _ = CopyToClipboard(item.Details ?? item.Message, Strings.FullErrorCopied);
            };
        PauseOnHover(view);
        view.Role = item.Kind is ToastKind.Error or ToastKind.Warning ? Role.Alert : Role.Status;
        view.AriaLabel = item.Message;
        return view;
    }

    async Task CopyToClipboard(string text, string? success = null)
    {
        success ??= Strings.CopiedToClipboard;
#if DEBUG
        if (testClipboard != null)
        {
            testClipboard(text);
            return;
        }
#endif
        if (await Platform.Clipboard.SetTextAsync(text))
            Notify(ToastKind.Success, success);
        else
            Notify(ToastKind.Error, Strings.ClipboardUnavailable);
    }
}
