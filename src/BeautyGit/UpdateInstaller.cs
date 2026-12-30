using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace BeautyGit;

internal static class UpdateInstaller
{
    const string HelperName = "BeautyGit.Updater.exe";
    const string CleanupVariable = "BEAUTYGIT_FINISHED_UPDATE";

    static string HelperPath(Guid id) => Path.Combine(DownloadedUpdate.FolderFor(id), HelperName);

    internal static bool Installed(string executable)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = hive.OpenSubKey(@"Software\BeautyGit");
            if (
                key?.GetValue("InstallFolder") is string folder
                && Path.IsPathFullyQualified(folder)
                && Path.GetFullPath(Path.Combine(folder, "BeautyGit.exe")).Equals(executable, StringComparison.OrdinalIgnoreCase)
            )
                return true;
        }
        return false;
    }

    // Run a copy of the native single-file client. It must not hold the installed executable open during the upgrade.
    internal static async Task<Process> Prepare(DownloadedUpdate update, CancellationToken token)
    {
        var helper = HelperPath(update.Id);
        await Task.Run(() => File.Copy(Environment.ProcessPath!, helper), token);
        var start = new ProcessStartInfo(helper)
        {
            WorkingDirectory = update.Folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            ArgumentList = { "--apply-update", update.Id.ToString("N"), Environment.ProcessId.ToString(), update.Asset.Sha256! },
        };
        var process = Process.Start(start) ?? throw new IOException("无法启动更新程序。");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var result = await process.StandardOutput.ReadLineAsync(timeout.Token);
            if (result != "ready")
                throw new IOException(result ?? "更新程序未能启动。");
            return process;
        }
        catch
        {
            process.StandardInput.Close();
            process.Dispose();
            throw;
        }
    }

    internal static async Task Abort(Process worker, Guid id)
    {
        using (worker)
        {
            worker.StandardInput.Close();
            await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        File.Delete(HelperPath(id));
    }

    internal static void Cleanup(Guid id)
    {
        _ = Task.Run(async () =>
        {
            for (var i = 0; i < 20; i++)
            {
                try
                {
                    var directory = DownloadedUpdate.FolderFor(id);
                    if (!Directory.Exists(directory) || File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
                        return;
                    File.Delete(HelperPath(id));
                    File.Delete(Path.Combine(directory, "BeautyGit.msi"));
                    File.Delete(Path.Combine(directory, "BeautyGit.zip"));
                    Directory.Delete(directory);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(250);
                }
            }
        });
    }

    internal static void CleanupPrevious()
    {
        if (Guid.TryParseExact(Environment.GetEnvironmentVariable(CleanupVariable), "N", out var id))
        {
            Environment.SetEnvironmentVariable(CleanupVariable, null);
            Cleanup(id);
        }
    }

    // The helper takes its target from the running parent, never from the command line or archive.
    internal static int Apply(string[] args)
    {
        if (
            args is not ["--apply-update", var key, var pid, var digest]
            || !Guid.TryParseExact(key, "N", out var id)
            || !int.TryParse(pid, out var parentId)
            || !HelperPath(id).Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
        )
            return 1;
        string? target = null,
            file = null,
            staged = null,
            backup = null;
        var exited = false;
        try
        {
            using var parent = Process.GetProcessById(parentId);
            target = parent.MainModule?.FileName ?? throw new IOException("找不到正在运行的 BeautyGit。");
            if (!Path.GetFileName(target).Equals("BeautyGit.exe", StringComparison.OrdinalIgnoreCase))
                return 1;
            var installed = Installed(target);
            file = Path.Combine(DownloadedUpdate.FolderFor(id), installed ? "BeautyGit.msi" : "BeautyGit.zip");
            using var package = File.OpenRead(file);
            if (!Convert.ToHexString(SHA256.HashData(package)).Equals(digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新文件已更改，请重新下载。");

            if (!installed)
            {
                staged = $"{target}.{id:N}.new";
                backup = $"{target}.{id:N}.bak";
                package.Position = 0;
                ExtractPortable(package, staged);
            }
            Console.WriteLine("ready");
            if (Console.ReadLine() != "install" || !parent.WaitForExit(60000))
                return 1;
            exited = true;
            if (installed)
                InstallMsi(file, Path.GetDirectoryName(target)!);
            else
                File.Replace(staged!, target, backup);
            Restart(target, id);
            if (backup != null)
                TryDelete(backup);
            return 0;
        }
        catch (Exception ex)
        {
            if (!exited)
            {
                Console.WriteLine(ex.Message);
                return 1;
            }

            MessageBoxW(0, "更新未完成。\n" + ex.Message, "BeautyGit", 0x10);
            try
            {
                if (backup != null && File.Exists(backup))
                    File.Move(backup, target!, true);
                Restart(target!, id);
            }
            catch (Exception retry)
            {
                MessageBoxW(0, "请手动启动 BeautyGit。\n" + retry.Message, "BeautyGit", 0x10);
            }
            return 1;
        }
        finally
        {
            if (staged != null)
                TryDelete(staged);
            if (exited && file != null)
                TryDelete(file);
        }
    }

    static void ExtractPortable(Stream package, string staged)
    {
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, true);
        if (archive.Entries is not [{ FullName: "BeautyGit.exe", Length: > 0 and <= 512 * 1024 * 1024 } entry])
            throw new InvalidDataException("便携版压缩包内容无效。");
        using var source = entry.Open();
        using var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        source.CopyTo(output);
        if (output.Length != entry.Length)
            throw new InvalidDataException("便携版解压不完整。");
    }

    static void InstallMsi(string package, string folder)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Environment.SystemDirectory,
            ArgumentList = { "/i", package, $"INSTALLFOLDER={folder}", "/passive", "/norestart" },
        };
        using var installer = Process.Start(start) ?? throw new IOException("无法启动 Windows 安装程序。");
        installer.WaitForExit();
        if (installer.ExitCode is not (0 or 3010))
            throw new IOException($"Windows 安装程序退出码 {installer.ExitCode}。");
    }

    static void Restart(string target, Guid id)
    {
        var start = new ProcessStartInfo(target) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)! };
        start.Environment[CleanupVariable] = id.ToString("N");
        using var process = Process.Start(start) ?? throw new IOException("无法重新启动 BeautyGit。");
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int MessageBoxW(nint owner, string message, string title, uint flags);
}
