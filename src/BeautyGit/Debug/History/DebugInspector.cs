#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckInspector(Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        Element Find(string css) => walk(Root!.RootElement).Single(e => e.HasClass(css));
        void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
        async Task Key(string css, PhysicalKey key)
        {
            Find(css).Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), key.ToString());
            await Task.Delay(200);
        }
        void CheckFolded()
        {
            Check(inspectorCollapsed && Find("toggleInspector").AriaLabel == Strings.ExpandPanel, "Missing restore action");
            Check(Find("inspector").BoundingRect.Height <= Find("detailHeader").BoundingRect.Height + 1, "Collapsed panel still takes space");
            Check(!walk(Root!.RootElement).Any(e => e.HasClass("splitDetails")), "Resize handle still active");
        }

        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_INSPECTOR") == "restore")
        {
            CheckFolded();
            await click("toggleInspector", 0);
            Check(expanded && !inspectorCollapsed && Find("inspector").HasClass("tall"), "Restore maximized height after restart");
            await capture("restored");
            return;
        }

        foreach (var width in new[] { 1440, 1080 })
        {
            HostWindow!.Resize(new Size(width, width == 1440 ? 900 : 660));
            foreach (var language in new[] { UiLocale.Simplified, UiLocale.Traditional, UiLocale.English })
            {
                UiLocale.Use(language);
                await capture($"open-{width}-{language}");
                var history = Find("historyRows").BoundingRect.Height;
                var original = Find("inspector").BoundingRect.Height;
                var toggle = Find("toggleInspector");
                Check(toggle.AriaLabel == Strings.CollapsePanel && toggle.BoundingRect.Right <= Find("detailHeader").BoundingRect.Right, "Collapse button clipped");
                await click("toggleInspector", 0);
                await capture($"folded-{width}-{language}");
                CheckFolded();
                Check(Find("historyRows").BoundingRect.Height > history, "History did not grow");
                await Key("toggleInspector", PhysicalKey.Enter);
                Check(!inspectorCollapsed && Math.Abs(Find("inspector").BoundingRect.Height - original) < 1, "Keyboard did not restore original height");
            }
        }
        UiLocale.Use(prefs.UiLanguage);
        await Key("splitDetails", PhysicalKey.ArrowUp);
        var height = Find("inspector").BoundingRect.Height;
        await click("inspect1", 0);
        var path = detailPath;
        await click("toggleInspector", 0);
        await click("inspect1", 0);
        Check(!inspectorCollapsed && detailTab == 1 && path != null && path == detailPath && Find("inspector").BoundingRect.Height == height, "Restore file and custom height");
        await click("toggleInspector", 0);
        await click("inspect2", 0);
        Check(!inspectorCollapsed && detailTab == 2, "Open file tree from folded header");
        await click("toggleInspector", 0);
        await click("commitRow", 1);
        CheckFolded();
        await click("resizeInspector", 0);
        Check(!inspectorCollapsed && expanded, "Maximize directly from collapsed state");
        await click("toggleInspector", 0);
        CheckFolded();
        await capture("save-folded");
    }
}
#endif
