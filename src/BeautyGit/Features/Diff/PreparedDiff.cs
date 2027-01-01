using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    sealed record PreparedDiff(string Source, PatchView Patch, DiffRows? Layout)
    {
        public long EstimatedBytes { get; } =
            256
            + 4L * Source.Length
            + 112L * Patch.Hunks.Sum(h => (long)h.Lines.Length)
            + 120L * Patch.Hunks.Length
            + 24L * Patch.Changes.Length
            + 48L * (Layout?.Rows.Capacity ?? 0)
            + 96L * (Layout?.Replacements.Count ?? 0);

        public PreparedDiff NewView() => Layout == null ? this : this with { Layout = Layout.NewView() };
    }

    // Capture presentation options before hopping off the AwAUI thread. The
    // worker only builds data, never controls or scroll controllers.
    readonly record struct DiffOptions(bool Parallel, FontPreferences Fonts)
    {
        public PreparedDiff Parse(string path, string text, CancellationToken ct)
        {
            var parsed = PatchView.Parse(text, ct);
            ct.ThrowIfCancellationRequested();
            var rows = parsed.Added + parsed.Deleted >= 96 || text.Length >= 16 * 1024 ? new DiffRows(new(path, null), parsed, null, null, Parallel, Fonts) : null;
            ct.ThrowIfCancellationRequested();
            return new(text, parsed, rows);
        }
    }

    DiffOptions DiffSettings => new(sideBySide, prefs.Fonts);

    async Task<PreparedDiff> PrepareWorkspaceDiff(Repository source, Change file, bool index, CancellationToken ct, bool log = true)
    {
        var options = DiffSettings;
        var tab = ActiveSnapshot;
        var stamp = tab?.Watch.Version ?? -1;
        var key = new PreviewTarget(file, index, null, null, source.IgnoreCrAtEol);
        var started = Stopwatch.GetTimestamp();
        var result = await Task.Run(
            async () =>
            {
                var text = await ReadPreview(source, file, index, ct, log);
                return options.Parse(file.Path, text, ct);
            },
            ct
        );
        ct.ThrowIfCancellationRequested();
        performance.Record(Strings.WorkingTreeDiff, started);
        if (tab != null && tab == ActiveSnapshot && tab.Source == source)
            tab.RememberPreview(key, stamp, result, PreviewBudget(tabCacheBudget));
        return result;
    }

    sealed record CachedPatch(string? Commit, string Path, bool Index, bool IgnoreCr, long Stamp, PreparedDiff Prepared);

    sealed partial class TabSnapshot
    {
        public long PreviewStamp = -1;
        public CachedPatch? WarmPatch;

        public PreparedDiff? TakePatch(string? commit, string path, bool index)
        {
            if (WarmPatch is not { } saved || saved.Path != path || saved.Commit != commit || saved.Index != index || saved.IgnoreCr != Source.IgnoreCrAtEol)
                return null;
            WarmPatch = null;
            if (commit == null)
            {
                if (!Watch.IsPreviewCurrent(path, saved.Stamp) || Watch.Version != FileVersion)
                    return null;
                PreviewStamp = saved.Stamp;
            }
            return saved.Prepared;
        }
    }
}
