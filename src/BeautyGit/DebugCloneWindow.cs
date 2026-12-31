#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    internal sealed partial class CloneWindow
    {
        async Task CheckCloneWindow(string output)
        {
            Size? initialSize = null;
            IEnumerable<Element> Walk(Element e)
            {
                yield return e;
                foreach (var child in e.Children)
                foreach (var item in Walk(child))
                    yield return item;
            }
            Element Find(string cls) => Walk(Root!.RootElement).First(e => e.HasClass(cls));
            void Check(bool ok, string label)
            {
                if (!ok)
                    throw new Exception(label + " / " + problem);
            }
            async Task Capture(string name)
            {
                await Task.Delay(240);
                initialSize ??= HostWindow!.ClientSize;
                Check(initialSize.Value.Equals(HostWindow!.ClientSize), $"克隆窗口在 {name} 阶段保持原尺寸");
                using var image = Root!.CaptureSnapshot()!;
                AwAUI.Imaging.PngCodec.Save(image, Path.Combine(output, "clone-" + name + ".png"));
            }
            async Task Enter(int index, string value)
            {
                var input = Walk(Root!.RootElement).OfType<InputElement>().ElementAt(index);
                input.Focus();
                input.SelectAll();
                Root!.Input.DispatchTextInput(value);
                await Task.Delay(150);
            }
            void Key(PhysicalKey key)
            {
                foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                    Root!.Input.DispatchKey(new RawKeyEvent(type, key, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), key.ToString());
            }
            async Task Wait()
            {
                for (var i = 0; running != null && i < 120; i++)
                    await Task.Delay(50);
                Check(running == null, "克隆操作未结束");
                await Task.Delay(180);
            }
            try
            {
                await Task.Delay(550);
                var root = Path.Combine(output, "RepoA");
                var target = Path.Combine(parent, "RepoA");
                using (var trace = new ExecutionTrace())
                {
                    await Repository.Clone(new Uri(root).AbsoluteUri, Path.Combine(parent, "default"), CancellationToken.None);
                    Check(trace.Lines().Any(line => line.Contains("Receiving objects:")), "读取真实 Git 克隆进度");
                }
                await Enter(0, "https://github.com/org/sample-demo.git");
                Check(Destination == Path.Combine(parent, "sample-demo"), "根据仓库地址推断目录");
                await Capture("form");
                await Enter(2, "existing");
                await Enter(0, new Uri(root).AbsoluteUri);
                Check(Destination == Path.Combine(parent, "existing"), "保留自定义子目录");
                var sentinel = Path.Combine(Directory.CreateDirectory(Destination!).FullName, "keep.txt");
                File.WriteAllText(sentinel, "keep");
                Key(PhysicalKey.Enter);
                await Wait();
                Check(problem != null && File.ReadAllText(sentinel) == "keep", "拒绝覆盖非空目录");
                await Capture("error");
                using (var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
                {
                    server.Start();
                    await Enter(0, $"http://{server.LocalEndpoint}/demo.git");
                    await Enter(2, "RepoA");
                    Root!.Input.DispatchClick(Find("cloneStart"));
                    using var client = await server.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    Check(running != null, "克隆期间显示进度");
                    ShowProgress("Receiving objects:  38% (38/100)");
                    await Capture("progress");
                    Check(percent == 38 && phase.Contains("接收对象"), "阶段进度");
                    Key(PhysicalKey.Escape);
                    await Wait();
                    Check(problem?.Contains("已取消") == true, "Esc 取消后返回表单");
                    Check(!Directory.Exists(target) && !Directory.EnumerateDirectories(parent, ".beautygit-*").Any(), "取消后可用相同目录重试");
                }
                await Enter(0, new Uri(root).AbsoluteUri);
                await Enter(3, "main");
                Key(PhysicalKey.Enter);
                await Wait();
                Check(cloned == target && File.Exists(Path.Combine(target, "hello.txt")), "克隆完成");
                Check(Find("cloneOpen").BoundingRect.Width > 0, "成功后可选择打开仓库");
                await Capture("done");
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(output, "clone-error.txt"), ex.ToString());
                Environment.ExitCode = 1;
            }
            finally
            {
                HostWindow!.Close();
            }
        }
    }
}
#endif
