namespace BeautyGit.Core;

public record Technology(string Icon, string Kind, IReadOnlyDictionary<string, int> Languages, string[] Evidence)
{
    public static readonly Technology Empty = new("repo", "Git 仓库", new Dictionary<string, int>(), []);
    public bool IsSolution => Kind.Contains("解决方案", StringComparison.Ordinal);
    public string DisplayKind => IsSolution ? Kind.Replace(" 解决方案 · ", Strings.SolutionSuffix, StringComparison.Ordinal) : Localized(Kind);

    static string Localized(string name) =>
        name switch
        {
            "Git 仓库" => Strings.GitRepository,
            "C# 项目" => Strings.CSharpProject,
            "汇编" => Strings.AssemblyLanguage,
            "微信小程序" => Strings.WeChatMiniProgram,
            _ => name,
        };

    public string Summary => string.Join("  ·  ", new[] { DisplayKind }.Concat(Languages.Keys.Where(x => !Kind.Contains(x, StringComparison.Ordinal)).Select(Localized)));

    public bool Matches(string query)
    {
        var q = query.Trim();
        if (q.Length == 0)
            return true;
        if (Kind.Equals(q, StringComparison.OrdinalIgnoreCase) || Languages.Keys.Contains(q, StringComparer.OrdinalIgnoreCase))
            return true;
        if (q.Equals(".NET", StringComparison.OrdinalIgnoreCase) || q.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            return Icon is "cs" or "fs" or "vb" or "blazor" or "dotnetcore" or "sln";
        var alias = TechnologyCatalog.Lookup(q);
        // Short aliases need exact matching: "js" must not match every package.json.
        if (alias != null && (Languages.ContainsKey(alias) || TechnologyDetector.IconFor(alias) == Icon))
            return true;
        if (q.TrimStart('.').Equals("sln", StringComparison.OrdinalIgnoreCase))
            return IsSolution;
        if (q.TrimStart('.').Equals("slnx", StringComparison.OrdinalIgnoreCase))
            return Kind.EndsWith("SLNX", StringComparison.Ordinal);
        if (alias != null && (q.Length <= 3 || q.StartsWith('.')))
            return false;
        return Summary.Contains(q, StringComparison.OrdinalIgnoreCase) || Evidence.Any(e => e.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    public string Description =>
        string.Join(
            "\n",
            new[] { DisplayKind, string.Join("   ", Languages.Take(7).Select(x => $"{Localized(x.Key)}  {x.Value}")), string.Join("   ", Evidence.Take(5)) }.Where(x =>
                x.Length != 0
            )
        );
}

/// <summary>Scores the Git file list locally. No project or build script is executed.</summary>
public static class TechnologyDetector
{
    static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        ".hg",
        ".svn",
        ".vs",
        ".idea",
        "node_modules",
        "bower_components",
        "vendor",
        "third_party",
        "third-party",
        "vendors",
        "dist",
        "build",
        "out",
        "obj",
        "bin",
        "target",
        "coverage",
        "generated",
        "packages_cache",
        ".venv",
        "venv",
        "__pycache__",
        "site-packages",
        ".next",
        ".nuxt",
        ".output",
        ".angular",
        ".gradle",
        "Pods",
        ".dart_tool",
        ".yarn",
        ".pnpm-store",
        "__generated__",
        ".svelte-kit",
        ".turbo",
        ".cache",
        "DerivedData",
        ".terraform",
        ".zig-cache",
        "zig-out",
        ".ipynb_checkpoints",
        ".tox",
        "__snapshots__",
        "CMakeFiles",
    };
    static readonly string[] Generated =
    [
        ".g.cs",
        ".g.i.cs",
        ".designer.cs",
        ".generated.cs",
        ".min.js",
        ".min.css",
        ".d.ts",
        ".d.cts",
        ".d.mts",
        ".bundle.js",
        ".pb.go",
        ".gen.ts",
        ".g.dart",
        ".freezed.dart",
        "_pb2.py",
        "_pb2_grpc.py",
        ".generated.swift",
        ".pb.cc",
        ".pb.h",
        ".pb.swift",
        ".generated.h",
        ".gen.cpp",
        ".generated.ts",
        ".generated.js",
        ".generated.go",
        "_generated.go",
        ".gen.go",
        ".g.hpp",
        ".g.cpp",
        ".moc.cpp",
    ];
    static readonly HashSet<string> Styles = ["HTML", "CSS", "Sass", "Less", "Stylus", "CMake"];

    public static string IconFor(string language) => TechnologyCatalog.ByName.GetValueOrDefault(language)?.Icon ?? "code";

    static readonly Dictionary<string, string[]> GeneratedByExtension = Generated
        .GroupBy(s => Path.GetExtension(s))
        .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

    public static async Task<Technology> Scan(Repository repo, CancellationToken ct = default)
    {
        var files = new Collector(ct);
        var result = await repo.Run(["ls-files", "--cached", "--others", "--exclude-standard", "--deduplicate", "-z"], ct: ct, stdoutLine: files.Observe, nulDelimited: true)
            .ConfigureAwait(false);
        result.Require();
        return files.Finish(repo.Root);
    }

    public static Technology Analyze(IEnumerable<string> paths, string? root = null, CancellationToken ct = default)
    {
        var files = new Collector(ct);
        foreach (var path in paths)
            files.Observe(path);
        return files.Finish(root);
    }

    // Both in-memory lists and Git's NUL-delimited stream use the same scoring
    // rules. Only manifest candidates and a bounded syntax sample retain paths.
    sealed class Collector(CancellationToken ct)
    {
        readonly ProjectHints hints = new();
        readonly Dictionary<string, int> counts = [];
        readonly List<string> ambiguous = [];
        int headers,
            mFiles,
            vFiles;
        bool jsx,
            matlab,
            apple,
            vProject;

        void Add(string language, int n = 1) => counts[language] = counts.GetValueOrDefault(language) + n;

        public void Observe(ReadOnlySpan<char> path)
        {
            ct.ThrowIfCancellationRequested();
            var ignored = Ignored.GetAlternateLookup<ReadOnlySpan<char>>();
            int depth = 0,
                start = 0;
            foreach (var part in path.SplitAny("/\\"))
            {
                var segment = path[part];
                if (segment is ".." or "." or "" || ignored.Contains(segment))
                    return;
                depth++;
                start = part.Start.Value;
            }
            if (path.Contains("wwwroot/lib/", StringComparison.OrdinalIgnoreCase))
                return;
            var file = path[start..];
            var lower = file.Length <= 256 ? stackalloc char[file.Length] : new char[file.Length];
            var length = file.ToLowerInvariant(lower);
            ReadOnlySpan<char> name = length < 0 ? file.ToString().ToLowerInvariant() : lower[..length];
            var ext = Path.GetExtension(name);
            if (GeneratedByExtension.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(ext, out var suffixes))
                foreach (var suffix in suffixes)
                    if (name.EndsWith(suffix, StringComparison.Ordinal))
                        return;
            if (hints.Observe(path, file, name, ext, depth))
                return;
            switch (ext)
            {
                case ".h":
                    headers++;
                    return;
                case ".m":
                    mFiles++;
                    if (ambiguous.Count < 8)
                        ambiguous.Add(path.ToString());
                    return;
                case ".v":
                    vFiles++;
                    return;
                case ".mat":
                case ".mlx":
                    matlab = true;
                    break;
                case ".pbxproj":
                case ".mm":
                case ".swift":
                    apple = true;
                    break;
                case ".jsx":
                case ".tsx":
                    jsx = true;
                    break;
            }
            vProject |= name is "v.mod" || ext is ".vsh";
            if (name is "cmakelists.txt")
            {
                Add("CMake");
                return;
            }
            if (name is "jenkinsfile")
            {
                Add("Groovy");
                return;
            }
            if (file.EndsWith(".C", StringComparison.Ordinal))
            {
                Add("C++");
                return;
            }
            if (TechnologyCatalog.BySuffix.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(ext, out var language))
            {
                Add(language);
                hints.RecordSource(path[..start], language);
            }
        }

        public Technology Finish(string? root)
        {
            ct.ThrowIfCancellationRequested();
            hints.Read(root, ct);
            if (vFiles > 0)
                Add(vProject ? "V" : "Verilog", vFiles);
            if (mFiles > 0)
            {
                // Apple project files, MATLAB companion files, then a bounded syntax sample for ambiguous .m repositories.
                if (!apple && !matlab)
                {
                    foreach (var p in ambiguous)
                    {
                        ct.ThrowIfCancellationRequested();
                        var sample = ProjectHints.ReadPrefix(root, p, 2048);
                        if (sample.Contains("#import") || sample.Contains("@interface") || sample.Contains("@implementation"))
                            break;
                        if (sample.TrimStart().StartsWith('%') || sample.Contains("function ") || sample.Contains("classdef "))
                        {
                            matlab = true;
                            break;
                        }
                    }
                }
                Add(matlab && !apple ? "MATLAB" : "Objective-C", mFiles);
            }
            if (headers > 0)
            {
                var headerLanguage =
                    counts.ContainsKey("Objective-C++") ? "Objective-C++"
                    : counts.ContainsKey("Objective-C") ? "Objective-C"
                    : counts.ContainsKey("C++") || hints.IsProject("C++") ? "C++"
                    : "C";
                Add(headerLanguage, headers);
            }
            if (jsx)
                hints.Note("JSX / TSX");
            var scores = hints.Scores;
            foreach (var (lang, n) in counts)
                scores[lang] = scores.GetValueOrDefault(lang) + (Styles.Contains(lang) ? Math.Min(3, n) : 2 * n);

            // Frameworks reuse their implementation-language score. Only actual source files appear in the chart.
            hints.ApplyFrameworks(counts);
            var primary = scores
                .OrderByDescending(x => x.Value)
                .ThenByDescending(x => counts.GetValueOrDefault(x.Key))
                .ThenBy(x => x.Key, StringComparer.Ordinal)
                .FirstOrDefault()
                .Key;
            if (primary == null)
                return Technology.Empty;
            var languages = counts.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).ToDictionary();
            return new(IconFor(primary), hints.Kind(primary), languages, hints.Evidence);
        }
    }
}
