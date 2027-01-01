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
            HostWindow.Title = Strings.CloneRepositoryBeautyGit;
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
                var picked = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = repository ? Strings.SelectLocalRepository : Strings.SelectDestination });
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
                browse is bool fromDisk ? Tool(L.FolderOpen, fromDisk ? Strings.SelectLocalRepository : Strings.SelectDestination, () => _ = Browse(fromDisk)) : null
            );
        }

        protected override Node Build()
        {
            var destination = cloned ?? Destination;
            var working = running != null;
            var done = cloned != null;
            var ready = destination != null && !string.IsNullOrWhiteSpace(source);
            var preview = problem ?? destination ?? (folder.Length > 0 ? Strings.CheckTheDestinationAndSubfolderName : Strings.TheRepositoryURLSetsTheDefaultSubfolder);
            var content =
                working || done
                    ? Status(destination!)
                    : Box(
                        "column cloneForm grow",
                        Row(Strings.RepositoryURL, source, Strings.HTTPSSSHOrLocalPath, SetSource, true),
                        Row(Strings.Destination, parent, Strings.ChooseWhereToClone, s => parent = s, false),
                        Row(Strings.Subfolder, folder, Strings.RepositoryNameByDefault, s =>
                        {
                            folder = s;
                            customName = s.Length > 0;
                        }),
                        Row(Strings.Branch, branch, Strings.DefaultBranchOptional, s => branch = s),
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
                    done ? Strings.Close
                        : working ? Strings.CancelClone
                        : Strings.Cancel,
                    Cancel,
                    css: "outline cloneCancel"
                ),
                done ? Btn(Strings.OpenFolder, () => OpenResult(false), L.FolderOpen) : null,
                done ? Btn(Strings.OpenRepository, () => OpenResult(true), L.ArrowUpRight, "primary cloneOpen")
                    : working ? null
                    : ready ? Btn(Strings.Clone, () => _ = StartClone(), L.Download, "primary cloneStart")
                    : Box("btn blockedAction", Icon(L.Download, 16), T(Strings.Clone))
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
                        done ? Strings.CloneComplete
                            : stopping ? Strings.Cancelling
                            : Strings.Cloning,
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
                                done ? Strings.RepositorySavedLocally
                                : stopping ? Strings.StoppingGit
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
                "Enumerating objects" => Strings.EnumeratingObjects,
                "Counting objects" => Strings.CountingObjects,
                "Compressing objects" => Strings.CompressingObjects,
                "Writing objects" => Strings.SendingObjects,
                "Receiving objects" => Strings.ReceivingObjects,
                "Resolving deltas" => Strings.ResolvingDeltas,
                "Updating files" or "Checking out files" => Strings.CheckingOutFiles,
                "Updating the index" => Strings.UpdatingIndex,
                _ => Strings.ProcessingObjects,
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
                throw new IOException(Strings.DestinationExistsAndIsNotEmptyChoose);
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
                    throw new IOException(Strings.CloneIncompleteCheckTheTemporaryFolder(temp), ex);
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
                throw new IOException(Strings.DestinationUnavailableClonedRepositoryKeptAt(temp), ex);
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
            phase = Strings.Connecting;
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
                problem = Strings.CloneCanceledCheckDestinationBeforeRetrying;
            }
            catch (Exception ex)
            {
                problem = ex switch
                {
                    TimeoutException => Strings.ConnectionTimedOutCheckYourNetworkAnd,
                    InvalidOperationException when ex.Message.Contains("Remote branch") => Strings.BranchNotFoundCheckTheBranchName,
                    InvalidOperationException when ex.Message.Contains("Authentication failed") || ex.Message.Contains("Permission denied") =>
                        Strings.AuthenticationFailedCheckGitCredentialsOrRepository,
                    InvalidOperationException => Strings.CloneFailedCheckTheURLAccessAnd,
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
