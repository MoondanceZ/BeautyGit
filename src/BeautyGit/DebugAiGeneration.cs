#if DEBUG
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckAiDiffFlow(string output, Func<Element, IEnumerable<Element>> walk)
    {
        var repoDir = Path.Combine(output, "Demo");
        if (Directory.Exists(repoDir))
            throw new IOException("请使用新的 AI 差异测试目录。");
        var source = await Repository.Init(repoDir);
        async Task<string> Git(params string[] args) => (await Runner.Run(repoDir, GitInstallation.Executable, args)).Require().Trim();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await Git("config", "core.hooksPath", Path.Combine(output, "nohooks"));
        await source.SetIdentity("林雨", "demo@example.invalid");

        void Write(string rel, string content)
        {
            var full = source.WorkPath(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        Write("src/router/customerService.ts", "export const route = { title: '客服管理' };\n");
        await Git("add", "-A");
        await Git("commit", "-m", "init");

        // 1. Create a 34-file >600KB staged change + lockfile (reproducing real-world jsdh_admin_new scenario)
        Write("src/router/customerService.ts", "export const route = { title: '客服管理', permCode: 'CustomerServiceManage' };\n");
        Write("package-lock.json", string.Concat(Enumerable.Range(0, 600).Select(i => $"\"pkg-{i}\": {{\"version\": \"1.0.{i}\"}},\n")));
        for (var i = 0; i < 20; i++)
            Write($"src/helpers/item-{i:D2}.ts", $"export const item{i} = {i};\n");
        for (var i = 0; i < 12; i++)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"// Major Component {i}");
            for (var line = 0; line < 650; line++)
                sb.AppendLine($"export const c_{i}_{line} = 'customer-service-{i}-{line}-{new string('a', 40)}';");
            Write($"src/components/Panel{i:D2}.vue", sb.ToString());
        }
        await Git("add", "-A");

        // Local loopback OpenAI-compatible mock server.
        var requests = new List<string>();
        var delayMs = 0;
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        using var serverStop = new CancellationTokenSource();
        var serverTask = Task.Run(async () =>
        {
            while (!serverStop.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await server.GetContextAsync().WaitAsync(serverStop.Token);
                }
                catch
                {
                    break;
                }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        string bodyText;
                        using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                            bodyText = await reader.ReadToEndAsync(serverStop.Token);
                        var prompt = "";
                        try
                        {
                            using var doc = JsonDocument.Parse(bodyText);
                            prompt = doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString() ?? "";
                        }
                        catch { }
                        lock (requests)
                            requests.Add(prompt);
                        var wait = Volatile.Read(ref delayMs);
                        if (wait > 0)
                            await Task.Delay(wait, serverStop.Token);
                        var reply = "feat(customer-service): 新增客服工作台主要组件并补充路由权限";
                        var json = "{\"choices\":[{\"message\":{\"content\":\"" + JsonEncodedText.Encode(reply) + "\"}}]}";
                        var payload = Encoding.UTF8.GetBytes(json);
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json; charset=utf-8";
                        ctx.Response.ContentLength64 = payload.Length;
                        await ctx.Response.OutputStream.WriteAsync(payload, serverStop.Token);
                        ctx.Response.Close();
                    }
                    catch
                    {
                        try
                        {
                            ctx.Response.Abort();
                        }
                        catch { }
                    }
                });
            }
        });

        try
        {
            prefs.Avatars = prefs.DetailAvatars = false;
            prefs.Provider = 0;
            prefs.ApiBase = $"http://127.0.0.1:{port}/v1";
            prefs.Model = "mock-model";
            apiKey = "test-key";

            await Open(repoDir, "work");
            StopWorkspaceWatch();
            HostWindow!.Resize(new Size(1440, 900));
            await Task.Delay(250);

            var time = Environment.TickCount64;
            async Task Idle(bool allowDialog = true)
            {
                for (var i = 0; i < 400 && (busy != "" || tabRead != null); i++)
                    await Task.Delay(25);
                if (busy != "" || error != null)
                    throw new Exception($"AI flow failed: title={title} busy={busy} error={error}");
                if (!allowDialog && dialog != null)
                    throw new Exception($"Unexpected dialog: {title}");
                var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Root!.RequestAfterLayout(() => frame.TrySetResult());
                for (var i = 0; i < 20 && !frame.Task.IsCompleted; i++)
                {
                    Invalidate();
                    await Task.WhenAny(frame.Task, Task.Delay(200));
                }
            }
            Element Find(string css, bool inModal = false)
            {
                var scope = inModal ? walk(Root!.RootElement).First(e => e.HasClass("veil")) : Root!.RootElement;
                return walk(scope).First(e => e.HasClass(css));
            }
            bool HasToolTipParent(Element el)
            {
                for (var p = el.Parent; p != null; p = p.Parent)
                    if (p.GetType().Name.Contains("ToolTip", StringComparison.Ordinal))
                        return true;
                return false;
            }
            async Task Tap(string css, bool inModal = false)
            {
                var point = Find(css, inModal).BoundingRect.Center;
                time += 700;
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
                            TimeSpan.FromMilliseconds(time += 45),
                            0,
                            0,
                            0,
                            false
                        )
                    );
                await Task.Delay(80);
            }
            async Task Key(PhysicalKey key, KeyModifiers mods = KeyModifiers.None)
            {
                foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                    Root!.Input.DispatchKey(new RawKeyEvent(type, key, mods, false, 0, TimeSpan.FromMilliseconds(time += 45)), key.ToString());
                await Task.Delay(80);
            }
            async Task InspectModal(string tag)
            {
                await Idle();
                var panel = Find("modal", inModal: true);
                var body = Find("modalBody", inModal: true);
                var scroll = body.ScrollController ?? body.GetScrollContainer();
                var offset = scroll?.MaxOffset ?? default;
                using var img = Root!.CaptureElementSnapshot(panel, 1.25f)!;
                AwAUI.Imaging.PngCodec.Save(img, Path.Combine(output, tag + ".png"));
                const double eps = 0.001;
                if (
                    offset.X > eps
                    || offset.Y > eps
                    || panel.BoundingRect.Top < 0
                    || panel.BoundingRect.Height > HostWindow!.ClientSize.Height * 0.9 + 1
                    || Find("cancelDialog", inModal: true).BoundingRect.Top < body.BoundingRect.Bottom
                )
                    throw new Exception($"{tag} modal overflow {offset}, panel={panel.BoundingRect}, body={body.BoundingRect}");
                File.AppendAllText(Path.Combine(output, "ai-ui.log"), $"{tag} OK ({panel.BoundingRect.Width:F0}x{panel.BoundingRect.Height:F0})\n");
            }

            // Flow 1: Verify enabled AI button & template button have NO hover ToolTip
            if (HasToolTipParent(Find("aiDraft")))
                throw new Exception("Enabled AI button should not be wrapped in a hover ToolTip");
            if (walk(Find("draftToolbar")).Where(e => e.HasClass("draftTool")).Any(HasToolTipParent))
                throw new Exception("Labeled draft toolbar buttons should not show hover ToolTips");
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), "flow1-no-tooltips OK\n");

            // Flow 2: 34 files >600KB -> direct 1-click generation with ZERO large-diff popup!
            await Tap("aiDraft");
            await Idle(allowDialog: false);
            if (
                requests.Count != 1
                || requests[0].Length > 36_000
                || !requests[0].Contains("变更概览")
                || !requests[0].Contains("CustomerServiceManage")
                || requests[0].Contains("pkg-100")
            )
                throw new Exception($"Flow 2 prompt mismatch: count={requests.Count}, len={requests.FirstOrDefault()?.Length}");
            if (!commit.Contains("客服工作台") || toasts.All(t => !t.Message.Contains("已聚焦")))
                throw new Exception($"Flow 2 draft/toast mismatch: commit={commit}, toasts={string.Join('|', toasts.Select(t => t.Message))}");
            using (var snap = Root!.CaptureSnapshot()!)
                AwAUI.Imaging.PngCodec.Save(snap, Path.Combine(output, "flow2-34files-direct-normal.png"));
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), $"flow2-direct-600kb OK: len={requests[0].Length} | {toasts.Last().Message}\n");

            // Flow 3: Existing draft -> direct generation opens only "预览 AI 提交说明" (normal & compact 1080x660)
            foreach (var compact in new[] { false, true })
            {
                var sz = compact ? "compact" : "normal";
                HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                await Task.Delay(200);
                Update(() => commit = "chore: 已有草稿");
                await Tap("aiDraft");
                await Idle();
                if (title != "预览 AI 提交说明")
                    throw new Exception($"Expected preview dialog, got {title}");
                await InspectModal($"{sz}-preview-draft");
                if (!compact)
                {
                    await Key(PhysicalKey.Escape);
                    await Idle(allowDialog: false);
                    if (commit != "chore: 已有草稿")
                        throw new Exception("Escape did not preserve original draft");
                }
                else
                {
                    await Tap("applyDialog", inModal: true);
                    await Idle(allowDialog: false);
                    if (!commit.Contains("客服工作台"))
                        throw new Exception("Replace draft failed");
                }
            }
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), "flow3-preview-normal-and-compact OK\n");

            // Flow 4: Sensitive file (.env.local) still triggers "检查 AI 提交内容" and excludes cleanly
            Write(".env.local", "SECRET_TOKEN=demo-secret-123456\n");
            await Git("add", ".env.local");
            await Refresh();
            Update(() => commit = "");
            var preSens = requests.Count;
            await Tap("aiDraft");
            await Idle();
            if (title != "检查 AI 提交内容")
                throw new Exception($"Expected sensitive review dialog, got {title}");
            await InspectModal("compact-sensitive-review");
            await Tap("applyDialog", inModal: true);
            await Idle(allowDialog: false);
            if (requests.Count != preSens + 1 || requests.Last().Contains(".env.local") || requests.Last().Contains("demo-secret-123456"))
                throw new Exception("Excluded sensitive file leaked into AI prompt");
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), "flow4-sensitive-exclude OK\n");

            // Flow 5: In-flight cancel (verify cancelAi has no tooltip + cancel via Escape and cancelAi button)
            await Git("restore", "--staged", ".env.local");
            File.Delete(source.WorkPath(".env.local"));
            await Refresh();
            await Idle(allowDialog: false);
            Volatile.Write(ref delayMs, 6000);
            foreach (var useButton in new[] { false, true })
            {
                HostWindow!.Resize(useButton ? new Size(1080, 660) : new Size(1440, 900));
                Update(() => commit = "keep-original");
                await Tap("aiDraft");
                for (var i = 0; i < 80 && aiRequest == null; i++)
                    await Task.Delay(30);
                if (aiRequest == null)
                    throw new Exception("Expected active AI request to cancel");
                for (var i = 0; i < 80 && foregroundTrace?.Current.Command.StartsWith("POST") != true; i++)
                    await Task.Delay(30);
                await Task.Delay(600);
                if (
                    !Find("liveToggle").TextContent.Contains("POST /chat/completions · mock-model")
                    || Find("liveToggle").BoundingRect.Right > Find("openCommandLog").BoundingRect.Left
                )
                    throw new Exception("Expected safe model and operation in the footer");
                await Tap("liveToggle");
                var log = Find("livePanel").TextContent;
                if (!log.Contains("POST /chat/completions") || log.Contains(".env.local") || log.Contains("keep-original") || log.Contains("demo-secret"))
                    throw new Exception("Unexpected live log content");
                using (var snap = Root!.CaptureSnapshot()!)
                    AwAUI.Imaging.PngCodec.Save(snap, Path.Combine(output, useButton ? "compact-live.png" : "normal-live.png"));
                if (useButton)
                    await Tap("closeLive");
                else
                    await Key(PhysicalKey.Escape);
                if (expandedTrace != null || aiRequest == null)
                    throw new Exception("Closing the execution log must not cancel generation");
                var cancelBtn = Find("cancelAi");
                if (HasToolTipParent(cancelBtn))
                    throw new Exception("cancelAi button should not be wrapped in a hover ToolTip");
                if (useButton)
                    await Tap("cancelAi");
                else
                    await Key(PhysicalKey.Escape);
                await Idle(allowDialog: false);
                if (commit != "keep-original" || toasts.All(t => t.Message != "已取消"))
                    throw new Exception($"Cancel mid-flight ({(useButton ? "button" : "esc")}) failed: commit={commit}");
            }
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), "flow5-cancel-no-tooltip OK\n");
        }
        finally
        {
            serverStop.Cancel();
            server.Stop();
            try
            {
                await serverTask.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch { }
        }
    }
}
#endif
