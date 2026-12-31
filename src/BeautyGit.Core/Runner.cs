using System.Buffers;
using System.Diagnostics;
using System.Text;

namespace BeautyGit.Core;

public sealed record BinaryCommandResult(int Code, byte[] Output, string Error);

/// <summary>Runs a child with explicit arguments, bounded output and no shell parsing.</summary>
public static class Runner
{
    public static async Task<BinaryCommandResult> RunBytes(
        string cwd,
        string exe,
        IEnumerable<string> args,
        CancellationToken ct = default,
        int timeoutSeconds = 30,
        int maxBytes = 20 * 1024 * 1024,
        bool localOnly = false
    )
    {
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardInputEncoding = utf8,
            StandardErrorEncoding = utf8,
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY", "GIT_PREFIX" })
            info.Environment.Remove(name);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        info.Environment["GIT_FLUSH"] = "0";
        if (localOnly)
            info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        using var step = ExecutionTrace.Start(info, localOnly);
        Process Start() => Process.Start(info) ?? throw new InvalidOperationException($"未能启动 {exe}");
        using var proc = await Task.Run(Start, ct).ConfigureAwait(false);
        proc.StandardInput.Close();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using var registration = limit.Token.Register(() =>
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var stdout = ReadBytes(proc.StandardOutput.BaseStream, maxBytes, limit.Token);
        var stderr = Read(proc.StandardError, 64_000, truncate: true);
        try
        {
            await proc.WaitForExitAsync(limit.Token);
            var result = new BinaryCommandResult(proc.ExitCode, await stdout, await stderr);
            if (step != null)
                step.ExitCode = result.Code;
            limit.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"运行 {Path.GetFileName(exe)} 超时");
        }
    }

    static async Task<byte[]> ReadBytes(Stream stream, int limit, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(16384);
        using var output = new MemoryStream();
        try
        {
            while (true)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (n == 0)
                    break;
                if (n > limit - output.Length)
                {
                    while (await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false) > 0) { }
                    throw new InvalidOperationException("文件超过预览大小限制。");
                }
                output.Write(buffer, 0, n);
            }
            return output.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static async Task<CommandResult> Run(
        string cwd,
        string exe,
        IEnumerable<string> args,
        string? input = null,
        CancellationToken ct = default,
        int timeoutSeconds = 90,
        int maxChars = 8_000_000,
        bool keepCommitMessage = false,
        string? rebaseTodoFile = null,
        string? indexFile = null,
        bool invariantOutput = false,
        bool background = false,
        bool localOnly = false,
        Action<string>? stdoutLine = null,
        Action<ReadOnlySpan<char>>? stdoutSpan = null,
        bool repositoryRead = false,
        bool nulDelimited = false,
        int? cliProvider = null
    )
    {
        if (stdoutLine != null)
        {
            if (stdoutSpan != null)
                throw new ArgumentException("只能指定一个逐行读取回调。");
            stdoutSpan = line => stdoutLine(line.ToString());
        }
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY", "GIT_PREFIX" })
            info.Environment.Remove(name);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        if (localOnly)
            info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        if (invariantOutput)
            info.Environment["LC_ALL"] = info.Environment["LANGUAGE"] = "C";
        // Repository reads consume the complete output or stream it in batches.
        if (repositoryRead || background && stdoutSpan != null)
            info.Environment.TryAdd("GIT_FLUSH", "0");
        if (background)
        {
            info.Environment["GCM_INTERACTIVE"] = "never";
            info.Environment["SSH_ASKPASS_REQUIRE"] = "never";
            info.Environment["GIT_ASKPASS"] = "";
        }
        if (indexFile != null)
            info.Environment["GIT_INDEX_FILE"] = indexFile;
        if (keepCommitMessage)
        {
            // Git appends the editor filename as $1. The message is always file data,
            // never a shell fragment. Git retains the files across conflicts and restarts.
            info.Environment["GIT_EDITOR"] = """
                beauty_message() {
                    d=$(git rev-parse --git-path rebase-merge) || return 1
                    test -d "$d/beautygit-messages" || return 0
                    line=$(tail -n 1 "$d/done") || return 1
                    case "$line" in
                        "reword "*)
                            id=$(printf '%s' "$line" | cut -d ' ' -f 2)
                            case "$id" in ''|*[!a-f0-9]*) return 1;; esac
                            cp -- "$d/beautygit-messages/$id" "$1";;
                    esac
                }; beauty_message
                """;
        }
        if (rebaseTodoFile != null)
        {
            // Git appends the quoted path of its todo file to this fixed editor command.
            info.Environment["BEAUTYGIT_TODO"] = rebaseTodoFile.Replace('\\', '/');
            info.Environment["GIT_SEQUENCE_EDITOR"] = """
                beauty_sequence() {
                    cp -- "$BEAUTYGIT_TODO" "$1" || return 1
                    test ! -d "$BEAUTYGIT_TODO.messages" || cp -R -- "$BEAUTYGIT_TODO.messages" "$(dirname "$1")/beautygit-messages"
                }; beauty_sequence
                """;
        }
        // Process.Start itself can block for several frames on Windows.
        // Keep read launches off the UI thread and honor cancellation while queued.
        using var step = ExecutionTrace.Start(info, background, cliProvider);
        Process Start() => Process.Start(info) ?? throw new InvalidOperationException($"未能启动 {exe}");
        using var proc = repositoryRead ? await Task.Run(Start, ct).ConfigureAwait(false) : Start();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using var registration = limit.Token.Register(() =>
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var stdout =
            stdoutSpan == null
                ? Read(proc.StandardOutput, maxChars, cli: cliProvider != null ? step : null, progress: ObserveIntegration(step))
                : ReadRecords(proc.StandardOutput, maxChars, stdoutSpan, nulDelimited ? '\0' : '\n');
        var stderr = step is { Network: true }
            ? ReadNetworkError(proc.StandardError, step)
            : Read(proc.StandardError, 64_000, truncate: true, cli: cliProvider != null ? step : null, progress: ObserveIntegration(step));
        try
        {
            if (!string.IsNullOrEmpty(input))
                await proc.StandardInput.WriteAsync(input.AsMemory(), limit.Token);
            proc.StandardInput.Close();
        }
        catch (IOException)
        { /* A tool can exit before reading stdin. Report its actual stderr below. */
        }
        try
        {
            await proc.WaitForExitAsync(limit.Token);
            var result = new CommandResult(proc.ExitCode, await stdout, await stderr);
            if (step != null)
                step.ExitCode = result.Code;
            limit.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"运行 {Path.GetFileName(exe)} 超时");
        }
    }

    // Git overwrites progress with CR, sometimes splitting a record across pipe reads.
    // Keep progress out of the error returned to callers, and continue draining after the error cap.
    static async Task<string> ReadNetworkError(StreamReader reader, ExecutionTrace.Step step)
    {
        const int limit = 64_000;
        var error = new StringBuilder();
        var line = new StringBuilder();
        var buffer = new char[4096];
        void Flush(char separator)
        {
            if (line.Length > 0 && !ExecutionTrace.ProgressLine(step, line.ToString()) && error.Length < limit)
            {
                error.Append(line, 0, Math.Min(line.Length, limit - error.Length));
                if (separator != '\0' && error.Length < limit)
                    error.Append('\n');
            }
            line.Clear();
        }
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) != 0)
            for (var i = 0; i < count; i++)
                if (buffer[i] is '\r' or '\n')
                    Flush(buffer[i]);
                else if (line.Length < limit)
                    line.Append(buffer[i]);
        Flush('\0');
        return error.ToString();
    }

    // A record may straddle any number of reads. Carry only the unfinished tail
    // and scan just the new characters. The callback never owns the buffer.
    static async Task<string> ReadRecords(StreamReader stream, int limit, Action<ReadOnlySpan<char>> accept, char separator)
    {
        var buffer = ArrayPool<char>.Shared.Rent(8192);
        var used = 0;
        try
        {
            while (true)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(used)).ConfigureAwait(false);
                if (count == 0)
                    break;
                int end = used + count,
                    start = 0;
                for (var scan = used; scan < end; scan = start)
                {
                    var pos = Array.IndexOf(buffer, separator, scan, end - scan);
                    if ((pos < 0 ? end : pos) - start > limit)
                        throw new InvalidOperationException("单条记录超过读取上限。");
                    if (pos < 0)
                        break;
                    ReadOnlySpan<char> record = buffer.AsSpan(start, pos - start);
                    accept(separator == '\n' ? record.TrimEnd('\r') : record);
                    start = pos + 1;
                }
                used = end - start;
                if (start > 0)
                    buffer.AsSpan(start, used).CopyTo(buffer);
                if (used == buffer.Length)
                {
                    var larger = ArrayPool<char>.Shared.Rent(checked(used + 1));
                    buffer.CopyTo(larger, 0);
                    ArrayPool<char>.Shared.Return(buffer, clearArray: true);
                    buffer = larger;
                }
            }
            if (used > 0)
                accept(buffer.AsSpan(0, used));
            return "";
        }
        catch
        {
            // Even after a parser error the child must be able to finish writing.
            while (await stream.ReadAsync(buffer.AsMemory()).ConfigureAwait(false) > 0) { }
            throw;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer, clearArray: true);
        }
    }

    // Observe a bounded prefix of each CR/LF-delimited line while leaving both
    // original streams unchanged for error handling and conflict detection.
    static Action<ReadOnlySpan<char>>? ObserveIntegration(ExecutionTrace.Step? step)
    {
        if (step is not { Integration: true })
            return null;
        var prefix = new StringBuilder();
        return chunk =>
        {
            foreach (var c in chunk)
            {
                if (c is '\r' or '\n')
                {
                    if (prefix.Length > 0)
                        ExecutionTrace.ProgressLine(step, prefix.ToString());
                    prefix.Clear();
                }
                else if (prefix.Length < 160)
                    prefix.Append(c);
            }
        };
    }

    // Small commands usually fit one rental. Keep larger outputs in fixed-size
    // blocks and copy once into the returned string, never into a growing array.
    private static async Task<string> Read(StreamReader stream, int limit, bool truncate = false, ExecutionTrace.Step? cli = null, Action<ReadOnlySpan<char>>? progress = null)
    {
        var buffer = ArrayPool<char>.Shared.Rent(8192);
        List<char[]>? blocks = null;
        int total = 0,
            used = 0;
        try
        {
            while (true)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(used)).ConfigureAwait(false);
                if (n == 0)
                    break;
                progress?.Invoke(buffer.AsSpan(used, n));
                // CLI output may echo the entire prompt. Only report activity, never its text.
                cli?.Report(truncate ? $"已接收 {total + n:N0} 个日志字符" : $"已接收 {total + n:N0} 个输出字符", "cli");
                if (n > limit - total)
                {
                    if (!truncate)
                    {
                        while (await stream.ReadAsync(buffer.AsMemory()).ConfigureAwait(false) > 0) { }
                        throw new InvalidOperationException("输出超过大小限制，请缩小变更范围后重试。");
                    }
                    var keep = limit - total;
                    total += keep;
                    used += keep;
                    if (used > 0 && char.IsHighSurrogate(buffer[used - 1]))
                    {
                        used--;
                        total--;
                    }
                    var drain = ArrayPool<char>.Shared.Rent(8192);
                    try
                    {
                        while (await stream.ReadAsync(drain.AsMemory()).ConfigureAwait(false) > 0) { }
                    }
                    finally
                    {
                        ArrayPool<char>.Shared.Return(drain, clearArray: true);
                    }
                    break;
                }
                total += n;
                used += n;
                if (used < buffer.Length)
                    continue;
                var next = ArrayPool<char>.Shared.Rent(32768);
                (blocks ??= []).Add(buffer);
                buffer = next;
                used = 0;
            }
            if (blocks == null)
                return new string(buffer, 0, used);
            return string.Create(total, (blocks, buffer), static (dest, state) =>
            {
                foreach (var block in state.blocks)
                {
                    block.CopyTo(dest);
                    dest = dest[block.Length..];
                }
                state.buffer.AsSpan(0, dest.Length).CopyTo(dest);
            });
        }
        finally
        {
            if (blocks != null)
                foreach (var block in blocks)
                    ArrayPool<char>.Shared.Return(block, clearArray: true);
            ArrayPool<char>.Shared.Return(buffer, clearArray: true);
        }
    }
}
