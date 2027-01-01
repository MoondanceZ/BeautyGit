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
        var name = duplicate ? Current.DisplayName + Strings.Copy : Strings.CustomTemplate;
        if (name.Length > 30)
            name = name[..(30 - Strings.Copy.Length)].TrimEnd() + Strings.Copy;
        var unique = name;
        for (var i = 2; items.Any(t => t.Name.Equals(unique, StringComparison.OrdinalIgnoreCase) || t.DisplayName.Equals(unique, StringComparison.OrdinalIgnoreCase)); i++)
            unique = name[..Math.Min(name.Length, 24)] + " " + i;
        items.Add(new(unique, duplicate ? Current.DisplayPrompt : Strings.PromptNewTemplate));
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
        var storedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Count; i++)
        {
            var t = items[i];
            var problem =
                t.DisplayName.Trim().Length is 0 or > 30 ? Strings.Use1To30CharactersForThe
                : !names.Add(t.DisplayName.Trim()) || !storedNames.Add(t.Name.Trim()) ? Strings.ATemplateNamedAlreadyExists(t.DisplayName)
                : string.IsNullOrWhiteSpace(t.DisplayPrompt) ? Strings.EnterAPromptFor(t.DisplayName)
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
