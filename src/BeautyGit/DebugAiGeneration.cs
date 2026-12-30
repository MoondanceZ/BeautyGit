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
        if (Directory.Exists(repoDir)) throw new IOException("请使用新的 AI 差异测试目录。");
        var source = await Repository.Init(repoDir);
        async Task<string> Git(params string[] args) => (await Runner.Run(repoDir, GitInstallation.Executable, args)).Require().Trim();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await Git("config", "core.hooksPath", Path.Combine(output, "nohooks"));
        await source.SetIdentity("林雨", "demo@example.invalid");

        void Write(string rel, string content)
        {
            string full = source.WorkPath(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        Write("README.md", "# Demo\n");
        await Git("add", "README.md");
        await Git("commit", "-m", "init");

        // 1. Create a 34-file >120KB staged change + lockfile (reproducing screenshot scenario)
        Write("src/api/index.ts", "export interface StatusNumberItem { Status: number; StatusText?: string; }\n");
        Write("package-lock.json", string.Concat(Enumerable.Range(0, 500).Select(i => $"\"pkg-{i}\": {{\"version\": \"1.0.{i}\"}},\n")));
        for (int i = 0; i < 23; i++)
            Write($"src/views/item-{i:D2}.ts", $"export const item{i} = {i};\n");
        for (int i = 0; i < 9; i++)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"// Component {i}");
            for (int line = 0; line < 260; line++)
                sb.AppendLine($"export const c_{i}_{line} = 'customer-service-{i}-{line}-{new string('a', 36)}';");
            Write($"src/components/Panel{i}.vue", sb.ToString());
        }
        await Git("add", "-A");

        // Local loopback OpenAI-compatible mock server.
        var requests = new List<string>();
        int delayMs = 0;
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
                try { ctx = await server.GetContextAsync().WaitAsync(serverStop.Token); }
                catch { break; }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        string bodyText;
                        using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                            bodyText = await reader.ReadToEndAsync(serverStop.Token);
                        string prompt = "";
                        try
                        {
                            using var doc = JsonDocument.Parse(bodyText);
                            prompt = doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString() ?? "";
                        }
                        catch { }
                        lock (requests) requests.Add(prompt);
                        int wait = Volatile.Read(ref delayMs);
                        if (wait > 0) await Task.Delay(wait, serverStop.Token);
                        string reply = prompt.Contains("只总结这批代码变更的技术要点")
                            ? "- 更新服务模块核心处理逻辑与数据结构"
                            : prompt.Contains("分批代码差异摘要")
                                ? "feat(customer-service): 汇总更新客服与多模块服务逻辑"
                                : "feat(customer-service): 新增客服工作台组件并更新接口类型";
                        string json = "{\"choices\":[{\"message\":{\"content\":\"" + JsonEncodedText.Encode(reply) + "\"}}]}";
                        byte[] payload = Encoding.UTF8.GetBytes(json);
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json; charset=utf-8";
                        ctx.Response.ContentLength64 = payload.Length;
                        await ctx.Response.OutputStream.WriteAsync(payload, serverStop.Token);
                        ctx.Response.Close();
                    }
                    catch { try { ctx.Response.Abort(); } catch { } }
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

            long time = Environment.TickCount64;
            async Task Idle(bool allowDialog = true)
            {
                for (int i = 0; i < 400 && (busy != "" || tabRead != null); i++) await Task.Delay(25);
                if (busy != "" || error != null) throw new Exception($"AI flow failed: title={title} busy={busy} error={error}");
                if (!allowDialog && dialog != null) throw new Exception($"Unexpected dialog: {title}");
                var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Root!.RequestAfterLayout(() => frame.TrySetResult());
                for (int i = 0; i < 20 && !frame.Task.IsCompleted; i++)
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
            async Task Tap(string css, bool inModal = false)
            {
                var point = Find(css, inModal).BoundingRect.Center;
                time += 700;
                foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
                    Root!.Input.DispatchPointer(new RawPointerEvent(type, PointerType.Mouse, 1, point, PointerButtons.Left,
                        type == RawPointerEventType.Down ? PointerButtons.Left : PointerButtons.None, KeyModifiers.None,
                        TimeSpan.FromMilliseconds(time += 45), 0, 0, 0, false));
                await Task.Delay(80);
            }
            async Task Key(PhysicalKey key, KeyModifiers mods = KeyModifiers.None)
            {
                foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                    Root!.Input.DispatchKey(new RawKeyEvent(type, key, mods, false, 0,
                        TimeSpan.FromMilliseconds(time += 45)), key.ToString());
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
                if (offset.X > eps || offset.Y > eps || panel.BoundingRect.Top < 0 ||
                    panel.BoundingRect.Height > HostWindow!.ClientSize.Height * 0.9 + 1 ||
                    Find("cancelDialog", inModal: true).BoundingRect.Top < body.BoundingRect.Bottom)
                    throw new Exception($"{tag} modal overflow {offset}, panel={panel.BoundingRect}, body={body.BoundingRect}");
                File.AppendAllText(Path.Combine(output, "ai-ui.log"), $"{tag} OK ({panel.BoundingRect.Width:F0}x{panel.BoundingRect.Height:F0})\n");
            }

            // Flow 1: 34 files + lockfile -> direct generation without blocking dialog, compacted toast
            await Tap("aiDraft");
            await Idle(allowDialog: false);
            if (requests.Count != 1 || requests[0].Length > 100_100 || !requests[0].Contains("变更概览") || requests[0].Contains("pkg-100"))
                throw new Exception($"Flow 1 prompt mismatch: count={requests.Count}, len={requests.FirstOrDefault()?.Length}");
            if (!commit.Contains("客服工作台") || toasts.All(t => !t.Message.Contains("已精简")))
                throw new Exception($"Flow 1 draft/toast mismatch: commit={commit}, toasts={string.Join('|', toasts.Select(t => t.Message))}");
            using (var snap = Root!.CaptureSnapshot()!)
                AwAUI.Imaging.PngCodec.Save(snap, Path.Combine(output, "flow1-34files-normal.png"));
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), $"flow1-34files OK: {toasts.Last().Message} | {toasts.Last().Details}\n");

            // Flow 2: Add extreme mega-commit (>360KB across 5 modules) -> triggers "暂存差异较大" dialog
            string[] modules = ["src/orders", "src/billing", "src/support", "src/analytics", "src/settings"];
            for (int i = 0; i < 18; i++)
            {
                var sb = new StringBuilder();
                for (int line = 0; line < 260; line++)
                    sb.AppendLine($"export function service_{i}_{line}(x: number) {{ return x + {line} + '{new string('m', 42)}'; }}");
                Write($"{modules[i % modules.Length]}/Service{i:D2}.ts", sb.ToString());
            }
            await Git("add", "-A");
            await Refresh();
            await Idle(allowDialog: false);

            // Check normal (1440x900) and compact (1080x660) layouts, mouse clicks, keyboard Tab/Space/Esc
            foreach (var compact in new[] { false, true })
            {
                string sz = compact ? "compact" : "normal";
                HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                await Task.Delay(200);
                int beforeReq = requests.Count;
                await Tap("aiDraft");
                await Idle();
                if (title != "暂存差异较大") throw new Exception($"Expected large diff dialog, got {title}");
                await InspectModal($"{sz}-largeDiff-compact");

                // Mouse click switching across all 3 modes
                await Tap("aiModeBatch", inModal: true);
                await InspectModal($"{sz}-largeDiff-batch");
                await Tap("aiModeSummaryOnly", inModal: true);
                await InspectModal($"{sz}-largeDiff-summary");

                // Keyboard: focus mode button, press Enter/Space to switch back to Compact, then Escape to cancel
                var compactBtn = Find("aiModeCompact", inModal: true);
                compactBtn.Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
                await Key(PhysicalKey.Enter);
                await Idle();
                if (!Find("aiModeCompact", inModal: true).HasClass("modeOn"))
                    throw new Exception("Keyboard Enter did not select Compact mode");
                await Key(PhysicalKey.Escape);
                await Idle(allowDialog: false);
                if (requests.Count != beforeReq) throw new Exception("Cancelled dialog should not send AI request");
                File.AppendAllText(Path.Combine(output, "ai-ui.log"), $"{sz}-keyboard-cancel OK\n");
            }

            // Flow 3: Map-Reduce (Batch) generation + existing draft preview dialog ("预览 AI 提交说明")
            HostWindow!.Resize(new Size(1080, 660));
            await Task.Delay(200);
            int preBatch = requests.Count;
            await Tap("aiDraft");
            await Idle();
            await Tap("aiModeBatch", inModal: true);
            await Tap("applyDialog", inModal: true);
            await Idle();
            if (title != "预览 AI 提交说明") throw new Exception($"Expected preview dialog with existing draft, got {title}");
            if (requests.Count - preBatch < 3) throw new Exception($"Expected batch + reduce calls, got {requests.Count - preBatch}");
            await InspectModal("compact-preview-after-batch");
            await Tap("applyDialog", inModal: true);
            await Idle(allowDialog: false);
            if (!commit.Contains("汇总更新客服")) throw new Exception($"Batch merge draft not applied: {commit}");
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), $"flow3-batch-preview OK: requests={requests.Count - preBatch}\n");

            // Flow 4: SummaryOnly mode (empty draft -> direct fill)
            Update(() => commit = "");
            int preSummary = requests.Count;
            await Tap("aiDraft");
            await Idle();
            await Tap("aiModeSummaryOnly", inModal: true);
            await Tap("applyDialog", inModal: true);
            await Idle(allowDialog: false);
            if (requests.Count != preSummary + 1 || requests.Last().Contains("@@ ") || !requests.Last().Contains("变更概览"))
                throw new Exception("SummaryOnly sent diff hunks or wrong request count");
            if (toasts.All(t => !t.Message.Contains("按文件清单")))
                throw new Exception("SummaryOnly toast missing");
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), "flow4-summaryOnly OK\n");

            // Flow 5: Sensitive file + large diff -> excludes .env.local cleanly
            Write(".env.local", "SECRET_TOKEN=demo-secret-123456\n");
            await Git("add", ".env.local");
            await Refresh();
            Update(() => commit = "");
            int preSens = requests.Count;
            await Tap("aiDraft");
            await Idle();
            if (title != "暂存差异较大") throw new Exception("Expected large diff dialog before sensitive review");
            await Tap("applyDialog", inModal: true);
            await Idle();
            if (title != "检查 AI 提交内容") throw new Exception($"Expected sensitive review dialog, got {title}");
            await InspectModal("compact-sensitive-review");
            await Tap("applyDialog", inModal: true);
            await Idle(allowDialog: false);
            if (requests.Count != preSens + 1 || requests.Last().Contains(".env.local") || requests.Last().Contains("demo-secret-123456"))
                throw new Exception("Excluded sensitive file leaked into AI prompt");
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), "flow5-sensitive-exclude OK\n");

            // Flow 6: Cancel in-flight request via Escape and via cancelAi button
            await Git("restore", "--staged", ".env.local");
            File.Delete(source.WorkPath(".env.local"));
            await Refresh();
            await Idle(allowDialog: false);
            Volatile.Write(ref delayMs, 6000);
            foreach (bool useButton in new[] { false, true })
            {
                Update(() => commit = "keep-original");
                await Tap("aiDraft");
                await Idle();
                await Tap("aiModeSummaryOnly", inModal: true);
                await Tap("applyDialog", inModal: true);
                for (int i = 0; i < 80 && aiRequest == null; i++) await Task.Delay(30);
                if (aiRequest == null) throw new Exception("Expected active AI request to cancel");
                if (useButton) await Tap("cancelAi");
                else await Key(PhysicalKey.Escape);
                await Idle(allowDialog: false);
                if (commit != "keep-original" || toasts.All(t => t.Message != "已取消"))
                    throw new Exception($"Cancel mid-flight ({(useButton ? "button" : "esc")}) failed: commit={commit}");
            }
            File.AppendAllText(Path.Combine(output, "ai-ui.log"), "flow6-cancel-inflight OK (esc + cancelAi button)\n");
        }
        finally
        {
            serverStop.Cancel();
            server.Stop();
            try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        }
    }
}
#endif
