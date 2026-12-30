using System.Text;
using BeautyGit.Core;

static class CommitPatchChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var repo = await Repository.Init(dir.CreateSubdirectory("AI 差异打包").FullName);
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        foreach (var key in new[] { "commit.gpgsign", "core.autocrlf", "rerere.enabled" })
            await Git("config", key, "false");
        await repo.SetIdentity("测试", "test@example.invalid");

        void Write(string rel, string content)
        {
            string full = repo.WorkPath(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        void WriteBytes(string rel, byte[] bytes)
        {
            string full = repo.WorkPath(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
        async Task<Change[]> Staged() => (await repo.ReadChanges()).Where(c => c.Staged).ToArray();
        var template = CommitTemplate.Defaults()[0];

        // 1. Unborn branch fast path
        Write("src/init.ts", "export const version = 1;\n");
        await repo.Stage(null);
        var unborn = await repo.PrepareCommitPatch(await Staged());
        test(unborn.FastPath && !unborn.Compacted && !unborn.NeedsModeChoice &&
            unborn.CompactDiff.Contains("export const version = 1;"), "unborn branch uses fast path");
        await repo.Commit("init");

        // 2. Normal small commit fast path + rename detection
        Write("src/app.ts", "export function greet(name: string) {\n  return 'hi ' + name;\n}\n");
        Write("src/old.ts", "export const value = 42;\nexport const flag = true;\n");
        await repo.Stage(null);
        await repo.Commit("base");

        Write("src/app.ts", "export function greet(name: string) {\n  return 'hello ' + name;\n}\n");
        await Git("mv", "src/old.ts", "src/new [1].ts");
        await repo.Stage(null);
        var smallFiles = await Staged();
        var smallPlan = await repo.PrepareCommitPatch(smallFiles);
        test(smallPlan.FastPath && !smallPlan.NeedsModeChoice && smallPlan.CompactDiff.Contains("rename from src/old.ts") &&
            smallPlan.CompactDiff.Contains("+  return 'hello ' + name;"), "small commit preserves exact unified diff and rename");
        test(smallPlan.ToastNote(CommitDiffMode.Compact) == ("已生成提交草稿", null), "small commit uses plain toast");
        await repo.Commit("small");

        // 3. Noise filtering (lockfile + minified + binary + >1MB single-line JSON) alongside real source edit
        Write("src/app.ts", "export function greet(name: string) {\n  return 'welcome ' + name;\n}\n");
        Write("package-lock.json", string.Concat(Enumerable.Range(0, 600).Select(i => $"\"pkg-{i}\": {{\"version\": \"1.0.{i}\"}},\n")));
        Write("assets/bundle.min.js", "var a=1;" + new string('x', 20_000) + "\n");
        WriteBytes("assets/logo.bin", [0, 1, 2, 255, 0, 13, 10, 99]);
        Write("data/huge.json", "{\"blob\":\"" + new string('z', 1_150_000) + "\"}\n");
        await repo.Stage(null);
        var noiseFiles = await Staged();
        var noisePlan = await repo.PrepareCommitPatch(noiseFiles);
        test(!noisePlan.FastPath && noisePlan.NoiseFiles == 4 && noisePlan.CoreFiles == 1 && !noisePlan.NeedsModeChoice,
            "noise files (lockfile, minified, binary, >1MB) are automatically skipped from diff body");
        test(noisePlan.CompactDiff.Contains("变更概览") && noisePlan.CompactDiff.Contains("package-lock.json") &&
            noisePlan.CompactDiff.Contains("data/huge.json") && noisePlan.CompactDiff.Contains("return 'welcome ' + name;") &&
            !noisePlan.CompactDiff.Contains("pkg-100") && !noisePlan.CompactDiff.Contains("zzzzzzzz"),
            "compact diff keeps overview for all files and full diff for core source");
        var noiseToast = noisePlan.ToastNote(CommitDiffMode.Compact);
        test(noiseToast.Summary.Contains("跳过 4 个") && noiseToast.Details != null, "noise-only skip toast explains omitted files");
        // Verify noise-only selection (no core files) still yields a valid non-empty prompt.
        var onlyNoise = noiseFiles.Where(f => f.Path != "src/app.ts").ToArray();
        var onlyNoisePlan = await repo.PrepareCommitPatch(onlyNoise);
        test(onlyNoisePlan.CoreFiles == 0 && !onlyNoisePlan.NeedsModeChoice &&
            template.Expand("main", onlyNoise.Select(f => f.Path), onlyNoisePlan.CompactDiff, "简体中文").Contains("package-lock.json"),
            "noise-only commit generates valid overview prompt without failing");
        await repo.Commit("noise");

        // 4. Medium-large commit (~34 staged files, >150KB raw diff, reproducing screenshot scenario)
        Write("src/api/index.ts", "export interface StatusNumberItem {\n  Status: number;\n  StatusText?: string;\n}\n");
        for (int i = 0; i < 24; i++)
            Write($"src/views/small-{i:D2}.ts", $"export const item{i} = 'feature-value-{i}';\nexport function run{i}() {{ return {i}; }}\n");
        for (int i = 0; i < 9; i++)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"// Component {i} header");
            sb.AppendLine($"export interface Props{i} {{ id: number; title: string; }}");
            for (int line = 0; line < 260; line++)
                sb.AppendLine($"export const block_{i}_{line} = 'customer-service-payload-{i}-{line}-' + '{new string('a', 36)}';");
            sb.AppendLine($"export default function Panel{i}() {{ return 'done-{i}'; }}");
            Write($"src/components/LargePanel{i}.vue", sb.ToString());
        }
        await repo.Stage(null);
        var thirtyFour = await Staged();
        int budget34 = template.DiffBudget("feat/customer-service", thirtyFour.Select(f => f.Path), "简体中文");
        var plan34 = await repo.PrepareCommitPatch(thirtyFour, budget34);
        string expanded34 = template.Expand("feat/customer-service", thirtyFour.Select(f => f.Path), plan34.CompactDiff, "简体中文");
        test(thirtyFour.Length == 34 && plan34.RawCoreChars > 120_000 && plan34.CompactDiff.Length <= budget34 &&
            expanded34.Length <= CommitTemplate.MaxPromptLength + 120,
            "34-file >120KB staged diff compacts safely within template budget");
        test(!plan34.NeedsModeChoice, "moderate 34-file commit generates directly without blocking dialog");
        test(thirtyFour.All(f => plan34.Overview.Contains(f.Path)), "overview includes all 34 staged file paths");
        var indexEntry = plan34.Entries.Single(e => e.File.Path == "src/api/index.ts");
        test(!indexEntry.Truncated && indexEntry.Diff.Contains("StatusNumberItem"),
            "water-filling keeps small core files 100% intact");
        test(plan34.TruncatedFiles > 0 && plan34.ToastNote(CommitDiffMode.Compact).Summary.Contains("已精简"),
            "large added files are truncated with clear summary toast");
        test((await repo.SelectedPatch(thirtyFour)).Length <= CommitPatchPlanner.DefaultDiffBudget,
            "SelectedPatch stays within budget on large diff");
        await repo.Commit("medium-large");

        // 5. Extreme mega-commit (>360KB core diff across multiple modules) -> triggers mode choice + Map-Reduce batches
        string[] modules = ["src/orders", "src/billing", "src/support", "src/analytics", "src/settings"];
        for (int i = 0; i < 20; i++)
        {
            string mod = modules[i % modules.Length];
            var sb = new StringBuilder();
            sb.AppendLine($"// Module {mod} file {i}");
            for (int line = 0; line < 260; line++)
                sb.AppendLine($"export function handler_{i}_{line}(x: number) {{ return x + {line} + '{new string('m', 42)}'; }}");
            Write($"{mod}/Service{i:D2}.ts", sb.ToString());
        }
        await repo.Stage(null);
        var megaFiles = await Staged();
        int megaBudget = template.DiffBudget("feat/mega", megaFiles.Select(f => f.Path), "简体中文");
        var megaPlan = await repo.PrepareCommitPatch(megaFiles, megaBudget);
        test(megaPlan.NeedsModeChoice && megaPlan.Batches.Length >= 2 && megaPlan.Batches.Length <= CommitPatchPlanner.MaxBatches,
            "extreme >350KB core diff enables mode choice and bounded directory-grouped batches");
        test(megaPlan.Batches.All(b => CommitPatchPlanner.BuildBatchPrompt("feat/mega", "简体中文", 0, megaPlan.Batches.Length, b).Length < CommitTemplate.MaxPromptLength),
            "every Map-Reduce batch prompt fits well within limit");
        var fakeNotes = megaPlan.Batches.Select((b, idx) => $"- 批次 {idx + 1}：更新 {b.Scope} 下 {b.Files.Length} 个服务文件").ToArray();
        string reduced = megaPlan.BuildReduceDiff(fakeNotes, megaBudget);
        string reducedPrompt = template.Expand("feat/mega", megaFiles.Select(f => f.Path), reduced, "简体中文");
        test(reduced.Length <= megaBudget && reducedPrompt.Contains("分批代码差异摘要") && reducedPrompt.Contains("批次 1"),
            "Map-Reduce final reduce diff merges overview and batch notes inside budget");
        test(!megaPlan.SummaryDiff.Contains("@@ ") && megaPlan.SummaryDiff.Contains("变更概览"),
            "SummaryOnly mode sends overview without code hunks");
        await repo.Commit("mega");

        // 6. Sensitive file detection across Compact, Batch, and SummaryOnly modes
        Write("src/clean.ts", "export const ok = true;\n");
        Write(".env.local", "APP_ENV=local\n");
        Write("src/config.ts", "export const endpoint = 'https://example.invalid';\nexport const api_key = \"sk-secretvalue1234567890\";\n");
        Write("src/alpha/big1.ts", string.Concat(Enumerable.Range(0, 500).Select(i => $"export const a{i} = '{new string('a', 65)}';\n")));
        Write("src/beta/big2.ts", string.Concat(Enumerable.Range(0, 500).Select(i => $"export const b{i} = '{new string('b', 65)}';\n")));
        await repo.Stage(null);
        var secFiles = await Staged();
        var secPlan = await repo.PrepareCommitPatch(secFiles);
        var compactSuspect = secPlan.SuspectFiles(CommitDiffMode.Compact).Select(f => f.Path).ToHashSet();
        var batchSuspect = secPlan.SuspectFiles(CommitDiffMode.Batch).Select(f => f.Path).ToHashSet();
        var summarySuspect = secPlan.SuspectFiles(CommitDiffMode.SummaryOnly).Select(f => f.Path).ToHashSet();
        test(compactSuspect.SetEquals([".env.local", "src/config.ts"]), "Compact mode flags both sensitive filename and sensitive content");
        test(secPlan.Batches.Length >= 2 && batchSuspect.SetEquals([".env.local", "src/config.ts"]),
            "Batch mode scans every batch and flags both sensitive filename and sensitive content");
        test(summarySuspect.SetEquals([".env.local"]), "SummaryOnly mode flags sensitive filename without false alarm on unsent diff content");
        await repo.Commit("security");

        // 7. Huge file list formatting (1500 paths) + multi-hunk truncation + UTF-16 surrogate safety
        var manyPaths = Enumerable.Range(1, 1500).Select(i => $"packages/module-{i % 20}/src/components/Component{i:D4}.vue").ToArray();
        string formattedMany = CommitTemplate.FormatFiles(manyPaths);
        int manyBudget = template.DiffBudget("main", manyPaths, "简体中文");
        test(formattedMany.Length <= 12_000 && formattedMany.Contains("等共 1500 个文件") &&
            template.Expand("main", manyPaths, "变更概览（共 1500 个文件）", "简体中文").Length <= CommitTemplate.MaxPromptLength + 120 &&
            manyBudget >= CommitPatchPlanner.MinDiffBudget,
            "CommitTemplate caps giant file lists and computes valid diff budget");

        var multiHunk = new StringBuilder();
        multiHunk.AppendLine("diff --git a/src/multi.ts b/src/multi.ts");
        multiHunk.AppendLine("--- a/src/multi.ts");
        multiHunk.AppendLine("+++ b/src/multi.ts");
        for (int h = 1; h <= 4; h++)
        {
            multiHunk.AppendLine($"@@ -{h * 50},5 +{h * 50},25 @@ function section{h}()");
            for (int l = 0; l < 12; l++)
                multiHunk.AppendLine($"+  const line_{h}_{l} = '🚀 payload {h}-{l} ' + '{new string('k', 30)}';");
        }
        string truncatedMulti = CommitPatchPlanner.TruncateFileDiff(multiHunk.ToString(), 900, 'M');
        test(truncatedMulti.Length <= 900 && truncatedMulti.Contains("section1()") && truncatedMulti.Contains("section2()") &&
            IsValidUtf16(truncatedMulti),
            "multi-hunk truncation preserves multiple hunk headers and valid UTF-16 surrogates");
    }

    static bool IsValidUtf16(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]))
            {
                if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return false;
                i++;
            }
            else if (char.IsLowSurrogate(s[i])) return false;
        }
        return true;
    }
}
