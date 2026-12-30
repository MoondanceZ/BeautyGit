#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckCommandLog(string output, Func<Element, IEnumerable<Element>> walk)
    {
        StopWorkspaceWatch();
        long time = Environment.TickCount64;
        Element[] All(string cls)
        {
            var root = Root!.RootElement;
            var scope = walk(root).FirstOrDefault(e => e.HasClass("commandDialog")) ?? root;
            return walk(scope).Where(e => e.HasClass(cls)).ToArray();
        }
        Element Find(string cls) => All(cls).FirstOrDefault() ?? throw new Exception("Missing " + cls);
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new Exception(message);
            File.AppendAllText(Path.Combine(output, "checks.txt"), message + "\n");
        }
        async Task Tap(string cls)
        {
            // A repository can finish loading just before the next layout pass.
            for (int i = 0; i < 40 && All(cls).Length == 0; i++)
                await Task.Delay(50);
            var point = Find(cls).BoundingRect.Center;
            time += 800;
            foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        type,
                        PointerType.Mouse,
                        1,
                        point,
                        PointerButtons.Left,
                        type == RawPointerEventType.Down ? PointerButtons.Left : PointerButtons.None,
                        KeyModifiers.None,
                        TimeSpan.FromMilliseconds(time += 40),
                        0,
                        0,
                        0,
                        false
                    )
                );
            await Task.Delay(220);
        }
        async Task Key(PhysicalKey key)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(time += 40)), key.ToString());
            await Task.Delay(180);
        }
        async Task Capture(string name)
        {
            await Task.Delay(280);
            var modal = Find("commandDialog");
            using var image = Root!.CaptureElementSnapshot(modal, 1.25f)!;
            AwAUI.Imaging.PngCodec.Save(image, Path.Combine(output, name + ".png"));
            var body = Find("modalBody");
            Check(
                modal.BoundingRect.Bottom <= HostWindow!.ClientSize.Height
                    && modal.BoundingRect.Top >= 0
                    && ((body.ScrollController ?? body.GetScrollContainer())?.MaxOffset.Y ?? 0) < 1
                    && Find("logList").BoundingRect.Bottom <= body.BoundingRect.Bottom + 1,
                name + " · single scroll area and visible footer"
            );
        }
        await Tap("openCommandLog");
        Check(All("logEntry").Length > 0, "loaded repository commands");
        await Capture("real");
        await Tap("perfToggle");
        Check(All("perfRow").Length > 0, "session timing rows");
        await Capture("performance");
        await Tap("perfToggle");
        Check(All("logEntry").Length > 0 && All("perfRow").Length == 0, "return to commands");
        await Key(PhysicalKey.Escape);
        Check(dialog == null, "Escape closes log");
        lock (commands)
            commands.Clear();
        await Tap("openCommandLog");
        await Capture("empty");
        Check(All("copyLogs").Length == 0 && All("logEntry").Length == 0, "empty session");
        await Tap("modalClose");
        var at = DateTime.Today.AddHours(21).AddMinutes(58).AddSeconds(20);
        string second = Path.Combine(output, "Storefront");
        summaries[second] = new("main", 0, Technology.Empty with { Icon = "vue" });
        void Add(int ago, string name, string options, int ms, int code = 0, string? root = null) =>
            RecordCommand(new(root ?? repo!.Root, at.AddSeconds(-ago), TimeSpan.FromMilliseconds(ms), code, name, options));
        for (int i = 0; i < 210; i++)
            Add(300 - i, "status", "--porcelain=v1 -z --untracked-files=all", 20);
        Add(71, "log", "--all --date-order --decorate=full --decorate-refs-exclude=refs/remotes/*/HEAD -z -n --skip=0 --format=%H%x00%P%x00%an%x00%ae%x00%at%x00%D%x00%s", 84);
        Add(55, "config", "--local --get", 16, 1);
        Add(42, "ls-files", "--cached --others --exclude-standard --deduplicate -z", 23);
        Add(38, "fetch", "--all --prune", 1845, 128, second);
        Add(20, "status", "--porcelain=v1 --branch --untracked-files=all", 39, 0, second);
        Add(1, "show", "--no-ext-diff --no-textconv --no-show-signature --format= --diff-merges=first-parent -M", 52);
        Check(commands.Count == CommandLimit, "bounded session history");
        await Tap("openCommandLog");
        await Capture("commands");
        var header = Find("logHeading").BoundingRect;
        var panel = Find("logList");
        var scroll = panel.ScrollController ?? panel.GetScrollContainer()!;
        for (int i = 0; i < 5 && All("logEntry").Length < CommandLimit; i++)
        {
            scroll.JumpTo(0, scroll.MaxOffset.Y);
            await Task.Delay(240);
        }
        Check(All("logEntry").Length == CommandLimit && Find("logHeading").BoundingRect == header, "all records reachable with fixed headings");
        await Tap("logNonzero");
        Check(All("logEntry").Length == 2 && All("logError").Length == 1 && All("logNotice").Length == 1, "nonzero filter");
        Find("logSort").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
        await Key(PhysicalKey.Enter);
        Check(walk(Find("logEntry")).Any(e => e.HasClass("logNotice")), "keyboard changes time order");
        await Tap("logAll");
        var input = walk(Find("logToolbar")).OfType<InputElement>().Single();
        input.Focus();
        Root!.Input.DispatchTextInput("STOREFRONT");
        await Task.Delay(200);
        Check(All("logEntry").Length == 2, "search by repository");
        input.SelectAll();
        Root.Input.DispatchTextInput("no-such-command");
        await Task.Delay(200);
        Check(All("logEntry").Length == 0 && All("copyLogs").Length == 0, "empty search");
        await Tap("clear");
        await Tap("logSort");
        Check(All("logEntry").Length > 2 && All("copyLogs").Length == 1, "clear search restores results");
        HostWindow!.Resize(new Size(1080, 660));
        await Capture("compact");
        await Tap("logNonzero");
        await Capture("nonzero");
        Check(All("logEntry").Length == 2, "compact filter");
        input.Focus();
        Root!.Input.DispatchTextInput("--prune");
        await Task.Delay(200);
        Check(All("logEntry").Length == 1 && All("logError").Length == 1, "match options in filtered logs");
        Find("perfToggle").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
        await Key(PhysicalKey.Enter);
        Check(All("perfRow").Length > 0, "open compact performance panel by keyboard");
        await Capture("compact-performance");
        await Key(PhysicalKey.Escape);
        Check(dialog == null, "close filtered list");
    }
}
#endif
