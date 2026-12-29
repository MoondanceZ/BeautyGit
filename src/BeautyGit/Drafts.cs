namespace BeautyGit;

public sealed partial class MainPage
{
    readonly CommitDraftStore draftStore=new(SettingsPath);
    readonly Dictionary<string,CommitDraft> pendingDrafts=new(Projects.Paths);
    CancellationTokenSource? draftDelay;
    CommitDraft draft=CommitDraft.Empty;
    string summary=>draft.Title;
    string description=>draft.Body;
    string commit
    {
        get=>draft.Message;
        set=>EditDraft(CommitDraft.FromMessage(value));
    }

    void RestoreDraft(string root)
    {
        draft=CommitDraft.Empty;
        try{draft=pendingDrafts.TryGetValue(root,out var pending)?pending:draftStore.Read(root);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            error="无法读取提交草稿。"+ex.Message;
        }
    }

    void EditDraft(CommitDraft next)
    {
        draft=next;
        if(repo==null)return;
        // An unchanged amend prefill belongs to HEAD, never to a new commit.
        pendingDrafts[repo.Root]=prefilledMessage==commit?CommitDraft.Empty:draft;
        draftDelay?.Cancel();
        if(next==CommitDraft.Empty){FlushDrafts();return;}
        draftDelay=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _=SaveDraftAfterPause(draftDelay);
    }

    async Task SaveDraftAfterPause(CancellationTokenSource delay)
    {
        try
        {
            await Task.Delay(350,delay.Token);
            if(delay==draftDelay&&IsMounted)
            {
                draftDelay=null;
                FlushDrafts();
                if(pendingDrafts.Count!=0)Invalidate();
            }
        }
        catch(OperationCanceledException) when(delay.IsCancellationRequested){}
        finally{delay.Dispose();}
    }

    void FlushDrafts()
    {
        draftDelay?.Cancel();
        draftDelay=null;
        if(pendingDrafts.Count==0)return;
        foreach(var (path,value) in pendingDrafts.ToArray())
        {
            try
            {
                draftStore.Write(path,value);
                pendingDrafts.Remove(path);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                error=$"无法保存 {projects.DisplayName(path)} 的提交草稿。"+ex.Message;
            }
        }
    }
}
