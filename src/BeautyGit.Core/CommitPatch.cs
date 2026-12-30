using System.Text;

namespace BeautyGit.Core;

public sealed record CommitFileEntry(
    Change File,
    char Status,
    int Added,
    int Deleted,
    bool Binary,
    long ByteSize,
    string? SkipReason,
    string Diff,
    int RawDiffLength,
    bool Truncated,
    bool OmittedForBudget
)
{
    public bool IsNoise => SkipReason != null;
    public int Churn => Added + Deleted;
}

public sealed record CommitPatchPlan(
    Change[] Files,
    CommitFileEntry[] Entries,
    string Overview,
    string CompactDiff,
    int ContextLines,
    int NoiseFiles,
    int FocusedFiles,
    int TruncatedFiles,
    int OmittedCoreFiles,
    int RawCoreChars,
    int IncludedCoreChars,
    bool FastPath
)
{
    public bool Compacted => !FastPath && (NoiseFiles > 0 || TruncatedFiles > 0 || OmittedCoreFiles > 0 || ContextLines < 3);
    public int TotalAdded => Entries.Sum(e => e.Added);
    public int TotalDeleted => Entries.Sum(e => e.Deleted);
    public int CoreFiles => Entries.Length - NoiseFiles;

    public Change[] SuspectFiles()
    {
        var flagged = new HashSet<Change>();
        foreach (var entry in Entries)
        {
            if (PromptReview.Suspect(entry.File.Path, "") || PromptReview.Suspect(entry.File.From ?? "", ""))
                flagged.Add(entry.File);
            else if (entry.Diff.Length > 0 && PromptReview.Suspect(entry.File.Path, entry.Diff))
                flagged.Add(entry.File);
        }
        if (flagged.Count == 0 && PromptReview.Suspect("", CompactDiff))
            flagged.UnionWith(Files);
        return Files.Where(flagged.Contains).ToArray();
    }

    public (string Summary, string? Details) ToastNote()
    {
        if (!Compacted)
            return ("已生成提交草稿", null);
        string summary;
        if (OmittedCoreFiles > 0 && FocusedFiles > 0)
            summary = $"已生成提交草稿（已聚焦 {FocusedFiles} 个主要改动文件）";
        else if (TruncatedFiles == 0 && NoiseFiles > 0)
            summary = $"已生成提交草稿（已跳过 {NoiseFiles} 个锁文件/生成物差异）";
        else if (TruncatedFiles + NoiseFiles > 0)
            summary = $"已生成提交草稿（已精简 {TruncatedFiles + NoiseFiles} 个文件差异）";
        else
            summary = "已生成提交草稿（已压缩差异上下文）";

        List<string> parts = [];
        if (FocusedFiles > 0)
            parts.Add($"已纳入 {FocusedFiles} 个主要文件差异");
        if (TruncatedFiles > 0)
            parts.Add($"其中 {TruncatedFiles} 个长文件已摘要截断");
        if (OmittedCoreFiles > 0)
            parts.Add($"其余 {OmittedCoreFiles} 个次要文件仅保留统计");
        if (NoiseFiles > 0)
            parts.Add($"{NoiseFiles} 个锁文件/生成物已跳过正文");
        string details = $"共 {Files.Length} 个文件（+{TotalAdded} / -{TotalDeleted} 行）：" + string.Join("，", parts) + "。";
        return (summary, details);
    }
}

public static class CommitPatchPlanner
{
    public const int DefaultDiffBudget = 32_000;
    public const int FastPathDiffLimit = 36_000;
    public const int MinDiffBudget = 4_000;
    const int FastPathMaxChurn = 900;
    const int FastPathMaxFiles = 25;
    const long FastPathMaxBlobBytes = 512_000;
    const long OversizedBlobBytes = 1_000_000;
    const int FastPathMaxLineChars = 4_000;
    const int CompactMaxLineChars = 360;
    const int PerFileReadLimit = 24_000;
    const int TotalReadLimit = 400_000;
    const int MaxMajorFiles = 12;
    const int MaxSmallModifiedFiles = 6;
    const int SmallModifiedMaxDiffChars = 480;
    const int SmallModifiedBudgetCap = 2_400;
    const int MaxSingleFileQuota = 4_500;
    const int MinFileDiffQuota = 600;

    static readonly HashSet<string> LockFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "package-lock.json",
        "npm-shrinkwrap.json",
        "pnpm-lock.yaml",
        "yarn.lock",
        "bun.lock",
        "bun.lockb",
        "composer.lock",
        "cargo.lock",
        "gemfile.lock",
        "poetry.lock",
        "uv.lock",
        "pipfile.lock",
        "packages.lock.json",
        "flake.lock",
        "podfile.lock",
        "pubspec.lock",
        "go.sum",
        "mix.lock",
        "gradle.lockfile",
        "shrinkwrap.yaml",
        "paket.lock",
    };

    static readonly HashSet<string> AlwaysNoiseDirs = new(StringComparer.OrdinalIgnoreCase) { "node_modules", ".next", ".nuxt", "coverage", "bower_components" };

    static readonly HashSet<string> SoftNoiseDirs = new(StringComparer.OrdinalIgnoreCase) { "dist", "vendor", "third_party" };

    static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs",
        ".fs",
        ".vb",
        ".ts",
        ".tsx",
        ".mts",
        ".cts",
        ".js",
        ".jsx",
        ".mjs",
        ".cjs",
        ".vue",
        ".svelte",
        ".py",
        ".go",
        ".rs",
        ".java",
        ".kt",
        ".kts",
        ".scala",
        ".c",
        ".h",
        ".cc",
        ".cpp",
        ".cxx",
        ".hpp",
        ".hh",
        ".swift",
        ".m",
        ".mm",
        ".rb",
        ".php",
        ".dart",
        ".lua",
        ".zig",
        ".ex",
        ".exs",
        ".erl",
        ".sql",
        ".sh",
        ".bash",
        ".zsh",
        ".ps1",
        ".psm1",
        ".bat",
        ".cmd",
    };

    static readonly HashSet<string> StyleOrDataExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".css",
        ".scss",
        ".sass",
        ".less",
        ".styl",
        ".json",
        ".xml",
        ".csv",
        ".yaml",
        ".yml",
        ".md",
        ".txt",
    };

    internal sealed record RawFileMeta(Change File, char Status, int Added, int Deleted, bool Binary, long ByteSize)
    {
        public int Churn => Added + Deleted;
    }

    internal sealed class CapturedDiff
    {
        public readonly StringBuilder Buffer = new();
        public int RawLength;
        public bool ReadCapped;
        public int OmittedLines;
    }

    public static string? ClassifyNoise(string path, bool binary, int churn, long byteSize, bool allowSoftSkip = true)
    {
        if (binary)
            return "二进制文件";
        if (byteSize > OversizedBlobBytes)
            return $"超大文件 ({byteSize / 1_048_576.0:F1} MB)";
        string normalized = path.Replace('\\', '/');
        string name = Path.GetFileName(normalized);
        if (LockFiles.Contains(name))
            return "锁文件";
        if (
            name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".min.mjs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".min.cjs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".min.css", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".bundle.js", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".map", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".tsbuildinfo", StringComparison.OrdinalIgnoreCase)
        )
            return "构建产物";

        var segments = normalized.Split('/');
        for (int i = 0; i < segments.Length - 1; i++)
            if (AlwaysNoiseDirs.Contains(segments[i]))
                return "依赖或构建产物";

        if (!allowSoftSkip)
            return null;

        bool largeSoft = churn > 80 || byteSize > 16_000;
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (SoftNoiseDirs.Contains(segments[i]) && largeSoft)
                return "构建或三方产物";
            if (
                segments[i].Equals("wwwroot", StringComparison.OrdinalIgnoreCase)
                && i + 1 < segments.Length - 1
                && segments[i + 1].Equals("lib", StringComparison.OrdinalIgnoreCase)
                && largeSoft
            )
                return "三方静态库";
        }
        if ((name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".snap", StringComparison.OrdinalIgnoreCase)) && largeSoft)
            return "资源或快照文件";

        bool largeGen = churn > 120 || byteSize > 24_000;
        if (
            largeGen
            && (
                name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".generated.ts", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".generated.js", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".pb.go", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("_pb2.py", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".pb.cc", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".pb.h", StringComparison.OrdinalIgnoreCase)
            )
        )
            return "自动生成文件";

        return null;
    }

    // Lower tier number = higher signal for understanding the commit's intent.
    // Within each tier, larger churn files come first so major feature changes get detailed diffs.
    internal static int FileTier(RawFileMeta meta)
    {
        if (meta.Status == 'D' || (meta.Status == 'R' && meta.Churn == 0))
            return 4;
        string ext = Path.GetExtension(meta.File.Path);
        if (CodeExtensions.Contains(ext))
            return meta.Status is 'M' or 'R' or 'T' ? 1 : 2;
        if (StyleOrDataExtensions.Contains(ext) && (meta.Churn > 300 || meta.ByteSize > 32_000))
            return 3;
        return 2;
    }

    internal static string TopDirectory(string path)
    {
        string normalized = path.Replace('\\', '/');
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1)
            return "根目录";
        if (parts.Length == 2)
            return parts[0];
        return parts[0] + "/" + parts[1];
    }

    internal static Dictionary<string, int> BuildHeaderLookup(IReadOnlyList<Change> files)
    {
        var map = new Dictionary<string, int>(files.Count * 2, StringComparer.Ordinal);
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            string p = f.Path;
            string from = f.Index == 'R' && f.From != null ? f.From : p;
            map.TryAdd($"diff --git a/{from} b/{p}", i);
            map.TryAdd($"diff --git a/{p} b/{p}", i);
            if (f.From != null)
                map.TryAdd($"diff --git a/{f.From} b/{f.From}", i);
        }
        return map;
    }

    internal static int MatchHeaderIndex(string line, Dictionary<string, int> lookup, IReadOnlyList<Change> files)
    {
        if (lookup.TryGetValue(line, out int idx))
            return idx;
        if (line.StartsWith("diff --git ", StringComparison.Ordinal))
        {
            string rest = line["diff --git ".Length..];
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                if (rest.EndsWith("b/" + f.Path, StringComparison.Ordinal) || rest.EndsWith($"\"b/{f.Path}\"", StringComparison.Ordinal))
                    return i;
            }
        }
        return -1;
    }

    internal static bool CanUseFastPath(RawFileMeta[] metas, string?[] skipReasons)
    {
        if (metas.Length == 0 || metas.Length > FastPathMaxFiles)
            return false;
        int churn = 0;
        for (int i = 0; i < metas.Length; i++)
        {
            if (skipReasons[i] != null)
                return false;
            if (metas[i].ByteSize > FastPathMaxBlobBytes)
                return false;
            churn += metas[i].Churn;
            if (churn > FastPathMaxChurn)
                return false;
        }
        return true;
    }

    internal static int ChooseContextLines(RawFileMeta[] metas, IReadOnlyList<int> selectedCore, int remainingBudget)
    {
        long estimate = 0;
        foreach (int i in selectedCore)
        {
            long byLines = (long)metas[i].Churn * 75 + 220;
            long bySize = metas[i].Status == 'A' && metas[i].ByteSize > 0 ? Math.Min(metas[i].ByteSize, 300_000) : 0;
            estimate += Math.Max(byLines, bySize);
        }
        if (estimate <= remainingBudget * 0.85)
            return 3;
        if (estimate <= remainingBudget * 2.2)
            return 1;
        return 0;
    }

    // Pick which core files to fetch diffs for: focus on the largest-change core files,
    // plus a handful of tiny modified glue/entry files (routes, types, exports).
    internal static (int[] MajorIndices, int[] SmallModifiedIndices) SelectDetailedTargets(RawFileMeta[] metas, string?[] skipReasons, int budget)
    {
        var core = new List<int>();
        for (int i = 0; i < metas.Length; i++)
            if (skipReasons[i] == null)
                core.Add(i);

        if (core.Count == 0)
            return ([], []);

        // If the total file count is modest and churn is light, include all core files.
        int maxMajor = Math.Clamp(budget / 2_200, 4, MaxMajorFiles);
        if (core.Count <= maxMajor)
        {
            var allOrdered = core.OrderBy(i => FileTier(metas[i])).ThenByDescending(i => metas[i].Churn).ThenBy(i => i).ToArray();
            return (allOrdered, []);
        }

        // Prioritize core code files with the largest meaningful changes.
        var major = core.OrderBy(i => FileTier(metas[i]) <= 2 ? 0 : 1)
            .ThenByDescending(i => metas[i].Churn)
            .ThenBy(i => FileTier(metas[i]))
            .ThenBy(i => i)
            .Take(maxMajor)
            .ToArray();
        var majorSet = major.ToHashSet();

        // Also keep a few tiny modified files (e.g. route/export/index edits) that cost almost nothing.
        var smallModified = core.Where(i => !majorSet.Contains(i) && metas[i].Status is 'M' or 'R' && metas[i].Churn is > 0 and <= 15 && FileTier(metas[i]) <= 2)
            .OrderByDescending(i => metas[i].Churn)
            .ThenBy(i => i)
            .Take(MaxSmallModifiedFiles)
            .ToArray();

        return (major, smallModified);
    }

    internal static string BuildOverview(RawFileMeta[] metas, string?[] skipReasons, int maxChars)
    {
        int totalAdded = metas.Sum(m => m.Added);
        int totalDeleted = metas.Sum(m => m.Deleted);
        var sb = new StringBuilder();
        sb.Append($"变更概览（共 {metas.Length} 个文件，+{totalAdded} / -{totalDeleted} 行，按改动量排序）：");

        // Sort overview by core first, then largest churn first so the AI sees the main changes immediately.
        var ordered = metas
            .Select((m, idx) => (Meta: m, Skip: skipReasons[idx], Index: idx))
            .OrderBy(x => x.Skip != null ? 1 : 0)
            .ThenByDescending(x => x.Meta.Churn)
            .ThenBy(x => FileTier(x.Meta))
            .ThenBy(x => x.Index)
            .ToArray();

        int shown = 0;
        const int tailReserve = 240;
        for (int i = 0; i < ordered.Length; i++)
        {
            var (m, skip, _) = ordered[i];
            string path = m.Status == 'R' && m.File.From != null ? $"{m.File.From} -> {m.File.Path}" : m.File.Path;
            string stat = m.Binary ? "二进制" : $"+{m.Added} / -{m.Deleted}";
            string suffix = skip != null ? $"，{skip}，已省略正文" : "";
            string row = $"\n- {m.Status} {path} ({stat}{suffix})";
            if (sb.Length + row.Length + (i < ordered.Length - 1 ? tailReserve : 0) > maxChars)
                break;
            sb.Append(row);
            shown++;
        }

        if (shown < ordered.Length)
        {
            int rest = ordered.Length - shown;
            var groups = ordered
                .Skip(shown)
                .GroupBy(x => TopDirectory(x.Meta.File.Path), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .Take(6)
                .Select(g => $"{g.Key} ({g.Count()})");
            sb.Append($"\n- ... 其余 {rest} 个文件分布在：").Append(string.Join("、", groups));
        }

        return sb.Length <= maxChars ? sb.ToString() : TrimLines(sb.ToString(), maxChars, "\n... [文件清单已截断]");
    }

    internal static CommitPatchPlan BuildCompactPlan(
        RawFileMeta[] metas,
        string?[] skipReasons,
        int[] majorIndices,
        int[] smallModifiedIndices,
        Dictionary<int, CapturedDiff> captured,
        int contextLines,
        int diffBudget,
        int? fastPathRawLength = null,
        string? fastPathDiff = null
    )
    {
        int effectiveBudget = fastPathDiff != null ? diffBudget : Math.Clamp(Math.Min(diffBudget, DefaultDiffBudget), MinDiffBudget, diffBudget);
        int overviewLimit = Math.Min(10_000, Math.Max(1_800, effectiveBudget / 3));
        string overview = BuildOverview(metas, skipReasons, overviewLimit);

        if (fastPathDiff != null && fastPathRawLength is int fastLen)
        {
            var fastEntries = new CommitFileEntry[metas.Length];
            for (int i = 0; i < metas.Length; i++)
            {
                string part = captured.TryGetValue(i, out var cap) ? cap.Buffer.ToString() : "";
                fastEntries[i] = new CommitFileEntry(
                    metas[i].File,
                    metas[i].Status,
                    metas[i].Added,
                    metas[i].Deleted,
                    metas[i].Binary,
                    metas[i].ByteSize,
                    null,
                    part,
                    part.Length,
                    false,
                    false
                );
            }
            return new CommitPatchPlan(metas.Select(m => m.File).ToArray(), fastEntries, overview, fastPathDiff, 3, 0, metas.Length, 0, 0, fastLen, fastLen, FastPath: true);
        }

        int noiseFiles = skipReasons.Count(r => r != null);
        int totalCore = metas.Length - noiseFiles;
        string sectionHeader = "\n\n主要改动文件差异：\n";
        int bodyBudget = Math.Max(0, effectiveBudget - overview.Length - sectionHeader.Length - 32);

        var included = new Dictionary<int, (string Diff, bool Truncated)>();
        int truncatedFiles = 0;
        int includedCoreChars = 0;
        int rawCoreChars = 0;

        // First reserve a tiny slice for small modified entry/glue files that fit cleanly.
        int smallUsed = 0;
        var keptSmall = new List<(int Index, string Text)>();
        foreach (int idx in smallModifiedIndices)
        {
            if (!captured.TryGetValue(idx, out var cap) || cap.Buffer.Length == 0)
                continue;
            string text = cap.Buffer.ToString();
            rawCoreChars += Math.Max(cap.RawLength, text.Length);
            if (text.Length <= SmallModifiedMaxDiffChars && smallUsed + text.Length + 2 <= SmallModifiedBudgetCap)
            {
                keptSmall.Add((idx, text));
                smallUsed += text.Length + 2;
            }
        }

        // Allocate the main budget across major changed files via fair water-filling.
        var majorItems = new List<(int Index, string Text, int RawLen, bool ReadCapped, int OmittedLines)>();
        foreach (int idx in majorIndices)
        {
            if (!captured.TryGetValue(idx, out var cap) || cap.Buffer.Length == 0)
                continue;
            string text = cap.Buffer.ToString();
            int rawLen = Math.Max(cap.RawLength, text.Length);
            rawCoreChars += rawLen;
            majorItems.Add((idx, text, rawLen, cap.ReadCapped, cap.OmittedLines));
        }

        int majorBudget = Math.Max(0, bodyBudget - smallUsed);
        if (majorItems.Count > 0 && majorBudget >= MinFileDiffQuota)
        {
            int maxKeep = Math.Min(majorItems.Count, Math.Max(1, majorBudget / MinFileDiffQuota));
            if (majorItems.Count > maxKeep)
                majorItems = majorItems.Take(maxKeep).ToList();

            int available = Math.Max(0, majorBudget - Math.Max(0, majorItems.Count - 1) * 2);
            // Cap each single file when multiple major files share the budget so one giant file cannot starve others.
            int perFileCap = majorItems.Count >= 3 ? Math.Max(MaxSingleFileQuota, available / Math.Max(2, majorItems.Count / 2)) : available;
            var cappedLengths = majorItems.Select(x => Math.Min(x.Text.Length, perFileCap)).ToArray();
            var quotas = AllocateWaterFill(cappedLengths, available);

            for (int i = 0; i < majorItems.Count; i++)
            {
                var item = majorItems[i];
                int quota = quotas[i];
                bool trunc = item.ReadCapped;
                string chunk;
                if (item.Text.Length <= quota)
                {
                    chunk = item.Text;
                    if (item.ReadCapped && item.OmittedLines > 0)
                    {
                        string note = $"\n... [该文件差异较长，已省略其余约 {item.OmittedLines} 行]";
                        if (chunk.Length + note.Length <= quota)
                            chunk += note;
                    }
                }
                else
                {
                    chunk = TruncateFileDiff(item.Text, quota, metas[item.Index].Status);
                    trunc = true;
                }
                included[item.Index] = (chunk, trunc);
                if (trunc)
                    truncatedFiles++;
                includedCoreChars += chunk.Length;
            }
        }

        foreach (var (idx, text) in keptSmall)
        {
            if (included.ContainsKey(idx))
                continue;
            if (includedCoreChars + text.Length + 2 > bodyBudget)
                break;
            included[idx] = (text, false);
            includedCoreChars += text.Length;
        }

        // Assemble body ordered by impact (major files first by churn descending, then small modified files).
        var bodyOrder = majorIndices.Concat(smallModifiedIndices).Where(included.ContainsKey).Distinct().ToArray();
        var body = new StringBuilder();
        foreach (int idx in bodyOrder)
        {
            if (body.Length > 0)
                body.Append("\n\n");
            body.Append(included[idx].Diff);
        }

        var entries = new CommitFileEntry[metas.Length];
        int omittedCoreFiles = 0;
        for (int i = 0; i < metas.Length; i++)
        {
            var m = metas[i];
            string? skip = skipReasons[i];
            int rawLen = captured.TryGetValue(i, out var cap) ? Math.Max(cap.RawLength, cap.Buffer.Length) : 0;
            if (skip != null)
            {
                entries[i] = new CommitFileEntry(m.File, m.Status, m.Added, m.Deleted, m.Binary, m.ByteSize, skip, "", 0, false, false);
                continue;
            }
            if (included.TryGetValue(i, out var chosen))
            {
                entries[i] = new CommitFileEntry(m.File, m.Status, m.Added, m.Deleted, m.Binary, m.ByteSize, null, chosen.Diff, rawLen, chosen.Truncated, false);
            }
            else
            {
                omittedCoreFiles++;
                entries[i] = new CommitFileEntry(m.File, m.Status, m.Added, m.Deleted, m.Binary, m.ByteSize, null, "", rawLen, false, true);
            }
        }

        string compactDiff;
        if (body.Length == 0)
        {
            compactDiff = overview.Length <= effectiveBudget ? overview : TrimLines(overview, effectiveBudget, "\n... [已截断]");
        }
        else
        {
            var full = new StringBuilder(overview.Length + sectionHeader.Length + body.Length);
            full.Append(overview);
            full.Append(sectionHeader);
            full.Append(body);
            compactDiff = full.Length <= effectiveBudget ? full.ToString() : TrimLines(full.ToString(), effectiveBudget, "\n... [已按预算截断]");
        }

        return new CommitPatchPlan(
            metas.Select(m => m.File).ToArray(),
            entries,
            overview,
            compactDiff,
            contextLines,
            noiseFiles,
            FocusedFiles: included.Count,
            TruncatedFiles: truncatedFiles,
            OmittedCoreFiles: omittedCoreFiles,
            RawCoreChars: rawCoreChars,
            IncludedCoreChars: includedCoreChars,
            FastPath: false
        );
    }

    internal static int[] AllocateWaterFill(int[] lengths, int budget)
    {
        int n = lengths.Length;
        var quotas = new int[n];
        if (n == 0 || budget <= 0)
            return quotas;
        var order = Enumerable.Range(0, n).OrderBy(i => lengths[i]).ToArray();
        int remaining = budget;
        for (int pos = 0; pos < n; pos++)
        {
            int left = n - pos;
            int fair = remaining / left;
            int idx = order[pos];
            int give = Math.Min(lengths[idx], fair);
            quotas[idx] = give;
            remaining -= give;
        }
        return quotas;
    }

    public static string TruncateFileDiff(string diff, int quota, char status)
    {
        if (diff.Length <= quota)
            return diff;
        if (quota < 120)
            return TrimLines(diff, quota, "...");

        var lines = diff.Split('\n');
        int firstHunk = Array.FindIndex(lines, l => l.StartsWith("@@ ", StringComparison.Ordinal));
        if (firstHunk < 0)
            return TrimLines(diff, quota, "\n... [差异已截断]");

        var header = string.Join('\n', lines[..firstHunk]);
        if (header.Length + 60 >= quota)
            return TrimLines(diff, quota, "\n... [差异已截断]");

        var hunks = new List<string[]>();
        int start = firstHunk;
        for (int i = firstHunk + 1; i <= lines.Length; i++)
        {
            if (i == lines.Length || lines[i].StartsWith("@@ ", StringComparison.Ordinal))
            {
                hunks.Add(lines[start..i]);
                start = i;
            }
        }

        var sb = new StringBuilder(quota);
        sb.Append(header);
        int bodyBudget = quota - sb.Length - 1;

        if (hunks.Count == 1)
        {
            var hunk = hunks[0];
            sb.Append('\n').Append(hunk[0]);
            int innerBudget = quota - sb.Length;
            if (hunk.Length <= 1 || innerBudget < 80)
                return TrimLines(sb.ToString(), quota, "\n... [差异已截断]");

            var bodyLines = hunk[1..];
            if (status == 'D')
            {
                string marker = "\n... [已删除文件，其余行已省略]";
                string head = TakeTopLines(bodyLines, Math.Max(0, innerBudget - marker.Length), out int taken);
                if (head.Length > 0)
                    sb.Append('\n').Append(head);
                int omitted = bodyLines.Length - taken;
                if (omitted > 0)
                    sb.Append($"\n... [已删除文件，其余约 {omitted} 行已省略]");
                return sb.Length <= quota ? sb.ToString() : TrimLines(sb.ToString(), quota, "\n... [已截断]");
            }

            const string markerTemplate = "\n... [该文件较长，中间省略约 99999 行] ...\n";
            int usable = Math.Max(0, innerBudget - markerTemplate.Length);
            int headBudget = (int)(usable * 0.75);
            int tailBudget = usable - headBudget;
            string top = TakeTopLines(bodyLines, headBudget, out int topCount);
            int tailCount = 0;
            string tail = tailBudget >= 100 && topCount < bodyLines.Length ? TakeBottomLines(bodyLines, topCount, tailBudget, out tailCount) : "";
            if (tail.Length == 0)
                tailCount = 0;
            int skipped = Math.Max(0, bodyLines.Length - topCount - tailCount);
            if (top.Length > 0)
                sb.Append('\n').Append(top);
            if (skipped > 0)
                sb.Append($"\n... [该文件较长，中间省略约 {skipped} 行] ...");
            if (tail.Length > 0)
                sb.Append('\n').Append(tail);
            return sb.Length <= quota ? sb.ToString() : TrimLines(sb.ToString(), quota, "\n... [已截断]");
        }

        var hunkTexts = hunks.Select(h => string.Join('\n', h)).ToArray();
        const int minHunkQuota = 110;
        int keptHunks = Math.Min(hunks.Count, Math.Max(1, bodyBudget / minHunkQuota));
        int footerReserve = keptHunks < hunks.Count ? 42 : 0;
        int usableHunkBudget = Math.Max(0, bodyBudget - footerReserve - keptHunks);
        var hunkQuotas = AllocateWaterFill(hunkTexts.Take(keptHunks).Select(t => t.Length).ToArray(), usableHunkBudget);

        for (int i = 0; i < keptHunks; i++)
        {
            string hText = hunkTexts[i];
            int hQuota = hunkQuotas[i];
            string piece = hText.Length <= hQuota ? hText : TrimLines(hText, hQuota, "\n... [块内其余行已省略]");
            if (sb.Length + 1 + piece.Length > quota - footerReserve)
                break;
            sb.Append('\n').Append(piece);
        }
        int omittedHunks = hunks.Count - keptHunks;
        if (omittedHunks > 0)
        {
            string tailNote = $"\n... [其余 {omittedHunks} 处改动块已省略]";
            if (sb.Length + tailNote.Length <= quota)
                sb.Append(tailNote);
        }
        return sb.Length <= quota ? sb.ToString() : TrimLines(sb.ToString(), quota, "\n... [已截断]");
    }

    static string TakeTopLines(string[] lines, int budget, out int count)
    {
        var sb = new StringBuilder();
        count = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            int add = lines[i].Length + (count > 0 ? 1 : 0);
            if (sb.Length + add > budget)
                break;
            if (count > 0)
                sb.Append('\n');
            sb.Append(lines[i]);
            count++;
        }
        return sb.ToString();
    }

    static string TakeBottomLines(string[] lines, int minIndex, int budget, out int count)
    {
        var picked = new List<string>();
        int len = 0;
        for (int i = lines.Length - 1; i >= minIndex; i--)
        {
            int add = lines[i].Length + (picked.Count > 0 ? 1 : 0);
            if (len + add > budget)
                break;
            picked.Add(lines[i]);
            len += add;
        }
        picked.Reverse();
        count = picked.Count;
        return string.Join('\n', picked);
    }

    public static string TrimLines(string text, int maxChars, string suffix)
    {
        if (text.Length <= maxChars)
            return text;
        if (maxChars <= suffix.Length)
            return SafeSubstring(text, maxChars);
        int limit = maxChars - suffix.Length;
        int cut = text.LastIndexOf('\n', Math.Min(limit, text.Length - 1));
        if (cut < limit / 2)
            cut = limit;
        return SafeSubstring(text, cut) + suffix;
    }

    internal static string SafeSubstring(string text, int length)
    {
        if (length <= 0)
            return "";
        if (length >= text.Length)
            return text;
        if (char.IsHighSurrogate(text[length - 1]))
            length--;
        return text[..length];
    }

    internal static string ClampLine(ReadOnlySpan<char> line, int maxChars)
    {
        if (line.Length <= maxChars)
            return line.ToString();
        int keep = maxChars;
        if (keep > 0 && char.IsHighSurrogate(line[keep - 1]))
            keep--;
        return string.Concat(line[..keep], " ... [行过长已截断]");
    }

    internal static void CaptureLine(ReadOnlySpan<char> line, CapturedDiff target, bool compactMetadata, ref int totalCapturedChars)
    {
        target.RawLength += line.Length + 1;
        if (compactMetadata && line.StartsWith("index ", StringComparison.Ordinal) && line.Contains("..", StringComparison.Ordinal))
            return;

        if (target.ReadCapped)
        {
            if (line.StartsWith("@@ ", StringComparison.Ordinal) && target.Buffer.Length < PerFileReadLimit + 3_000 && totalCapturedChars < TotalReadLimit)
            {
                string hunk = ClampLine(line, CompactMaxLineChars);
                target.Buffer.Append('\n').Append(hunk);
                totalCapturedChars += hunk.Length + 1;
            }
            else
            {
                target.OmittedLines++;
            }
            return;
        }

        string formatted = compactMetadata ? ClampLine(line, CompactMaxLineChars) : line.ToString();
        int add = formatted.Length + (target.Buffer.Length > 0 ? 1 : 0);
        if (target.Buffer.Length + add > PerFileReadLimit || totalCapturedChars + add > TotalReadLimit)
        {
            target.ReadCapped = true;
            target.OmittedLines++;
            return;
        }
        if (target.Buffer.Length > 0)
            target.Buffer.Append('\n');
        target.Buffer.Append(formatted);
        totalCapturedChars += add;
    }

    internal static Dictionary<string, (int Added, int Deleted, bool Binary)> ParseNumstat(string output)
    {
        var result = new Dictionary<string, (int, int, bool)>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(output))
            return result;
        var tokens = output.Split('\0');
        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i];
            if (token.Length == 0)
                continue;
            int t1 = token.IndexOf('\t');
            int t2 = t1 >= 0 ? token.IndexOf('\t', t1 + 1) : -1;
            if (t1 < 0 || t2 < 0)
                continue;
            string a = token[..t1],
                d = token[(t1 + 1)..t2],
                path = token[(t2 + 1)..];
            if (path.Length == 0)
            {
                if (i + 2 >= tokens.Length)
                    break;
                i++;
                path = tokens[++i];
            }
            bool binary = a == "-" || d == "-";
            int added =
                binary ? 0
                : int.TryParse(a, out var av) ? av
                : 0;
            int deleted =
                binary ? 0
                : int.TryParse(d, out var dv) ? dv
                : 0;
            result[path] = (added, deleted, binary);
        }
        return result;
    }

    internal static Dictionary<string, (char Status, string? OldSha, string? NewSha)> ParseRaw(string output)
    {
        var result = new Dictionary<string, (char, string?, string?)>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(output))
            return result;
        var tokens = output.Split('\0');
        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i];
            if (token.Length == 0 || token[0] != ':')
                continue;
            var cols = token[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length < 5)
                continue;
            string oldMode = cols[0],
                newMode = cols[1],
                oldSha = cols[2],
                newSha = cols[3],
                statusText = cols[4];
            char status = statusText[0];
            if (i + 1 >= tokens.Length)
                break;
            string path = tokens[++i];
            if (status is 'R' or 'C')
            {
                if (i + 1 >= tokens.Length)
                    break;
                path = tokens[++i];
            }
            string? srcBlob = oldMode is "000000" or "160000" || AllZeros(oldSha) ? null : oldSha;
            string? dstBlob = newMode is "000000" or "160000" || AllZeros(newSha) ? null : newSha;
            result[path] = (status, srcBlob, dstBlob);
        }
        return result;
    }

    static bool AllZeros(string s)
    {
        if (s.Length == 0)
            return true;
        foreach (char c in s)
            if (c != '0')
                return false;
        return true;
    }
}

public sealed partial class Repository
{
    public async Task<CommitPatchPlan> PrepareCommitPatch(Change[] files, int diffBudget = CommitPatchPlanner.DefaultDiffBudget, CancellationToken ct = default)
    {
        await VerifyFiles(files, ct);
        if (files.Any(c => !c.Staged))
            throw new InvalidOperationException("只允许使用所选文件的已暂存修改。");
        diffBudget = Math.Max(diffBudget, CommitPatchPlanner.MinDiffBudget);

        // 1. Collect lightweight numstat and raw metadata across all selected staged files.
        var numstat = new Dictionary<string, (int Added, int Deleted, bool Binary)>(StringComparer.Ordinal);
        var rawInfo = new Dictionary<string, (char Status, string? OldSha, string? NewSha)>(StringComparer.Ordinal);
        foreach (var paths in WorkBatches(files, true))
        {
            string ns = (await Run(["diff", "--cached", "-M", "--numstat", "-z", "--no-ext-diff", "--no-textconv", "--", .. paths], ct: ct)).Require();
            foreach (var kv in CommitPatchPlanner.ParseNumstat(ns))
                numstat[kv.Key] = kv.Value;

            string raw = (await Run(["diff", "--cached", "-M", "--raw", "--no-abbrev", "-z", "--no-ext-diff", "--no-textconv", "--", .. paths], ct: ct)).Require();
            foreach (var kv in CommitPatchPlanner.ParseRaw(raw))
                rawInfo[kv.Key] = kv.Value;
        }

        // 2. Query blob sizes once via cat-file --batch-check so multi-MB single-line files are detected before diffing.
        var shas = new List<string>();
        var shaSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, (_, oldSha, newSha)) in rawInfo)
        {
            if (oldSha != null && shaSet.Add(oldSha))
                shas.Add(oldSha);
            if (newSha != null && shaSet.Add(newSha))
                shas.Add(newSha);
        }
        var blobSizes = new Dictionary<string, long>(StringComparer.Ordinal);
        if (shas.Count > 0)
        {
            string batchIn = string.Join('\n', shas) + "\n";
            var sized = await Run(["cat-file", "--batch-check=%(objectsize)"], stdin: batchIn, ct: ct, log: false);
            if (sized.Code == 0)
            {
                var sizeLines = sized.Output.Split('\n');
                for (int i = 0; i < shas.Count && i < sizeLines.Length; i++)
                    if (long.TryParse(sizeLines[i].Trim(), out long bytes))
                        blobSizes[shas[i]] = bytes;
            }
        }

        // 3. Build per-file metadata and classify noise.
        var metas = new CommitPatchPlanner.RawFileMeta[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            var f = files[i];
            numstat.TryGetValue(f.Path, out var ns);
            rawInfo.TryGetValue(f.Path, out var ri);
            char status =
                ri.Status != '\0' ? ri.Status
                : f.Index is '?' or ' ' ? 'M'
                : f.Index;
            long oldSize = ri.OldSha != null && blobSizes.TryGetValue(ri.OldSha, out var os) ? os : 0;
            long newSize = ri.NewSha != null && blobSizes.TryGetValue(ri.NewSha, out var ns2) ? ns2 : 0;
            long byteSize = Math.Max(oldSize, newSize);
            int added = ns.Added,
                deleted = ns.Deleted;
            bool binary = ns.Binary;
            if (f.Index == 'R' && f.From != null && !numstat.ContainsKey(f.Path) && numstat.TryGetValue(f.From, out var oldNs))
            {
                deleted += oldNs.Deleted;
                binary |= oldNs.Binary;
            }
            metas[i] = new CommitPatchPlanner.RawFileMeta(f, status, added, deleted, binary, byteSize);
        }

        var skipReasons = new string?[metas.Length];
        for (int i = 0; i < metas.Length; i++)
            skipReasons[i] = CommitPatchPlanner.ClassifyNoise(metas[i].File.Path, metas[i].Binary, metas[i].Churn, metas[i].ByteSize, allowSoftSkip: true);

        if (skipReasons.All(r => r != null))
        {
            for (int i = 0; i < metas.Length; i++)
                skipReasons[i] = CommitPatchPlanner.ClassifyNoise(metas[i].File.Path, metas[i].Binary, metas[i].Churn, metas[i].ByteSize, allowSoftSkip: false);
        }

        // 4. Fast path: modest commits without noise files keep the exact raw unified diff.
        int fastLimit = Math.Min(diffBudget, CommitPatchPlanner.FastPathDiffLimit);
        if (CommitPatchPlanner.CanUseFastPath(metas, skipReasons))
        {
            var fastCaptured = new Dictionary<int, CommitPatchPlanner.CapturedDiff>();
            var lookup = CommitPatchPlanner.BuildHeaderLookup(files);
            var rawSb = new StringBuilder();
            int currentIdx = -1;
            int maxLine = 0;
            bool exceeded = false;

            foreach (var paths in WorkBatches(files, true))
            {
                if (exceeded)
                    break;
                (await Run(["diff", "--cached", "-M", "--no-ext-diff", "--no-textconv", "--", .. paths], ct: ct, stdoutLine: span =>
                    {
                        if (exceeded)
                            return;
                        if (span.Length > maxLine)
                            maxLine = span.Length;
                        if (maxLine > 4_000 || rawSb.Length + span.Length + 1 > fastLimit)
                        {
                            exceeded = true;
                            return;
                        }
                        string line = span.ToString();
                        if (rawSb.Length > 0)
                            rawSb.Append('\n');
                        rawSb.Append(line);
                        if (line.StartsWith("diff --git ", StringComparison.Ordinal))
                            currentIdx = CommitPatchPlanner.MatchHeaderIndex(line, lookup, files);
                        if (currentIdx >= 0)
                        {
                            if (!fastCaptured.TryGetValue(currentIdx, out var cap))
                                fastCaptured[currentIdx] = cap = new CommitPatchPlanner.CapturedDiff();
                            if (cap.Buffer.Length > 0)
                                cap.Buffer.Append('\n');
                            cap.Buffer.Append(line);
                            cap.RawLength += line.Length + 1;
                        }
                    })).Require();
            }

            if (!exceeded && rawSb.Length > 0)
            {
                string rawText = rawSb.ToString();
                return CommitPatchPlanner.BuildCompactPlan(
                    metas,
                    skipReasons,
                    [],
                    [],
                    fastCaptured,
                    contextLines: 3,
                    diffBudget: diffBudget,
                    fastPathRawLength: rawText.Length,
                    fastPathDiff: rawText
                );
            }
        }

        // 5. Focused compact path: full overview + detailed diffs only for major changed core files
        //    (plus a few tiny modified glue files), sized for fast, reliable single-shot generation.
        int effectiveBudget = Math.Clamp(Math.Min(diffBudget, CommitPatchPlanner.DefaultDiffBudget), CommitPatchPlanner.MinDiffBudget, diffBudget);
        var (majorIndices, smallModifiedIndices) = CommitPatchPlanner.SelectDetailedTargets(metas, skipReasons, effectiveBudget);
        var targetIndices = majorIndices.Concat(smallModifiedIndices).Distinct().ToArray();

        int overviewEst = Math.Min(10_000, Math.Max(1_800, effectiveBudget / 3));
        int ctx = CommitPatchPlanner.ChooseContextLines(metas, targetIndices, Math.Max(2_000, effectiveBudget - overviewEst));

        var captured = new Dictionary<int, CommitPatchPlanner.CapturedDiff>();
        if (targetIndices.Length > 0)
        {
            var targetChanges = targetIndices.Select(i => metas[i].File).ToArray();
            var localLookup = CommitPatchPlanner.BuildHeaderLookup(targetChanges);
            int totalCaptured = 0;
            bool compactMeta = ctx < 3 || targetIndices.Length > 8 || metas.Sum(m => m.Churn) > 500;

            foreach (var paths in WorkBatches(targetChanges, true))
            {
                int currentMetaIdx = -1;
                (await Run(["diff", "--cached", "-M", $"-U{ctx}", "--no-ext-diff", "--no-textconv", "--", .. paths], ct: ct, stdoutLine: span =>
                    {
                        if (span.StartsWith("diff --git ", StringComparison.Ordinal))
                        {
                            int local = CommitPatchPlanner.MatchHeaderIndex(span.ToString(), localLookup, targetChanges);
                            currentMetaIdx = local >= 0 ? targetIndices[local] : -1;
                        }
                        if (currentMetaIdx < 0)
                            return;
                        if (!captured.TryGetValue(currentMetaIdx, out var cap))
                            captured[currentMetaIdx] = cap = new CommitPatchPlanner.CapturedDiff();
                        CommitPatchPlanner.CaptureLine(span, cap, compactMetadata: compactMeta, ref totalCaptured);
                    })).Require();
            }
        }

        return CommitPatchPlanner.BuildCompactPlan(metas, skipReasons, majorIndices, smallModifiedIndices, captured, ctx, diffBudget);
    }
}
