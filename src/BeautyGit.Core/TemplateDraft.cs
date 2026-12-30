namespace BeautyGit.Core;

/// <summary>Edits stay local until Save. Renaming a template keeps its identity.</summary>
public sealed class TemplateDraft(Preferences prefs)
{
    readonly List<CommitTemplate> items = [.. prefs.Templates];
    public IReadOnlyList<CommitTemplate> Items => items;
    public int Selected { get; private set; } = prefs.Template;
    public int Default { get; private set; } = prefs.Template;
    public bool IsPreset => BuiltInCommitTemplates.Find(Current.Id) != null;
    public CommitTemplate Current
    {
        get => items[Selected];
        set => items[Selected] = value with { Id = Current.Id };
    }

    public void Select(int index) => Selected = index;

    public void SetDefault() => Default = Selected;

    public void Add(bool duplicate)
    {
        var name = duplicate ? Current.Name + " 副本" : "自定义模板";
        if (name.Length > 30)
            name = name[..26].TrimEnd() + " 副本";
        string unique = name;
        for (int i = 2; items.Any(t => t.Name.Equals(unique, StringComparison.OrdinalIgnoreCase)); i++)
            unique = name[..Math.Min(name.Length, 24)] + " " + i;
        items.Add(new(unique, duplicate ? Current.Prompt : "根据暂存差异，用{{language}}生成简明的提交说明。\n\n{{diff}}"));
        Selected = items.Count - 1;
    }

    public void ResetOrRemove()
    {
        if (BuiltInCommitTemplates.Find(Current.Id) is { } preset)
        {
            Current = preset;
            return;
        }
        items.RemoveAt(Selected);
        if (Default == Selected)
            Default = 0;
        else if (Default > Selected)
            Default--;
        Selected = Default;
    }

    public void SaveTo(Preferences config)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Count; i++)
        {
            var t = items[i];
            var problem =
                t.Name.Trim().Length is 0 or > 30 ? "模板名称需要 1 到 30 个字符。"
                : !names.Add(t.Name.Trim()) ? $"模板名称重复，请修改「{t.Name}」。"
                : string.IsNullOrWhiteSpace(t.Prompt) ? $"请为「{t.Name}」填写提示词。"
                : null;
            if (problem != null)
            {
                Selected = i;
                throw new ArgumentException(problem);
            }
        }
        config.Templates = items.Select(t => t with { Name = t.Name.Trim() }).ToList();
        config.Template = Default;
    }
}
