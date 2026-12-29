using System.Diagnostics;
using System.Text;

namespace BeautyGit.Core;

/// <summary>Runs a child with explicit arguments, bounded output and no shell parsing.</summary>
public static class Runner
{
    public static async Task<CommandResult> Run(string cwd, string exe, IEnumerable<string> args,
        string? input = null, CancellationToken ct = default, int timeoutSeconds = 90, int maxChars = 8_000_000,
        bool keepCommitMessage = false,string? rebaseTodoFile=null,string? indexFile=null,bool invariantOutput=false,bool background=false,bool localOnly=false,
        Action<string>? stdoutLine=null)
    {
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo(exe) {
            WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        foreach (var name in new[]{"GIT_DIR","GIT_WORK_TREE","GIT_INDEX_FILE","GIT_COMMON_DIR","GIT_OBJECT_DIRECTORY","GIT_PREFIX"})
            info.Environment.Remove(name);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        if(localOnly)info.Environment["GIT_NO_LAZY_FETCH"]="1";
        if(invariantOutput)info.Environment["LC_ALL"]=info.Environment["LANGUAGE"]="C";
        if(background)
        {
            info.Environment["GCM_INTERACTIVE"]="never";
            info.Environment["SSH_ASKPASS_REQUIRE"]="never";
            info.Environment["GIT_ASKPASS"]="";
        }
        if(indexFile!=null)info.Environment["GIT_INDEX_FILE"]=indexFile;
        if(keepCommitMessage)
        {
            // Git appends the editor filename as $1. The message is always file data,
            // never a shell fragment. Git retains the files across conflicts and restarts.
            info.Environment["GIT_EDITOR"]="""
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
        if(rebaseTodoFile!=null)
        {
            // Git appends the quoted path of its todo file to this fixed editor command.
            info.Environment["BEAUTYGIT_TODO"]=rebaseTodoFile.Replace('\\','/');
            info.Environment["GIT_SEQUENCE_EDITOR"]="""
                beauty_sequence() {
                    cp -- "$BEAUTYGIT_TODO" "$1" || return 1
                    test ! -d "$BEAUTYGIT_TODO.messages" || cp -R -- "$BEAUTYGIT_TODO.messages" "$(dirname "$1")/beautygit-messages"
                }; beauty_sequence
                """;
        }
        using var proc = Process.Start(info) ?? throw new InvalidOperationException($"未能启动 {exe}");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using var registration = limit.Token.Register(() => {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var stdout = stdoutLine==null?Read(proc.StandardOutput,maxChars):ReadLines(proc.StandardOutput,maxChars,stdoutLine);
        var stderr = Read(proc.StandardError, 64_000);
        try
        {
            if (!string.IsNullOrEmpty(input)) await proc.StandardInput.WriteAsync(input.AsMemory(), limit.Token);
            proc.StandardInput.Close();
        }
        catch (IOException) { /* A tool can exit before reading stdin. Report its actual stderr below. */ }
        try
        {
            await proc.WaitForExitAsync(limit.Token);
            var result = new CommandResult(proc.ExitCode, await stdout, await stderr);
            limit.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"运行 {Path.GetFileName(exe)} 超时");
        }
    }

    // Bound a single record instead of buffering a repository's entire log.
    // Drain stdout on a parser error so the child cannot block on a full pipe.
    static async Task<string> ReadLines(StreamReader stream,int limit,Action<string> accept)
    {
        var line=new StringBuilder();
        var buffer=new char[8192];
        Exception? failure=null;
        int count;
        while((count=await stream.ReadAsync(buffer))>0)
        {
            if(failure!=null)continue;
            try
            {
                for(int start=0;start<count;)
                {
                    int stop=Array.IndexOf(buffer,'\n',start,count-start);
                    int length=(stop<0?count:stop)-start;
                    if(line.Length+length>limit)throw new InvalidOperationException("单条记录超过读取上限。");
                    line.Append(buffer,start,length);
                    if(stop<0)break;
                    accept(line.ToString().TrimEnd('\r'));
                    line.Clear();start=stop+1;
                }
            }
            catch(Exception ex){failure=ex;}
        }
        if(failure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        if(line.Length>0)accept(line.ToString());
        return "";
    }

    private static async Task<string> Read(StreamReader stream, int limit)
    {
        var data = new StringBuilder();
        char[] buffer = new char[8192];
        bool excess = false;
        int n;
        while ((n = await stream.ReadAsync(buffer)) > 0)
        {
            if (data.Length + n <= limit) data.Append(buffer, 0, n);
            else excess = true;
        }
        if (excess) throw new InvalidOperationException("输出超过大小限制，请缩小变更范围后重试。");
        return data.ToString();
    }
}
