namespace BeautyGit.Core;

/// <summary>Keep preview, file review and generation on the same template, language and diff budget.</summary>
public sealed class CommitPrompt(CommitTemplate template, string branch, string language)
{
    readonly string locale = UiLocale.Current;

    public async Task<CommitPatchPlan> Prepare(Repository repository, Change[] selected, CancellationToken token = default)
    {
        using var scope = UiLocale.Pin(locale);
        var budget = template.DiffBudget(branch, selected.Select(c => c.Path), language);
        return await repository.PrepareCommitPatch(selected, budget, token);
    }

    public string Expand(CommitPatchPlan plan)
    {
        using var scope = UiLocale.Pin(locale);
        return template.Expand(branch, plan.Files.Select(c => c.Path), plan.CompactDiff, language);
    }
}
