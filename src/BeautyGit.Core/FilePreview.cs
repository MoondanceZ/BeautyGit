using System.Buffers;
using System.Text;

namespace BeautyGit.Core;

// Tree is a fixed revision, Git's stage-zero index prefix, or null for the working file.
public sealed record FileVersion(string Path,string? Tree,bool Deleted=false,bool Binary=false)
{
    public const string Index=":0";

    public static FileVersion At(Revision revision,FileDelta file)=>
        new(file.Path,file.Status=='D'?revision.Parents[0]:revision.Id,file.Status=='D',file.Binary);

    public static FileVersion At(BranchComparison pair,FileDelta file)
    {
        var side=file.Status=='D'?pair.Left:pair.Right;
        return new(file.Path,side.WorkingTree?null:side.Id,file.Status=='D',file.Binary);
    }

    public static FileVersion At(StashPreview stash,FileDelta file)
    {
        var entry=stash.Entry;
        string tree=file.Status=='D'?entry.Parents[0]:stash.Index?entry.Parents[1]:
            file.Status=='A'&&stash.Untracked.Contains(file.Path)?entry.Parents[2]:entry.Id;
        return new(file.Path,tree,file.Status=='D',file.Binary);
    }

    public static FileVersion At(Change file,bool staged,string? head)
    {
        bool deleted=(staged?file.Index:file.Tree)=='D';
        return new(file.Path,staged?(deleted?head??"HEAD":Index):(deleted?Index:null),deleted);
    }
}

public sealed record FilePreview(string Text,string? Message=null);

public sealed partial class Repository
{
    static volatile string? legacyCatFile;

    public async Task<FilePreview> ReadFile(FileVersion version,CancellationToken ct=default)
    {
        const int limit=1_048_576;
        const string tooLarge="文件超过 1 MiB，已跳过内容预览。";
        if(version.Binary)return new("","二进制文件");
        string text;
        if(version.Tree!=null)
        {
            string spec=version.Tree+":"+version.Path;
            if(spec.Contains('\0'))throw new ArgumentException("文件路径不能包含空字符。");
            // Size filtering and content now refer to the very same object,
            // even when another application updates the index during a read.
            string git=GitInstallation.Executable;
            if(legacyCatFile!=git)
            {
                var batch=await Run(["cat-file","--batch=%(objecttype)","-Z","--filter=blob:limit="+(limit+1)],spec+"\0",ct);
                if(batch.Code==129)legacyCatFile=git; // older Git lacking -Z or --filter
                else
                {
                    var raw=batch.Require().AsSpan();
                    if(raw.StartsWith("blob\0")&&raw.Length>=6&&raw[^1]=='\0')
                    {
                        var body=raw[5..^1];
                        if(body.Contains('\0'))return new("","二进制文件");
                        if(!body.IsEmpty&&body[0]=='\uFEFF')body=body[1..];
                        return body.IsEmpty?new("","空文件"):new(body.ToString());
                    }
                    if(raw.EndsWith(" excluded\0"))return new("",tooLarge);
                    // For missing objects and non-blobs preserve Git's error message.
                }
            }
            var size=(await Run(["cat-file","-s",spec],ct:ct)).Require();
            if(!long.TryParse(size,out long bytes)||bytes>limit)return new("",tooLarge);
            text=(await Run(["cat-file","blob",spec],ct:ct)).Require();
        }
        else
        {
            await using var file=new FileStream(CheckedFile(version.Path),FileMode.Open,FileAccess.Read,
                FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.Asynchronous);
            long size=file.Length;
            if(size>limit)return new("",tooLarge);
            var buffer=ArrayPool<byte>.Shared.Rent((int)size);
            try
            {
                var bytes=buffer.AsMemory(0,(int)size);
                await file.ReadExactlyAsync(bytes,ct).ConfigureAwait(false);
                if(bytes.Span.Contains((byte)0))return new("","二进制文件");
                var preamble=Encoding.UTF8.Preamble;
                text=Encoding.UTF8.GetString(bytes.Span.StartsWith(preamble)?bytes.Span[preamble.Length..]:bytes.Span);
            }
            finally{ArrayPool<byte>.Shared.Return(buffer,clearArray:true);}
        }
        return text.Contains('\0')?new("","二进制文件"):text.Length==0?new("","空文件"):new(text);
    }
}
