using System.Text;
using System.Text.RegularExpressions;

namespace BeautyGit.Core;

public sealed record CommitTemplate(string Name, string Prompt)
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName =>
        BuiltInCommitTemplates.Find(Id)?.Name != Name
            ? Name
            : Id switch
            {
                "conventional" => Strings.ConventionalCommits,
                "chinese-single" => Strings.SingleLineSummary,
                "detailed" => Strings.DetailedMessage,
                _ => Name,
            };

    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayPrompt =>
        BuiltInCommitTemplates.Find(Id)?.Prompt != Prompt
            ? Prompt
            : Id switch
            {
                "conventional" => Strings.PromptConventional,
                "chinese-single" => Strings.PromptSingleLine,
                "detailed" => Strings.PromptDetailed,
                _ => Prompt,
            };

    // Illustrate the same search-limit change as the local prompt preview.
    // Custom prompts have no predictable output format, so label their sample separately.
    public (string Message, string Language, bool Generic) Example(string language)
    {
        var locale = language switch
        {
            "简体中文" or "簡體中文" => UiLocale.Simplified,
            "繁體中文" or "繁体中文" => UiLocale.Traditional,
            _ => UiLocale.Resolve(UiLocale.SystemDefault, language),
        };
        using var scope = UiLocale.Pin(locale);
        var preset = BuiltInCommitTemplates.Find(Id);
        var message = (preset?.Prompt == Prompt ? Id : null) switch
        {
            "conventional" => Strings.ExampleConventionalCommit,
            "chinese-single" => Strings.ExampleSingleLineCommit,
            "detailed" => Strings.ExampleDetailedCommit,
            _ => null,
        };
        return (message ?? Strings.ExampleGenericCommit, UiLocale.NativeName(locale), message == null);
    }

    // Editing and undoing a localized default must not freeze that language in the profile.
    public CommitTemplate WithPrompt(string value) =>
        this with
        {
            Prompt = BuiltInCommitTemplates.Find(Id) is { } preset && TemplateSettings.SamePrompt(value, preset.DisplayPrompt) ? preset.Prompt : value,
        };

    public CommitTemplate WithName(string value) => this with { Name = BuiltInCommitTemplates.Find(Id) is { } preset && value == preset.DisplayName ? preset.Name : value };

    public static List<CommitTemplate> Defaults() => BuiltInCommitTemplates.Defaults();

    public const int MaxPromptLength = 100_000;
    const int MaxFilesSummaryLength = 12_000;

    public static string FormatFiles(IEnumerable<string> files, int maxChars = MaxFilesSummaryLength)
    {
        var list = files as IReadOnlyList<string> ?? files.ToArray();
        if (list.Count == 0)
            return "";
        var sb = new StringBuilder();
        var shown = 0;
        const int suffixReserve = 32;
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var add = item.Length + (shown > 0 ? 2 : 0);
            if (shown > 0 && sb.Length + add + (i < list.Count - 1 ? suffixReserve : 0) > maxChars)
                break;
            if (shown > 0)
                sb.Append(", ");
            sb.Append(item);
            shown++;
        }
        if (shown < list.Count)
            sb.Append(Strings.PromptFilesTotal(list.Count));
        return sb.ToString();
    }

    public int DiffBudget(string branch, IEnumerable<string> files, string language)
    {
        var formattedFiles = FormatFiles(files);
        var values = new Dictionary<string, string>
        {
            { "branch", branch },
            { "files", formattedFiles },
            { "diff", "" },
            { "language", language },
        };
        var diffSlots = 0;
        var emptyPrompt = Regex.Replace(DisplayPrompt, @"\{\{(branch|files|diff|language)\}\}", m =>
        {
            if (m.Groups[1].Value == "diff")
                diffSlots++;
            return values[m.Groups[1].Value];
        });
        if (diffSlots == 0)
        {
            emptyPrompt += Strings.PromptStagedDiff;
            diffSlots = 1;
        }
        var remaining = MaxPromptLength - emptyPrompt.Length - 256;
        var perSlot = remaining / Math.Max(1, diffSlots);
        return Math.Clamp(perSlot, CommitPatchPlanner.MinDiffBudget, MaxPromptLength - 1_000);
    }

    public string Expand(string branch, IEnumerable<string> files, string diff, string language)
    {
        if (string.IsNullOrWhiteSpace(diff))
            throw new InvalidOperationException(Strings.StageTheFilesToCommitFirst);
        var values = new Dictionary<string, string>
        {
            { "branch", branch },
            { "files", FormatFiles(files) },
            { "diff", diff },
            { "language", language },
        };
        var text = DisplayPrompt;
        var prompt = Regex.Replace(text, @"\{\{(branch|files|diff|language)\}\}", m => values[m.Groups[1].Value]);
        if (!text.Contains("{{diff}}"))
            prompt += Strings.PromptStagedDiff + diff;
        if (prompt.Length > MaxPromptLength)
            throw new InvalidOperationException(Strings.StagedDiffTooLargeSelectFewerChanges);
        return Strings.PromptGuard + prompt;
    }
}
