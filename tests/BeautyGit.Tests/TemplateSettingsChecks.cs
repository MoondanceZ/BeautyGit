using System.Text.Json.Nodes;
using BeautyGit.Core;

static class TemplateSettingsChecks
{
    public static void Run(string profile, Action<bool, string> check)
    {
        var presets = CommitTemplate.Defaults();
        check(presets.Select(t => t.Id).SequenceEqual(["conventional", "chinese-single", "detailed"]), "stable preset IDs");
        var old = CommitTemplate.Defaults();
        old[0] = old[0] with
        {
            Prompt = old[0].Prompt.Replace("必要时空一行，补充具体变化。", "标题不超过 72 个字符。必要时空一行，补充一到三条具体变化。").ReplaceLineEndings("\n"),
        };
        old[1] = old[1] with { Prompt = old[1].Prompt.Replace("具体动词开头。", "具体动词开头，控制在 36 个汉字以内。").ReplaceLineEndings("\r\n") };
        old[2] = old[2] with { Prompt = old[2].Prompt.Replace("目的。空一行后分条说明", "目的，不超过 72 个字符。空一行后用短列表说明") };
        old.Add(new("团队模板", old[1].Prompt));
        void WriteLegacy(int index)
        {
            var list = new JsonArray();
            foreach (var item in old)
                list.Add(new JsonObject { ["Name"] = item.Name, ["Prompt"] = item.Prompt });
            File.WriteAllText(profile, new JsonObject { ["Templates"] = list, ["Template"] = index }.ToJsonString());
        }
        WriteLegacy(2);
        var upgraded = Preferences.Load(profile);
        check(
            upgraded.Template == 2 && upgraded.Templates.Take(3).SequenceEqual(presets) && upgraded.Templates[3].Prompt == old[3].Prompt,
            "remove legacy caps without changing default or custom copies"
        );
        old[0] = old[0] with { Prompt = old[0].Prompt + "\n团队要求" };
        old[1] = old[1] with { Name = "新的名称" };
        WriteLegacy(3);
        var prefs = Preferences.Load(profile);
        check(
            prefs.Templates[0] == old[0] && prefs.Templates[1] == (presets[1] with { Name = old[1].Name }),
            "preserve edited legacy text and let a renamed preset inherit the new prompt"
        );
        prefs.Save(profile);
        var json = JsonNode.Parse(File.ReadAllText(profile))!;
        var saved = json["CommitTemplates"]!;
        var edits = saved["Overrides"]!.AsObject();
        check(
            json["Templates"] == null
                && json["Template"] == null
                && edits.Count == 2
                && edits["conventional"]!["Name"] == null
                && edits["chinese-single"]!["Prompt"] == null
                && saved["Custom"]!.AsArray().Count == 1,
            "only changed fields and custom templates are stored"
        );
        var reloaded = Preferences.Load(profile);
        check(
            reloaded.Template == 3 && reloaded.Templates.SequenceEqual(prefs.Templates) && saved["DefaultId"]!.GetValue<string>() == reloaded.Templates[3].Id,
            "custom default survives migration with a stable ID"
        );
        var draft = new TemplateDraft(reloaded);
        draft.Select(1);
        draft.ResetOrRemove();
        draft.SetDefault();
        draft.Select(0);
        draft.ResetOrRemove();
        check(draft.Current == presets[0] && reloaded.Templates[0] == old[0], "reset stays local until save");
        draft.Add(true);
        check(!draft.IsPreset && draft.Current.Id != presets[0].Id, "copies get independent IDs");
        draft.SaveTo(reloaded);
        reloaded.Templates.Reverse();
        reloaded.Template = reloaded.Templates.FindIndex(t => t.Id == "chinese-single");
        reloaded.Save(profile);
        var reset = Preferences.Load(profile);
        check(
            reset.Templates.Take(3).SequenceEqual(presets) && reset.Template == 1 && JsonNode.Parse(reset.Serialize())!["CommitTemplates"]!["Overrides"]!.AsObject().Count == 0,
            "restored presets leave no overrides and default selection follows ID across reordering"
        );
    }
}
