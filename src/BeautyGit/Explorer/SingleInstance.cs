using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace BeautyGit;

internal sealed class SingleInstance : IDisposable
{
    readonly CancellationTokenSource stop = new();
    readonly string pipeName;
    readonly Action<LaunchCommand> onCommand;

    sealed class MutexGuard(Mutex mutex) : IDisposable
    {
        bool disposed;

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException) { }
            mutex.Dispose();
        }
    }

    SingleInstance(string pipeName, Action<LaunchCommand> onCommand)
    {
        this.pipeName = pipeName;
        this.onCommand = onCommand;
        _ = ListenAsync();
    }

    public static bool TryAcquireLock(string settingsPath, out IDisposable? guard)
    {
        var mutex = new Mutex(initiallyOwned: true, LaunchCommand.MutexNameFor(settingsPath), out var createdNew);
        if (createdNew)
        {
            guard = new MutexGuard(mutex);
            return true;
        }
        try
        {
            if (mutex.WaitOne(0))
            {
                guard = new MutexGuard(mutex);
                return true;
            }
        }
        catch (AbandonedMutexException)
        {
            guard = new MutexGuard(mutex);
            return true;
        }
        mutex.Dispose();
        guard = null;
        return false;
    }

    public static SingleInstance Start(string settingsPath, Action<LaunchCommand> onCommand) => new(LaunchCommand.PipeNameFor(settingsPath), onCommand);

    public static bool TryForwardWithRetry(string settingsPath, LaunchCommand command, int totalTimeoutMs = 2000)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(totalTimeoutMs * (Stopwatch.Frequency / 1000.0));
        while (true)
        {
            if (TryForward(settingsPath, command, connectTimeoutMs: 250))
                return true;
            if (Stopwatch.GetTimestamp() >= deadline)
                return false;
            Thread.Sleep(80);
        }
    }

    public static bool TryForward(string settingsPath, LaunchCommand command, int connectTimeoutMs = 400)
    {
        var name = LaunchCommand.PipeNameFor(settingsPath);
        try
        {
            using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            client.Connect(connectTimeoutMs);
            using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

            var pidLine = ReadLineWithTimeout(reader, 1200);
            if (OperatingSystem.IsWindows() && int.TryParse(pidLine, out var serverPid) && serverPid > 0)
                AllowSetForegroundWindow(serverPid);

            writer.Write(command.Serialize());
            var ack = ReadLineWithTimeout(reader, 2000);
            return ack == "OK";
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static string? ReadLineWithTimeout(StreamReader reader, int timeoutMs)
    {
        var task = reader.ReadLineAsync();
        return task.Wait(timeoutMs) ? task.Result : null;
    }

    async Task ListenAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
                );
                await server.WaitForConnectionAsync(stop.Token);
                _ = HandleClientAsync(server);
                server = null;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                await Task.Delay(150, stop.Token).ConfigureAwait(false);
            }
            finally
            {
                server?.Dispose();
            }
        }
    }

    async Task HandleClientAsync(NamedPipeServerStream server)
    {
        await using var stream = server;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

            await writer.WriteLineAsync(Environment.ProcessId.ToString().AsMemory(), timeout.Token);
            var actionLine = await reader.ReadLineAsync(timeout.Token);
            var pathLine = await reader.ReadLineAsync(timeout.Token);
            var command = LaunchCommand.Deserialize(actionLine, pathLine);
            await writer.WriteLineAsync("OK".AsMemory(), timeout.Token);
            if (command != null)
                onCommand(command);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool AllowSetForegroundWindow(int dwProcessId);
}
