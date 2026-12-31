#if DEBUG
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckWindowChrome(Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new Exception(message);
        }
        Element Find(string cls, int index = 0) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ElementAt(index);
        async Task Idle()
        {
            for (var i = 0; i < 2; i++)
            {
                var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Root!.RequestAfterLayout(() => frame.TrySetResult());
                Invalidate();
                await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            await Task.Delay(120);
        }

        var window = HostWindow!;
        var hwnd = Process.GetCurrentProcess().MainWindowHandle;
        Check(hwnd != 0, "Missing native window handle");

        const int GwlStyle = -16;
        const uint WsCaption = 0x00C00000;
        const uint WsSysMenu = 0x00080000;
        const uint WsThickFrame = 0x00040000;
        const uint WsMinimizeBox = 0x00020000;
        const uint WsMaximizeBox = 0x00010000;
        const uint RequiredSnapStyles = WsCaption | WsSysMenu | WsThickFrame | WsMinimizeBox | WsMaximizeBox;

        var style = (uint)GetWindowLongPtrW(hwnd, GwlStyle).ToInt64();
        Check((style & RequiredSnapStyles) == RequiredSnapStyles, $"Window style 0x{style:X8} missing native Windows snap/caption bits (need 0x{RequiredSnapStyles:X8})");

        const uint WmNcHitTest = 0x0084;
        const uint WmNcLButtonDown = 0x00A1;
        const uint WmNcLButtonUp = 0x00A2;
        const uint WmNcLButtonDblClk = 0x00A3;
        const int HtClient = 1;
        const int HtCaption = 2;
        const int HtMaxButton = 9;
        const int HtLeft = 10;
        const int HtRight = 11;
        const int HtTop = 12;
        const int HtBottomRight = 17;

        nint PackPoint(int x, int y) => (nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

        (int X, int Y) ClientDipToScreen(double dipX, double dipY)
        {
            var scale = Math.Max(1.0, GetDpiForWindow(hwnd) / 96.0);
            var pt = new Win32Point { X = (int)Math.Round(dipX * scale), Y = (int)Math.Round(dipY * scale) };
            ClientToScreen(hwnd, ref pt);
            return (pt.X, pt.Y);
        }

        int HitTestScreen(int x, int y) => (int)SendMessageW(hwnd, WmNcHitTest, 0, PackPoint(x, y));

        int HitTestDip(double dipX, double dipY)
        {
            var (sx, sy) = ClientDipToScreen(dipX, dipY);
            return HitTestScreen(sx, sy);
        }

        void CheckButtonLayout(string tag)
        {
            var bar = Find("top").BoundingRect;
            var right = window.ClientSize.Width;
            // The one-DIP separator rounds to the nearest physical pixel.
            var scale = GetDpiForWindow(hwnd) / 96.0;
            foreach (var name in new[] { "quit", "maxBtn", "minBtn" })
            {
                var bounds = Find(name).BoundingRect;
                Check(Math.Abs(bounds.Right - right) < 0.01, $"{tag}: gap or overlap to the right of {name}");
                var dividerPixels = (bar.Bottom - bounds.Bottom) * scale;
                Check(Math.Abs(bounds.Top) < 0.01 && Math.Abs(dividerPixels - scale) <= 0.51, $"{tag}: {name} must fill the title bar up to its divider");
                right = bounds.Left;
            }
        }

        foreach (var compact in new[] { false, true })
        {
            var tag = compact ? "1080" : "1440";
            window.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
            await Idle();
            CheckButtonLayout(tag);

            var dragRect = Find("drag").BoundingRect;
            var maxRect = Find("maxBtn").BoundingRect;
            var minRect = Find("minBtn").BoundingRect;
            var quitRect = Find("quit").BoundingRect;
            var brandRect = Find("word").BoundingRect;

            Check(HitTestDip(dragRect.Center.X, dragRect.Center.Y) == HtCaption, $"{tag}: empty title bar must return HTCAPTION");
            Check(HitTestDip(maxRect.Center.X, maxRect.Center.Y) == HtMaxButton, $"{tag}: maximize button must return HTMAXBUTTON for Snap Layouts");
            Check(HitTestDip(minRect.Center.X, minRect.Center.Y) == HtClient, $"{tag}: minimize button must return HTCLIENT");
            Check(HitTestDip(quitRect.Center.X, quitRect.Center.Y) == HtClient, $"{tag}: close button must return HTCLIENT");
            Check(HitTestDip(brandRect.Center.X, brandRect.Center.Y) == HtClient, $"{tag}: brand button must return HTCLIENT");
            Check(HitTestDip(dragRect.Center.X, 200) == HtClient, $"{tag}: client body must return HTCLIENT");

            Check(GetWindowRect(hwnd, out var winRect), $"{tag}: GetWindowRect failed");
            Check(HitTestScreen((winRect.Left + winRect.Right) / 2, winRect.Top + 1) == HtTop, $"{tag}: top window edge must return HTTOP");
            Check(HitTestScreen(winRect.Left + 2, (winRect.Top + winRect.Bottom) / 2) == HtLeft, $"{tag}: left window edge must return HTLEFT");
            Check(HitTestScreen(winRect.Right - 2, (winRect.Top + winRect.Bottom) / 2) == HtRight, $"{tag}: right window edge must return HTRIGHT");
            Check(HitTestScreen(winRect.Right - 2, winRect.Bottom - 2) == HtBottomRight, $"{tag}: bottom-right corner must return HTBOTTOMRIGHT");

            await capture($"chrome-{tag}");
        }

        // Native double-click on title bar (WM_NCLBUTTONDBLCLK with HTCAPTION) must maximize and then restore.
        window.Resize(new Size(1440, 900));
        await Idle();
        Check(!window.IsMaximized && Find("maxBtn").AriaLabel == "最大化", "Expected normal window before double-click");

        var dragCenter = Find("drag").BoundingRect.Center;
        var (dx, dy) = ClientDipToScreen(dragCenter.X, dragCenter.Y);
        SendMessageW(hwnd, WmNcLButtonDblClk, HtCaption, PackPoint(dx, dy));
        await Idle();
        Check(window.IsMaximized && Find("maxBtn").AriaLabel == "还原", "Double-clicking title bar did not maximize window");
        CheckButtonLayout("maximized");
        await capture("chrome-maximized");

        // While maximized, top edge over empty title bar must return HTCAPTION (for Aero Tear-Off & top double-click restore).
        var maxDrag = Find("drag").BoundingRect;
        Check(HitTestDip(maxDrag.Center.X, 2) == HtCaption, "Maximized top edge over title bar must return HTCAPTION");

        var (mdx, mdy) = ClientDipToScreen(maxDrag.Center.X, maxDrag.Center.Y);
        SendMessageW(hwnd, WmNcLButtonDblClk, HtCaption, PackPoint(mdx, mdy));
        await Idle();
        Check(!window.IsMaximized && Find("maxBtn").AriaLabel == "最大化", "Second double-click on title bar did not restore window");

        // Non-client click on maximize button (HTMAXBUTTON) must toggle maximize cleanly once.
        var maxBtnCenter = Find("maxBtn").BoundingRect.Center;
        var (mx, my) = ClientDipToScreen(maxBtnCenter.X, maxBtnCenter.Y);
        SendMessageW(hwnd, WmNcLButtonDown, HtMaxButton, PackPoint(mx, my));
        SendMessageW(hwnd, WmNcLButtonUp, HtMaxButton, PackPoint(mx, my));
        await Idle();
        Check(window.IsMaximized, "Non-client click on maximize button did not maximize once");

        var restoreBtnCenter = Find("maxBtn").BoundingRect.Center;
        var (rx, ry) = ClientDipToScreen(restoreBtnCenter.X, restoreBtnCenter.Y);
        SendMessageW(hwnd, WmNcLButtonDown, HtMaxButton, PackPoint(rx, ry));
        SendMessageW(hwnd, WmNcLButtonUp, HtMaxButton, PackPoint(rx, ry));
        await Idle();
        Check(!window.IsMaximized, "Non-client click on restore button did not restore once");

        // While a modal dialog is open, title bar hit-test must stay HTCLIENT so veil blocks dragging/maximizing.
        Show("测试弹窗", () => T("modal body", "small"));
        await Idle();
        var modalDrag = Find("drag").BoundingRect.Center;
        Check(HitTestDip(modalDrag.X, modalDrag.Y) == HtClient, "Modal dialog must keep title bar as HTCLIENT");
        Dismiss();
        await Idle();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Win32Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Win32Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    static extern nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [DllImport("user32.dll", ExactSpelling = true)]
    static extern nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ClientToScreen(nint hWnd, ref Win32Point lpPoint);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetWindowRect(nint hWnd, out Win32Rect lpRect);

    [DllImport("user32.dll", ExactSpelling = true)]
    static extern uint GetDpiForWindow(nint hWnd);
}
#endif
