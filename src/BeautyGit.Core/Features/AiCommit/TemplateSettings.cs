using System.Text.Json.Serialization;

namespace BeautyGit.Core;

internal sealed record TemplateOverride(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Prompt
);

internal sealed record TemplateSettings(string DefaultId, Dictionary<string, TemplateOverride> Overrides, List<CommitTemplate> Custom)
{
    internal static bool SamePrompt(string left, string right) => left == right || left.ReplaceLineEndings("\n") == right.ReplaceLineEndings("\n");

    public static TemplateSettings Capture(List<CommitTemplate> items, int selected)
    {
        var result = new TemplateSettings(items.ElementAtOrDefault(selected)?.Id ?? "conventional", [], []);
        foreach (var item in items)
        {
            if (BuiltInCommitTemplates.Find(item.Id) is not { } preset)
            {
                result.Custom.Add(item);
                continue;
            }
            var name = item.Name == preset.Name ? null : item.Name;
            var prompt = SamePrompt(item.Prompt, preset.Prompt) ? null : item.Prompt;
            if (name != null || prompt != null)
                result.Overrides[item.Id] = new(name, prompt);
        }
        return result;
    }

    public (List<CommitTemplate> Items, int Selected) Restore()
    {
        var items = CommitTemplate.Defaults();
        for (var i = 0; i < items.Count; i++)
        {
            var preset = items[i];
            if (Overrides?.GetValueOrDefault(preset.Id) is { } edit)
                items[i] = preset with { Name = edit.Name ?? preset.Name, Prompt = edit.Prompt ?? preset.Prompt };
        }
        var ids = items.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var item in Custom ?? [])
        {
            if (item is not { Name: not null, Prompt: not null })
                continue;
            items.Add(!string.IsNullOrWhiteSpace(item.Id) && ids.Add(item.Id) ? item : new(item.Name, item.Prompt));
        }
        return (items, Math.Max(0, items.FindIndex(t => t.Id == DefaultId)));
    }

    // Old profiles stored the full list and default index. Only this importer
    // knows the original slot order and the prompts predating uncapped messages.
    public static TemplateSettings ImportLegacy(List<CommitTemplate> items, int selected)
    {
        string[] slots = ["conventional", "chinese-single", "detailed"];
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (i >= slots.Length)
            {
                // Assign an independent ID before translating the old default index.
                items[i] = new(item.Name, item.Prompt);
                continue;
            }
            var preset = BuiltInCommitTemplates.Find(slots[i])!;
            var updated = item
                .Prompt.Replace("标题不超过 72 个字符。必要时空一行，补充一到三条具体变化。", "必要时空一行，补充具体变化。")
                .Replace("，控制在 36 个汉字以内", "")
                .Replace("，不超过 72 个字符。空一行后用短列表说明", "。空一行后分条说明");
            items[i] = item with { Id = preset.Id, Prompt = SamePrompt(updated, preset.Prompt) ? preset.Prompt : item.Prompt };
        }
        return Capture(items, selected);
    }
}
