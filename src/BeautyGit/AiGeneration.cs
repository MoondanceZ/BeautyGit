namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(120)};
    readonly CommitGenerator generator=new(Client);
    string apiKey="";
    CancellationTokenSource? aiRequest;

    void RunAi(string message,Func<CancellationToken,Task> action)=>Run(message,async()=>{
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        aiRequest=request;
        Invalidate();
        try{await action(request.Token);}
        catch(OperationCanceledException) when(!request.IsCancellationRequested)
        {
            throw new TimeoutException("AI 服务请求超时，请稍后重试。");
        }
        catch(OperationCanceledException){notice="已取消";}
        finally{aiRequest=null;}
    });

    void GenerateMessage(Change[]? selectedFiles=null)
    {
        if(repo==null||data==null||busy!="")return;
        try{CommitGenerator.Validate(prefs);}
        catch(ArgumentException ex)
        {
            PreferencesPage(2);
            Update(()=>error=ex.Message);
            return;
        }
        var files=selectedFiles??data.Changes.Where(c=>c.Staged).ToArray();
        if(files.Length==0){Update(()=>error="请先暂存需要提交的文件。");return;}
        RunAi("正在生成提交说明",async ct=>{
            var diff=await repo.SelectedPatch(files,ct);
            var prompt=prefs.Templates[prefs.Template].Expand(data.Branch,files.Select(c=>c.Path),diff,prefs.Language);
            var draft=await generator.Generate(prefs,prompt,apiKey,ct);
            ct.ThrowIfCancellationRequested();
            commit=draft;
            notice="已生成提交草稿";
        });
    }
}
