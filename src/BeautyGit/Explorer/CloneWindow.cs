using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BeautyGit;

public sealed partial class MainPage
{
    internal sealed partial class CloneWindow : Component
    {
        const int DwmCaptionColor = 35;
        const int DwmTextColor = 36;

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in int color, int size);

        readonly WindowColors palette = new();
        readonly Preferences settings;
        readonly string fontsStyle;
        string source = "",
            parent = Program.StartPath!,
            folder = "",
            branch = "";
        bool customName,
            closeAfterCancel;
        string? problem,
            cloned;
        CancellationTokenSource? running;
        string phase = "";
        int? percent;

        public CloneWindow()
        {
            var profile = StartupProfile.Take();
            var fonts = profile.Settings.Fonts;
            settings = profile.Settings;
            fontsStyle = FontStyle(fonts, UiFaces.Contains(fonts.UiFamily) ? fonts.UiFamily : "", "");
            problem = profile.Error;
        }

        protected override string GlobalStyleSheet =>
            Resource("BeautyGit.App.css") + "\n" + Resource("BeautyGit.Operations.css") + "\n" + Resource("BeautyGit.CloneWindow.css") + "\n" + Resource("BeautyGit.Theme.css");

        protected override void OnMount()
        {
            HostWindow!.Host!.EnableSynchronizationContext();
            palette.Attach(HostWindow, OnSystemTheme);
            ApplyTheme();
            HostWindow.ClosingRequested += Closing;
            Root!.Input.PreviewKeyDown += KeyDown;
#if DEBUG
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_CLONE") is { Length: > 0 } output
                && Projects.Paths.Equals(Path.GetDirectoryName(output), Path.GetFullPath(".work/explorer-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
                && Projects.Paths.Equals(parent, Path.Combine(output, "checkouts"))
            )
                _ = CheckCloneWindow(output);
#endif
        }

        void OnSystemTheme(bool dark)
        {
            if (!palette.SystemChanged(dark) || !IsMounted)
                return;
            ApplyTheme();
            Invalidate();
        }

        void ApplyTheme()
        {
            palette.Resolve(settings, HostWindow);
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && HostWindow!.TryGetPlatformHandle()?.Handle is nint hwnd && hwnd != 0)
            {
                // DWM expects COLORREF (BGR).
                if (
                    DwmSetWindowAttribute(
                        hwnd,
                        DwmCaptionColor,
                        palette.Black ? 0
                            : palette.Dark ? 0x332218
                            : 0xffffff,
                        sizeof(int)
                    ) == 0
                )
                    DwmSetWindowAttribute(
                        hwnd,
                        DwmTextColor,
                        palette.Black ? 0xffffff
                            : palette.Dark ? 0xfff5ee
                            : 0x211b17,
                        sizeof(int)
                    );
            }
        }

        protected override void OnUnmount()
        {
            palette.Detach(OnSystemTheme);
            if (HostWindow is { } window)
                window.ClosingRequested -= Closing;
            Root!.Input.PreviewKeyDown -= KeyDown;
            running?.Cancel();
        }

        void Closing(WindowClosingEventArgs e)
        {
            if (running == null)
                return;
            e.Cancel = true;
            closeAfterCancel = true;
            Cancel();
        }

        void Cancel()
        {
            if (running == null)
                HostWindow!.Close();
            else
            {
                running.Cancel();
                Invalidate();
            }
        }

        void KeyDown(KeyEvent e)
        {
            if (e.Key != "Escape" || e.IsComposing)
                return;
            e.StopPropagation();
            e.PreventDefault();
            if (!e.IsRepeat)
                Cancel();
        }

        string? Destination
        {
            get
            {
                var root = parent.Trim().Trim('"');
                var name = folder.Trim();
                if (!Path.IsPathFullyQualified(root) || name.Length == 0 || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    return null;
                return LaunchCommand.NormalizePath(Path.Combine(root, name));
            }
        }

        void SetSource(string value)
        {
            source = value;
            if (!customName)
                folder = LaunchCommand.InferCloneFolderName(value) ?? "";
        }

        async Task Browse(bool repository)
        {
            try
            {
                var picked = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = repository ? "选择本地仓库" : "选择目标目录" });
                if (!IsMounted || picked?.Path == null || running != null || cloned != null)
                    return;
                if (repository)
                    SetSource(picked.Path);
                else
                    parent = picked.Path;
                problem = null;
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
            if (IsMounted)
                Invalidate();
        }

        Node Row(string label, string value, string placeholder, Action<string> change, bool? browse = null)
        {
            var input = new Input
            {
                Key = label,
                Class = value.Length == 0 ? "edit emptyInput" : "edit",
                AriaLabel = label,
                Value = value,
                Placeholder = placeholder,
                OnInput = e =>
                {
                    change(e.Value);
                    problem = null;
                    Invalidate();
                },
                OnKeyDown = e =>
                {
                    if (e.Key != "Enter" || e.IsComposing || e.IsRepeat || e.Modifiers != KeyModifiers.None)
                        return;
                    e.PreventDefault();
                    e.StopPropagation();
                    _ = StartClone();
                },
            };
            return Box(
                "line cloneRow",
                T(label, "small cloneLabel"),
                Box("grow", input),
                browse is bool fromDisk ? Tool(L.FolderOpen, fromDisk ? "选择本地仓库" : "选择目标目录", () => _ = Browse(fromDisk)) : null
            );
        }

        protected override Node Build()
        {
            var destination = cloned ?? Destination;
            var working = running != null;
            var done = cloned != null;
            var ready = destination != null && !string.IsNullOrWhiteSpace(source);
            var preview = problem ?? destination ?? (folder.Length > 0 ? "请检查目标目录和子目录名称。" : "填写仓库地址后自动生成子目录名。");
            var content =
                working || done
                    ? Status(destination!)
                    : Box(
                        "column cloneForm grow",
                        Row("仓库地址", source, "HTTPS、SSH 地址或本地路径", SetSource, true),
                        Row("目标目录", parent, "选择存放仓库的目录", s => parent = s, false),
                        Row("子目录名", folder, "默认使用仓库名", s =>
                        {
                            folder = s;
                            customName = s.Length > 0;
                        }),
                        Row("分支", branch, "默认分支（可选）", s => branch = s),
                        Box(
                            "line cloneHint",
                            Icon(problem == null ? L.Folder : L.CircleAlert, 14, problem == null ? "muted" : "error"),
                            Hint(preview, T(preview, "grow small wrap selectable " + (problem == null ? "muted" : "error")))
                        )
                    );
            var actions = Box(
                "line modalFooter cloneActions",
                Gap(),
                Btn(
                    done ? "关闭"
                        : working ? "取消克隆"
                        : "取消",
                    Cancel,
                    css: "outline cloneCancel"
                ),
                done ? Btn("打开文件夹", () => OpenResult(false), L.FolderOpen) : null,
                done ? Btn("打开仓库", () => OpenResult(true), L.ArrowUpRight, "primary cloneOpen")
                    : working ? null
                    : ready ? Btn("克隆", () => _ = StartClone(), L.Download, "primary cloneStart")
                    : Box("btn blockedAction", Icon(L.Download, 16), T("克隆"))
            );
            var root = Box(palette.Frame + " cloneWindow", content, actions);
            root.Style = palette.Style + fontsStyle;
            return root;
        }

        Node Status(string path)
        {
            var done = cloned != null;
            var stopping = running?.IsCancellationRequested == true;
            var bar = Box("cloneFill");
            bar.Style = $"width:{(done ? 100 : percent ?? 0)}%;";
            return Box(
                "column cloneStatus grow",
                Box(
                    "line",
                    done ? Icon(L.CircleCheck, 23, "accent") : Icon(L.LoaderCircle, 22, "accent actionRing"),
                    T(
                        done ? "克隆完成"
                            : stopping ? "正在取消"
                            : "正在克隆",
                        "headline"
                    ),
                    T(Path.GetFileName(path), "grow medium")
                ),
                T(path, "muted small wrap selectable"),
                Box("cloneTrack", bar),
                Box(
                    "line",
                    T(
                        problem
                            ?? (
                                done ? "仓库已保存到本地"
                                : stopping ? "正在停止 Git 进程"
                                : phase
                            ),
                        problem == null ? "small muted grow" : "small error grow"
                    ),
                    !done && !stopping && percent.HasValue ? T(percent + "%", "small accent medium") : null
                )
            );
        }

        // Git reports per-phase counts. A new phase may start at zero.
        void ShowProgress(string progress)
        {
            var line = progress.StartsWith("remote: ", StringComparison.Ordinal) ? progress[8..] : progress;
            var separator = line.IndexOf(':');
            if (separator < 0)
                return;
            var name = line[..separator] switch
            {
                "Enumerating objects" => "正在枚举对象",
                "Counting objects" => "正在统计对象",
                "Compressing objects" => "正在压缩对象",
                "Writing objects" => "正在发送对象",
                "Receiving objects" => "正在接收对象",
                "Resolving deltas" => "正在解析差异",
                "Updating files" or "Checking out files" => "正在检出文件",
                "Updating the index" => "正在更新索引",
                _ => "正在处理对象",
            };
            var details = line[(separator + 1)..].Trim();
            var end = details.IndexOf('%');
            percent = end > 0 && int.TryParse(details[..end], out var number) ? Math.Clamp(number, 0, 100) : null;
            phase = name + "  " + details[(end + 1)..].Trim().Trim('(', ')');
            Invalidate();
        }

        static async Task<string> CloneTo(string url, string path, string branch, CancellationToken token)
        {
            // Never remove or rename a pre-existing directory, even if initially empty.
            if (File.Exists(path) || Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
                throw new IOException("目标目录已存在且非空，请更换子目录名。");
            if (Directory.Exists(path))
                return (await Repository.Clone(url, path, token, branch)).Root;

            // Killing Git can leave a partial .git behind. Publish a new folder only after success.
            var temp = Path.Combine(Path.GetDirectoryName(path)!, ".beautygit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                await Repository.Clone(url, temp, token, branch);
                token.ThrowIfCancellationRequested();
            }
            catch
            {
                try
                {
                    Directory.Delete(temp, recursive: true);
                }
                catch (DirectoryNotFoundException) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new IOException($"克隆未完成，请检查临时目录 {temp}", ex);
                }
                throw;
            }
            try
            {
                Directory.Move(temp, path);
                return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"无法使用目标目录，已克隆的仓库保留在 {temp}", ex);
            }
        }

        async Task StartClone()
        {
            if (running != null || cloned != null || Destination is not { } path || string.IsNullOrWhiteSpace(source))
                return;
            using var stop = running = new CancellationTokenSource();
            using var trace = new ExecutionTrace();
            var url = source.Trim().Trim('"');
            var selectedBranch = branch;
            problem = null;
            phase = "正在连接仓库";
            percent = null;
            Invalidate();
            try
            {
                var job = Task.Run(() => CloneTo(url, path, selectedBranch, stop.Token), stop.Token);
                var revision = 0;
                while (!job.IsCompleted)
                {
                    await Task.WhenAny(job, Task.Delay(100));
                    if (trace.Revision == revision || stop.IsCancellationRequested)
                        continue;
                    revision = trace.Revision;
                    ShowProgress(trace.Current.Progress);
                }
                cloned = await job;
            }
            catch (OperationCanceledException)
            {
                problem = "已取消克隆。重试前请检查目标目录。";
            }
            catch (Exception ex)
            {
                problem = ex switch
                {
                    TimeoutException => "连接超时，请检查网络后重试。",
                    InvalidOperationException when ex.Message.Contains("Remote branch") => "找不到指定分支，请检查分支名。",
                    InvalidOperationException when ex.Message.Contains("Authentication failed") || ex.Message.Contains("Permission denied") =>
                        "身份验证失败，请检查 Git 凭据或仓库权限。",
                    InvalidOperationException => "克隆失败，请检查仓库地址、访问权限和网络连接。",
                    _ => ex.Message,
                };
            }
            finally
            {
                running = null;
                if (IsMounted)
                {
                    if (closeAfterCancel)
                        HostWindow!.Close();
                    else
                        Invalidate();
                }
            }
        }

        void OpenResult(bool inApp)
        {
            try
            {
                var exe = inApp ? Environment.ProcessPath! : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                var start = new ProcessStartInfo(exe) { UseShellExecute = false };
                if (inApp)
                    start.ArgumentList.Add("open");
                start.ArgumentList.Add(cloned!);
                Process.Start(start)?.Dispose();
                if (inApp)
                    HostWindow!.Close();
            }
            catch (Exception ex)
            {
                problem = ex.Message;
                Invalidate();
            }
        }
    }
}
