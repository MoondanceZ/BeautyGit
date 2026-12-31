namespace BeautyGit;

public sealed partial class MainPage
{
    readonly Ref<Element> headerRef = new();
    readonly Ref<Element> maxButtonRef = new();

    static readonly SvgDocument RestoreWindowIcon = SvgDocument.Parse(
        """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linejoin="round"><rect x="2.5" y="5" width="8.5" height="8.5" rx="1.2"/><path d="M5.5 5V3.7c0-.66.54-1.2 1.2-1.2h6.1c.66 0 1.2.54 1.2 1.2v6.1c0 .66-.54 1.2-1.2 1.2H11"/></svg>"""
    );

    void BindWindowChrome()
    {
        if (HostWindow is not { } window)
            return;
        window.NonClientHitTest = HitTestWindowChrome;
        window.StateChanged += OnWindowStateChanged;
        window.ClosingRequested += OnWindowClosing;
        window.Deactivated += OnEditorWindowBlur;
    }

    void UnbindWindowChrome()
    {
        if (HostWindow is not { } window)
            return;
        if (window.NonClientHitTest == HitTestWindowChrome)
            window.NonClientHitTest = null;
        window.StateChanged -= OnWindowStateChanged;
        window.ClosingRequested -= OnWindowClosing;
        window.Deactivated -= OnEditorWindowBlur;
    }

    void OnWindowClosing(AwAUI.UI.WindowClosingEventArgs e)
    {
        if (editor is { Dirty: true } && (dialog != null || LeaveDocument(() => HostWindow?.Close())))
            e.Cancel = true;
        if (e.Reason is AwAUI.UI.WindowCloseReason.UserClosing or AwAUI.UI.WindowCloseReason.Programmatic && InPreferences)
            e.Cancel |= busy == "保存设置" || ProtectPreferences(() => HostWindow?.Close());
    }

    void OnWindowStateChanged(AwAUI.UI.Window _) => Invalidate();

    WindowHitTestKind HitTestWindowChrome(Point point)
    {
        if (!IsMounted || headerRef.Current is not { IsAttached: true } header)
            return WindowHitTestKind.Client;
        if ((dialog != null && !InPreferences) || MenuVisible || updates.Popup || dropdown != Dropdown.None || panelDrag != null || tabPress != null)
            return WindowHitTestKind.Client;
        if (!header.BoundingRect.Contains(point))
            return WindowHitTestKind.Client;
        if (maxButtonRef.Current is { IsAttached: true } maxButton && maxButton.BoundingRect.Contains(point))
            return WindowHitTestKind.MaximizeButton;
        if (IsHeaderInteractiveAt(header, point))
            return WindowHitTestKind.Client;
        return WindowHitTestKind.Caption;
    }

    static bool IsHeaderInteractiveAt(Element container, Point point)
    {
        foreach (var child in container.Children)
        {
            var bounds = child.BoundingRect;
            if (bounds.Width <= 0 || bounds.Height <= 0 || !bounds.Contains(point))
                continue;
            if (child.HasClass("word") || child.HasClass("tool") || child.HasClass("repoTab") || child.HasClass("tabStep") || child.HasClass("windowBtn"))
                return true;
            if (IsHeaderInteractiveAt(child, point))
                return true;
        }
        return false;
    }
}
