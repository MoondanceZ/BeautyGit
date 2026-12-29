using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    sealed record PreparedDiff(string Source,PatchView Patch,DiffRows? Layout)
    {
        public long EstimatedBytes=>256+6L*Source.Length+128L*(Patch.Added+Patch.Deleted)+
            104L*Patch.Hunks.Length+24L*Patch.Changes.Length+80L*(Layout?.Replacements.Count??0);
    }

    // Capture presentation options before hopping off the AwAUI thread. The
    // worker only builds data, never controls or scroll controllers.
    readonly record struct DiffOptions(bool Parallel,FontPreferences Fonts)
    {
        public PreparedDiff Parse(string path,string text,CancellationToken ct)
        {
            var parsed=PatchView.Parse(text,ct);
            ct.ThrowIfCancellationRequested();
            var rows=parsed.Added+parsed.Deleted>=800||text.Length>=64*1024?
                new DiffRows(new(path,null),parsed,null,null,Parallel,Fonts):null;
            ct.ThrowIfCancellationRequested();
            return new(text,parsed,rows);
        }
    }
    DiffOptions DiffSettings=>new(sideBySide,prefs.Fonts);

    async Task<PreparedDiff> PrepareWorkspaceDiff(Repository source,Change file,bool index,CancellationToken ct,bool log=true)
    {
        var options=DiffSettings;
        var started=Stopwatch.GetTimestamp();
        var result=await Task.Run(async ()=>{
            string text=await ReadPreview(source,file,index,ct,log);
            return options.Parse(file.Path,text,ct);
        },ct);
        performance.Record("工作区差异",started);
        return result;
    }

    sealed record CachedPatch(string? Commit,string Path,bool Index,bool IgnoreCr,long Stamp,PreparedDiff Prepared);
    sealed partial class TabSnapshot
    {
        public long PreviewStamp=-1;
        public CachedPatch? WarmPatch;
        public PreparedDiff? TakePatch(string? commit,string path,bool index)
        {
            if(WarmPatch is not {} saved||saved.Path!=path||saved.Commit!=commit||saved.Index!=index||
                saved.IgnoreCr!=Source.IgnoreCrAtEol)return null;
            WarmPatch=null;
            if(commit==null)
            {
                if(!Watch.IsPreviewCurrent(path,saved.Stamp)||Watch.Version!=FileVersion)return null;
                PreviewStamp=saved.Stamp;
            }
            return saved.Prepared;
        }
    }
}
