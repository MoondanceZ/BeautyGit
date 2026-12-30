namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(120)};
    readonly CommitGenerator generator=new(Client);
    string apiKey="";
    CancellationTokenSource? aiRequest;

    void RunAi(string message,Func<CancellationToken,Task> action)=>Run(message,()=>InvokeAi(action));

    async Task InvokeAi(Func<CancellationToken,Task> action)
    {
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        aiRequest=request;
        Invalidate();
        try{await action(request.Token);}
        catch(OperationCanceledException) when(!request.IsCancellationRequested)
        {
            throw new TimeoutException("AI 服务请求超时，请稍后重试。");
        }
        finally{aiRequest=null;}
    }

    void SetAiStatus(string status)
    {
        if(busy==status)return;
        busy=status;
        Invalidate();
    }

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
        var initial=data;
        var template=prefs.Templates[prefs.Template];
        int budget=template.DiffBudget(initial.Branch,files.Select(c=>c.Path),prefs.Language);
        RunAi("正在分析暂存差异",async ct=>{
            await repo.CheckCommitSnapshot(initial,ct);
            var plan=await repo.PrepareCommitPatch(files,budget,ct);
            if(plan.NeedsModeChoice)
            {
                ShowLargeDiffDialog(initial,template,plan,budget);
                return;
            }
            await ReviewAndGenerate(initial,template,plan,CommitDiffMode.Compact,budget,ct);
        });
    }

    void ShowLargeDiffDialog(Snapshot initial,CommitTemplate template,CommitPatchPlan plan,int budget)
    {
        var mode=CommitDiffMode.Compact;
        bool canBatch=plan.Batches.Length>=2;
        Node Choice(CommitDiffMode value,string label)=>
            Strategy("aiMode"+value,label,value==mode,()=>Update(()=>mode=value));
        string SizeLabel(int chars)=>chars>=1000?$"{chars/1000.0:F0}K 字符":$"{chars} 字符";
        string SummaryLine()=>plan.NoiseFiles>0
            ?$"核心代码差异约 {SizeLabel(plan.RawCoreChars)}，已自动跳过 {plan.NoiseFiles} 个锁文件/生成物正文。"
            :$"核心代码差异约 {SizeLabel(plan.RawCoreChars)}，已超过单次建议上限。";
        string ModeHint()=>mode switch
        {
            CommitDiffMode.Compact=>$"单次请求，包含全量文件统计与核心代码片段（约覆盖 {(int)Math.Round(plan.CoverageRatio*100)}%），速度快。",
            CommitDiffMode.Batch=>$"按目录拆为 {plan.Batches.Length} 批逐批总结后按模板合并，覆盖更完整（预计 {plan.Batches.Length+1} 次请求）。",
            _=>"仅发送文件路径与增删统计，不发送代码正文，最省用量，适合批量迁移。"
        };
        Show("暂存差异较大",()=>Box("form opForm",
            Box("column commitCard",
                T($"已暂存 {plan.Files.Length} 个文件（+{plan.TotalAdded} / -{plan.TotalDeleted} 行）","strong small wrap"),
                T(SummaryLine(),"small muted wrap")),
            Field("生成方式",Box("line opMethods",
                Choice(CommitDiffMode.Compact,"精简差异（推荐）"),
                canBatch?Choice(CommitDiffMode.Batch,$"分批汇总 ({plan.Batches.Length} 批)"):null,
                Choice(CommitDiffMode.SummaryOnly,"仅文件清单"))),
            T(ModeHint(),"small muted wrap")),"开始生成",async()=>{
            var pickedMode=mode;
            Dismiss();
            await InvokeAi(ct=>ReviewAndGenerate(initial,template,plan,pickedMode,budget,ct));
        });
    }

    async Task ReviewAndGenerate(Snapshot initial,CommitTemplate template,CommitPatchPlan plan,CommitDiffMode mode,int budget,CancellationToken ct)
    {
        var flagged=plan.SuspectFiles(mode);
        if(flagged.Length==0)
        {
            await ExecuteGeneration(initial,template,plan,mode,budget,ct);
            return;
        }
        bool include=false;
        var clean=plan.Files.Where(f=>!flagged.Contains(f)).ToArray();
        string kind=mode==CommitDiffMode.SummaryOnly?"清单":"差异";
        Show("检查 AI 提交内容",()=>Box("form",
            T("以下文件可能包含密钥、凭据或密码，默认排除其路径和差异。","small wrap"),
            WorkNames(flagged),
            Option("includeSensitive","我已核对，仍将这些文件发给所选服务",include,()=>Update(()=>include=!include),true),
            T($"将发送 {(include?plan.Files:clean).Length} 个文件的暂存{kind}","small muted")),"继续生成",async()=>{
            var send=include?plan.Files:clean;
            if(send.Length==0)return;
            Dismiss();
            await InvokeAi(async requestToken=>{
                if(include)
                {
                    await ExecuteGeneration(initial,template,plan,mode,budget,requestToken);
                    return;
                }
                SetAiStatus("正在重新整理暂存差异");
                int cleanBudget=template.DiffBudget(initial.Branch,send.Select(c=>c.Path),prefs.Language);
                var cleanPlan=await repo!.PrepareCommitPatch(send,cleanBudget,requestToken);
                var effectiveMode=mode==CommitDiffMode.Batch&&cleanPlan.Batches.Length<2?CommitDiffMode.Compact:mode;
                if(cleanPlan.SuspectFiles(effectiveMode).Length>0)
                    throw new InvalidOperationException("仍含敏感内容，请单独选择文件。");
                await ExecuteGeneration(initial,template,cleanPlan,effectiveMode,cleanBudget,requestToken);
            });
        },()=>include||clean.Length>0);
    }

    async Task ExecuteGeneration(Snapshot initial,CommitTemplate template,CommitPatchPlan plan,CommitDiffMode mode,int budget,CancellationToken ct)
    {
        await repo!.CheckCommitSnapshot(initial,ct);
        var filePaths=plan.Files.Select(c=>c.Path).ToArray();
        if(mode==CommitDiffMode.Batch&&plan.Batches.Length>=2)
        {
            var notes=new List<string>(plan.Batches.Length);
            for(int i=0;i<plan.Batches.Length;i++)
            {
                ct.ThrowIfCancellationRequested();
                SetAiStatus($"正在分批分析差异 ({i+1}/{plan.Batches.Length})");
                string batchPrompt=CommitPatchPlanner.BuildBatchPrompt(initial.Branch,prefs.Language,i,plan.Batches.Length,plan.Batches[i]);
                notes.Add(await generator.Generate(prefs,batchPrompt,apiKey,ct));
            }
            ct.ThrowIfCancellationRequested();
            SetAiStatus("正在汇总提交说明");
            string reduced=plan.BuildReduceDiff(notes,budget);
            string finalPrompt=template.Expand(initial.Branch,filePaths,reduced,prefs.Language);
            string merged=await generator.Generate(prefs,finalPrompt,apiKey,ct);
            ct.ThrowIfCancellationRequested();
            await OfferDraft(initial,merged,plan.ToastNote(CommitDiffMode.Batch),ct);
            return;
        }
        SetAiStatus("正在生成提交说明");
        string prompt=template.Expand(initial.Branch,filePaths,plan.DiffFor(mode),prefs.Language);
        string result=await generator.Generate(prefs,prompt,apiKey,ct);
        ct.ThrowIfCancellationRequested();
        await OfferDraft(initial,result,plan.ToastNote(mode),ct);
    }

    Task OfferDraft(Snapshot initial,string generated,CancellationToken ct)=>
        OfferDraft(initial,generated,("已生成提交草稿",null),ct);

    async Task OfferDraft(Snapshot initial,string generated,(string Summary,string? Details) note,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(generated))throw new InvalidOperationException("没有生成可用的提交说明。");
        await repo!.CheckCommitSnapshot(initial,ct);
        ct.ThrowIfCancellationRequested();
        if(string.IsNullOrWhiteSpace(commit))
        {
            commit=generated;
            Notify(ToastKind.Success,note.Summary,note.Details);
            return;
        }
        string original=commit;
        Show("预览 AI 提交说明",()=>Box("form",
            note.Details!=null?T(note.Details,"tiny muted wrap"):null,
            T("当前草稿","strong small"),T(original,"wrap muted small"),
            T("AI 生成","strong small accent"),T(generated,"wrap small")),"替换草稿",async()=>{
            try{await repo.CheckCommitSnapshot(initial,lifetime.Token);}
            catch(InvalidOperationException){Dismiss();checkWorkspace=true;throw;}
            if(commit!=original)throw new InvalidOperationException("当前草稿已经修改，已保留新内容。");
            commit=generated;
        });
    }
}
