using System.Text.Json.Nodes;
using BeautyGit.Core;

static class TemplateLanguageChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> check)
    {
        var original = UiLocale.Current;
        var path = Path.Combine(dir.FullName, "template-language.json");
        try
        {
            File.WriteAllText(path, """{"Language":"简体中文","CommitTemplates":{"DefaultId":"chinese-single","Overrides":{},"Custom":[]}}""");
            var prefs = Preferences.Load(path);
            check(prefs.FollowUiLanguage && prefs.Template == 1 && new Preferences().FollowUiLanguage, "Old defaults and new profiles follow UI language");
            var originalProfile = prefs.Serialize();
            foreach (
                var (mode, language, name, header, guard) in new[]
                {
                    (UiLocale.English, "English", "Single line", "Staged diff", "Generate only"),
                    (UiLocale.Simplified, "简体中文", "单行摘要", "暂存差异", "只生成"),
                    (UiLocale.Traditional, "繁體中文", "單行摘要", "暫存差異", "只產生"),
                }
            )
            {
                UiLocale.Use(mode);
                check(prefs.CommitLanguage == language && prefs.Templates[prefs.Template].DisplayName == name, "Keep selected preset and localize output " + mode);
                var examples = prefs.Templates.Select(t => t.Example(prefs.CommitLanguage)).ToArray();
                check(
                    examples.All(e => !e.Generic && e.Language == language && e.Message.Contains("25") && !e.Message.Contains("{{"))
                        && examples[0].Message.StartsWith("feat(search): ")
                        && !examples[1].Message.Contains('\n')
                        && !examples[1].Message.Contains("feat(")
                        && examples[2].Message.Contains("\n\n- ")
                        && examples[2].Message.Contains("src/search.ts"),
                    "Each preset shows a formatted local commit example " + mode
                );
                foreach (var t in prefs.Templates)
                {
                    var text = t.DisplayPrompt;
                    var expanded = t.Expand("feature/a", ["src/one.ts"], "+{{language}}", prefs.CommitLanguage);
                    check(
                        text.Contains("{{language}}")
                            && text.Contains("{{files}}")
                            && text.Contains("{{diff}}")
                            && (t.Id == "chinese-single" || text.Contains("{{branch}}"))
                            && expanded.StartsWith(guard)
                            && expanded.Contains(language)
                            && expanded.Contains("src/one.ts")
                            && expanded.EndsWith(header + "\n+{{language}}")
                            && !expanded.Contains("{{branch}}")
                            && !expanded.Contains("{{files}}")
                            && !expanded.Contains("{{diff}}"),
                        $"Prompt and one-pass substitution {mode} {t.Id}"
                    );
                    var modified = t.WithPrompt(text + "!").WithName("Team");
                    check(modified.WithName(t.DisplayName).WithPrompt(text.ReplaceLineEndings("\r\n")) == t, "Undo edits restores localized preset " + t.Id);
                    var budget = t.DiffBudget("feature/a", ["a"], language);
                    check(t.Expand("feature/a", ["a"], new string('x', budget), language).Length <= CommitTemplate.MaxPromptLength, "Localized diff budget " + mode);
                }
                check(new CommitTemplate("Team", "Team").Expand("main", [], "+value", language).EndsWith(header + "\n+value"), "Localized implicit diff " + mode);
                check(originalProfile == prefs.Serialize(), "Changing locale leaves template IDs and overrides untouched " + mode);
            }

            UiLocale.Use(UiLocale.English);
            var draft = new TemplateDraft(prefs);
            draft.Current = draft.Current.WithName("Team line");
            draft.Select(0);
            draft.Current = draft.Current.WithPrompt("Keep {{language}}\n{{diff}}");
            draft.Select(2);
            draft.Add(true);
            draft.SetDefault();
            var copy = draft.Current;
            draft.Add(false);
            check(copy.Prompt == Strings.PromptDetailed && draft.Current.Prompt.StartsWith("Write"), "Copy and new template take the visible language");
            draft.SaveTo(prefs);
            prefs.FollowUiLanguage = false;
            prefs.Save(path);
            UiLocale.Use(UiLocale.Traditional);
            var saved = Preferences.Load(path);
            var overrides = JsonNode.Parse(saved.Serialize())!["CommitTemplates"]!["Overrides"]!.AsObject();
            check(!saved.FollowUiLanguage && saved.CommitLanguage == "简体中文" && overrides.Count == 2, "Pin Simplified Chinese independently of interface language");
            check(
                saved.Templates[0].DisplayPrompt == "Keep {{language}}\n{{diff}}"
                    && saved.Templates[0].DisplayName == Strings.ConventionalCommits
                    && saved.Templates[1].DisplayName == "Team line"
                    && saved.Templates[1].DisplayPrompt == Strings.PromptSingleLine
                    && saved.Templates[saved.Template] == copy
                    && saved.Templates[3].DisplayPrompt == copy.Prompt,
                "Preserve only edited fields, custom copies and default ID across language changes"
            );
            check(saved.Templates[1].Expand("main", ["a"], "+a", saved.CommitLanguage).Contains("用简体中文撰寫"), "Single line honors explicit output language");
            var example = saved.Templates[1].Example(saved.CommitLanguage);
            check(
                !example.Generic && example.Message.Contains("搜索") && example.Language == "简体中文" && UiLocale.Current == UiLocale.Traditional,
                "Renamed preset respects fixed output language without changing UI language"
            );
            check(saved.Templates[0].Example(saved.CommitLanguage).Generic && copy.Example("English").Generic, "Custom and edited prompts use generic examples");
            check(
                saved.Templates[1].Example("日本語").Language == "English" && saved.Templates[1].Example("zh-TW").Message.Contains("搜尋"),
                "Example language fallback and Traditional Chinese region"
            );
            var reset = new TemplateDraft(saved);
            reset.Select(0);
            reset.ResetOrRemove();
            check(reset.Current.DisplayPrompt == Strings.PromptConventional && !reset.Current.Example("English").Generic, "Reset restores current translation and example");
            File.WriteAllText(path, """{"Language":"日本語"}""");
            var manual = Preferences.Load(path);
            check(!manual.FollowUiLanguage && manual.CommitLanguage == "日本語", "Legacy custom output language retained");
            var follow = manual.SettingsDraft();
            follow.FollowUiLanguage = true;
            manual.SaveSettings(follow, TabSession.Empty, path);
            check(Preferences.Load(path).CommitLanguage == "繁體中文" && manual.Language == "日本語", "Follow mode survives save and remembers manual language");

            var repository = await Repository.Init(dir.CreateSubdirectory("localized-prompt").FullName);
            File.WriteAllText(repository.WorkPath("session.ts"), "export const theme = 'dark';\n");
            File.WriteAllText(repository.WorkPath("package-lock.json"), new string('x', 120_000));
            await repository.Stage(null);
            var staged = (await repository.ReadChanges()).Where(c => c.Staged).ToArray();
            var request = new CommitPrompt(prefs.Templates[1], "main", manual.CommitLanguage);
            var plan = request.Prepare(repository, staged);
            UiLocale.Use(UiLocale.English);
            var message = request.Expand(await plan);
            check(
                message.Contains("用繁體中文撰寫") && message.Contains("變更概覽") && message.Contains("鎖定檔") && UiLocale.Current == UiLocale.English,
                "Changing the UI while Git is reading files cannot change an in-flight prompt"
            );
            var preview = new CommitPrompt(prefs.Templates[1], "main", manual.CommitLanguage);
            var english = preview.Expand(await preview.Prepare(repository, staged));
            check(
                english.Contains("in English")
                    && english.Contains("Changes by size")
                    && english.Contains("content omitted")
                    && english.Contains("session.ts")
                    && english.Contains("package-lock.json")
                    && english.Contains("export const theme")
                    && !english.Contains("暫存")
                    && !english.Contains("暂存")
                    && english.Length <= CommitTemplate.MaxPromptLength,
                "Localized preview uses the generation budget and compact staged diff"
            );
        }
        finally
        {
            UiLocale.Use(original);
        }
    }
}
