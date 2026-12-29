namespace BeautyGit;

public sealed partial class MainPage
{
    const string CatalogTitle="技术栈图标";
    void BrowseTechnologies()
    {
        var preferences=InPreferences?dialog:null;
        void Catalog()=>Show(CatalogTitle,View,returnTo:preferences==null?null:()=>Show(PreferencesTitle,preferences));
        void License()=>Show("图标来源与许可",()=>Document(Resource("DeviconNotice")),returnTo:Catalog);
        string q="";
        int filter=0;
        bool MatchEntry(TechnologyType item)
        {
            if(filter==1&&item.Extensions==""||filter==2&&item.Extensions!="")return false;
            var term=q.Trim();
            return term.Length==0||Match(item.Name,term)||TechnologyCatalog.Lookup(term)==item.Name||
                   Match(item.Aliases,term)||item.Suffixes.Any(ext=>Match("."+ext,term));
        }
        Node Item(TechnologyType item)
        {
            string extensions=string.Join("  ",item.Suffixes.Select(ext=>"."+ext));
            var row=Box("catalogEntry",Logo(item.Icon,22),T(item.Name,"medium"));
            row.Key=item.Icon;
            return Hint(item.Name+"\n"+(extensions==""?"根据项目配置识别":extensions),row);
        }
        Node View()
        {
            var entries=TechnologyCatalog.All;
            int sources=entries.Count(t=>t.Extensions.Length>0);
            var visible=entries.Where(MatchEntry).ToArray();
            Node Tab(int i,string label)=>Btn(label,()=>Update(()=>filter=i),null,"catalogTab "+(filter==i?"on":"flat"));
            return Box("catalog",
                Box("catalogTools line",Tab(0,$"全部   {entries.Count}"),Tab(1,$"语言与文件类型   {sources}"),
                    Tab(2,$"框架与工具   {entries.Count-sources}"),Gap(),
                    Search("搜索图标、别名或扩展名",q,s=>Update(()=>q=s),"techQuery")),
                visible.Length==0?Box("empty",T("没有匹配的技术栈","muted")):
                    ListBox("catalogRows",visible.Chunk(7).Select(row=>ListBox("catalogRow",row.Select(Item)))),
                Box("line",T("悬停查看文件扩展名。仓库图标由本机自动识别。","small muted"),Gap(),
                    Btn("图标来源与许可",License,L.Info,"flat catalogLicense")));
        }
        Catalog();
    }
}
