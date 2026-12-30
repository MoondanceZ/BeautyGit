using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BeautyGit.Core;

/// <summary>Project markers are separate from source counts. No package restore or dependency resolution.</summary>
internal sealed class ProjectHints
{
    readonly List<(int Depth, string Path, string File)> manifests = [];
    readonly HashSet<string> evidence = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string Name, string Directory), int> frameworks = [];
    readonly Dictionary<(string Folder, string Language), int> sourceCounts = [];
    readonly HashSet<string> projects = [];
    public Dictionary<string, int> Scores { get; } = [];
    public string[] Evidence => evidence.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();

    public bool IsProject(string name) => projects.Contains(name);

    int solutionDepth = int.MaxValue;
    string solution = "";

    public void Note(ReadOnlySpan<char> source)
    {
        if (evidence.Count < 24)
            evidence.Add(source.ToString());
    }

    void Hint(string kind, int score, ReadOnlySpan<char> source)
    {
        Scores[kind] = Math.Max(score, Scores.GetValueOrDefault(kind));
        Note(source);
    }

    static string Folder(ReadOnlySpan<char> path) => path[..(path.LastIndexOfAny('/', '\\') + 1)].ToString().Replace('\\', '/');

    static string Parent(string dir) => dir == "" ? "" : Folder(dir.AsSpan(0, dir.Length - 1));

    string lastDirectory = "";

    public void RecordSource(ReadOnlySpan<char> directory, string language)
    {
        // Adjacent ls-files records commonly share the same directory.
        if (!directory.SequenceEqual(lastDirectory))
            lastDirectory = directory.ToString().Replace('\\', '/');
        string dir = lastDirectory;
        var key = (dir, language);
        sourceCounts[key] = sourceCounts.GetValueOrDefault(key) + 1;
        if (sourceCounts[key] == 1 && language is "Vue" or "Svelte" or "Astro")
        {
            while (dir != "" && dir[Parent(dir).Length..] is "src/" or "app/" or "components/" or "views/" or "pages/")
                dir = Parent(dir);
            AddFramework(language, 4, "*." + language.ToLowerInvariant(), dir);
        }
    }

    void AddFramework(string name, int weight, ReadOnlySpan<char> source, ReadOnlySpan<char> path)
    {
        var key = (name, Folder(path));
        frameworks[key] = Math.Max(weight, frameworks.GetValueOrDefault(key));
        Note(source);
    }

    // Return true only when the marker is metadata rather than a source file.
    public bool Observe(ReadOnlySpan<char> path, ReadOnlySpan<char> file, ReadOnlySpan<char> name, ReadOnlySpan<char> ext, int depth)
    {
        int w = Weight(depth);
        if (ext is ".sln" or ".slnx")
        {
            if (depth < solutionDepth || depth == solutionDepth && ext is ".slnx")
            {
                solutionDepth = depth;
                solution = ext.ToString();
            }
            Note(file);
            return true;
        }
        if (
            ext is ".csproj"
            || name
                is "package.json"
                    or "pubspec.yaml"
                    or "pyproject.toml"
                    or "requirements.txt"
                    or "build.gradle.kts"
                    or "build.gradle"
                    or "pom.xml"
                    or "composer.json"
                    or "gemfile"
        )
            manifests.Add((depth, path.ToString(), name.ToString()));
        var project = ext switch
        {
            ".csproj" => "C#",
            ".vbproj" => "VB.NET",
            ".fsproj" => "F#",
            ".vcxproj" => "C++",
            ".sqlproj" => "SQL",
            ".gemspec" => "Ruby",
            ".nimble" => "Nim",
            ".cabal" => "Haskell",
            ".dproj" => "Pascal",
            ".uproject" => "C++",
            _ => "",
        };
        if (project != "")
        {
            projects.Add(project);
            Hint(project, w, file);
            return ext is not ".gemspec";
        }
        if (name.StartsWith("dockerfile.", StringComparison.Ordinal) || ext is ".dockerfile" || name is "dockerfile" or "containerfile")
        {
            Hint("Docker", 1, file);
            return true;
        }
        if (name.StartsWith("next.config.", StringComparison.Ordinal))
        {
            AddFramework("Next.js", w, file, path);
            return true;
        }
        if (name.StartsWith("nuxt.config.", StringComparison.Ordinal))
        {
            AddFramework("Nuxt", w, file, path);
            return true;
        }
        if (name.StartsWith("astro.config.", StringComparison.Ordinal))
        {
            AddFramework("Astro", w, file, path);
            return true;
        }
        if (name.StartsWith("svelte.config.", StringComparison.Ordinal))
        {
            AddFramework("Svelte", w, file, path);
            return true;
        }
        if (name.StartsWith("vue.config.", StringComparison.Ordinal))
        {
            AddFramework("Vue", w, file, path);
            return true;
        }
        if (name is "projectversion.txt" && path.ToString().Replace('\\', '/').EndsWith("ProjectSettings/ProjectVersion.txt", StringComparison.OrdinalIgnoreCase))
        {
            AddFramework("Unity", Weight(depth - 1), "ProjectSettings/ProjectVersion.txt", Parent(Folder(path)));
            return true;
        }
        switch (name)
        {
            case "package.json":
                return true;
            case "tsconfig.json":
                Hint("TypeScript", Math.Min(4, w), file);
                return true;
            case "angular.json":
                AddFramework("Angular", w, file, path);
                return true;
            case "nest-cli.json":
                AddFramework("NestJS", w, file, path);
                return true;
            case "tauri.conf.json":
                // src-tauri is the native half of the app; the web sources live in its parent.
                if (Folder(path).EndsWith("src-tauri/", StringComparison.OrdinalIgnoreCase))
                    AddFramework("Tauri", Weight(depth - 1), file, Parent(Folder(path)));
                else
                    AddFramework("Tauri", w, file, path);
                return true;
            case "androidmanifest.xml":
                AddFramework("Android", 2, file, path);
                return true;
            case "pom.xml":
            case "build.gradle":
            case "build.gradle.kts":
                Hint("Java", 1, file);
                return true;
            case "settings.gradle":
            case "settings.gradle.kts":
                return true;
            case "build.sbt":
                Hint("Scala", w, file);
                return true;
            case "cargo.toml":
                Hint("Rust", w, file);
                return true;
            case "go.mod":
            case "go.work":
                Hint("Go", w, file);
                return true;
            case "pyproject.toml":
            case "requirements.txt":
            case "setup.py":
            case "pipfile":
                Hint("Python", w / 2, file);
                return true;
            case "composer.json":
                Hint("PHP", w, file);
                return true;
            case "artisan":
                AddFramework("Laravel", w, file, path);
                return true;
            case "pubspec.yaml":
                Hint("Dart", w, file);
                return true;
            case "gemfile":
                Hint("Ruby", w, file);
                return true;
            case "package.swift":
                Hint("Swift", w, file);
                return true;
            case "project.godot":
                Hint("GDScript", w, file);
                return true;
            case "mix.exs":
                Hint("Elixir", w, file);
                return true;
            case "rebar.config":
                Hint("Erlang", w, file);
                return true;
            case "dune-project":
                Hint("OCaml", w, file);
                return true;
            case "project.clj":
            case "deps.edn":
                Hint("Clojure", w, file);
                return true;
            case "elm.json":
                Hint("Elm", w, file);
                return true;
            case "shard.yml":
                Hint("Crystal", w, file);
                return true;
            case "gleam.toml":
                Hint("Gleam", w, file);
                return true;
            case "v.mod":
                Hint("V", w, file);
                return false;
            case "dub.json":
            case "dub.sdl":
                Hint("D", w, file);
                return true;
            case "project.toml":
                if (file is "Project.toml")
                    Hint("Julia", 1, file);
                return true;
        }
        return false;
    }

    static int Weight(int depth) =>
        depth == 1 ? 12
        : depth == 2 ? 6
        : 3;

    public void Read(string? root, CancellationToken token)
    {
        // Root and shallow manifests win; cap both count and bytes for monorepos.
        foreach (var (depth, path, file) in manifests.OrderBy(m => m.Depth).ThenBy(m => m.Path, StringComparer.Ordinal).Take(32))
        {
            void Framework(string kind, int weight, string source) => AddFramework(kind, weight, source, path);
            token.ThrowIfCancellationRequested();
            var text = ReadPrefix(root, path, file == "package.json" ? 512 * 1024 : 64 * 1024);
            int w = Weight(depth);
            switch (file)
            {
                case "package.json":
                    Package(text, w, path);
                    break;
                case "build.gradle":
                case "build.gradle.kts":
                case "pom.xml":
                    if (text.Contains("org.springframework.boot"))
                        Framework("Spring Boot", w, file + " · spring-boot");
                    if (text.Contains("com.android.application"))
                        Framework("Android", w, file + " · Android");
                    break;
                case "pubspec.yaml":
                    if (Regex.IsMatch(text, @"(?m)^[ \t]*sdk:[ \t]*['""]?flutter\b"))
                        Framework("Flutter", w, file + " · flutter");
                    break;
                case "pyproject.toml":
                case "requirements.txt":
                    foreach (var module in new[] { "Django", "FastAPI", "Flask" })
                        if (Regex.IsMatch(text, @"(?im)^[ \t]*['""]?" + module + @"\b|['""]" + module + @"\b", RegexOptions.CultureInvariant))
                            Framework(module, w, file + " · " + module);
                    break;
                case "composer.json":
                    if (text.Contains("\"laravel/framework\""))
                        Framework("Laravel", w, file + " · laravel/framework");
                    break;
                case "gemfile":
                    if (Regex.IsMatch(text, @"(?m)^[ \t]*gem[ \t]+['""]rails['""]"))
                        Framework("Ruby on Rails", w, "Gemfile · rails");
                    break;
                default:
                    if (text.Contains("Microsoft.NET.Sdk.BlazorWebAssembly") || text.Contains("Microsoft.AspNetCore.Components.WebAssembly"))
                        Framework("Blazor", w, ".csproj · Blazor");
                    else if (text.Contains("Microsoft.NET.Sdk.Web"))
                        Framework("ASP.NET Core", w, ".csproj · Microsoft.NET.Sdk.Web");
                    break;
            }
        }
    }

    void Package(string text, int w, string path)
    {
        if (text.Length == 0)
            return;
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var json = doc.RootElement;
            if (json.ValueKind != JsonValueKind.Object)
                return;
            HashSet<string> deps = new(StringComparer.OrdinalIgnoreCase);
            foreach (string field in new[] { "dependencies", "devDependencies", "peerDependencies", "optionalDependencies" })
                if (json.TryGetProperty(field, out var map) && map.ValueKind == JsonValueKind.Object)
                    foreach (var pair in map.EnumerateObject())
                        deps.Add(pair.Name);
            if (deps.Contains("typescript"))
                Hint("TypeScript", 3, "package.json · typescript");
            (string Dependency, string Kind)[] options =
            [
                ("@tauri-apps/api", "Tauri"),
                ("electron", "Electron"),
                ("react-native", "React Native"),
                ("expo", "React Native"),
                ("next", "Next.js"),
                ("nuxt", "Nuxt"),
                ("astro", "Astro"),
                ("@sveltejs/kit", "Svelte"),
                ("@nestjs/core", "NestJS"),
                ("vue", "Vue"),
                ("@vue/runtime-core", "Vue"),
                ("@vue/cli-service", "Vue"),
                ("react", "React"),
                ("@angular/core", "Angular"),
                ("svelte", "Svelte"),
            ];
            foreach (var (dep, kind) in options)
            {
                if (!deps.Contains(dep))
                    continue;
                AddFramework(kind, w, "package.json · " + dep, path);
                return;
            }
            if (
                deps.Overlaps(["express", "koa", "fastify"])
                || json.TryGetProperty("engines", out var engines) && engines.ValueKind == JsonValueKind.Object && engines.TryGetProperty("node", out _)
            )
                AddFramework("Node.js", w / 2, "package.json · Node.js", path);
            else
                Hint("Node.js", 1, "package.json");
        }
        catch (JsonException)
        { /* Invalid or oversized manifests still allow source-only detection. */
        }
    }

    public void ApplyFrameworks(Dictionary<string, int> counts)
    {
        // Roll up only to directories with a framework marker, so a nested demo cannot
        // claim the source files of the main app or its siblings.
        var scoped = frameworks.Keys.Select(k => k.Directory).Where(s => s.Length != 0).Distinct().ToDictionary(key => key, _ => new Dictionary<string, int>());
        if (scoped.Count > 0)
        {
            foreach (var ((directory, lang), n) in sourceCounts)
            {
                for (var dir = directory; dir.Length > 0; dir = Parent(dir))
                    if (scoped.TryGetValue(dir, out var local))
                        local[lang] = local.GetValueOrDefault(lang) + n;
            }
        }
        int totalFiles = counts.Values.Sum();
        foreach (var ((kind, scope), w) in frameworks)
        {
            var filesHere = scope.Length == 0 ? counts : scoped[scope];
            int Local(string lang) => filesHere.GetValueOrDefault(lang);
            int localWeb = Local("JavaScript") + Local("TypeScript");
            if (w == 4 && kind is "Vue" or "Svelte" or "Astro" && (Local(kind) * 5 < localWeb || localWeb == 0 && !Scores.ContainsKey("TypeScript")))
                continue;
            int files = kind switch
            {
                "Flutter" => Local("Dart"),
                "Android" or "Spring Boot" => Local("Java") + Local("Kotlin") + Local("Groovy"),
                "Django" or "FastAPI" or "Flask" => Local("Python"),
                "Laravel" => Local("PHP"),
                "Ruby on Rails" => Local("Ruby"),
                "Unity" or "Blazor" or "ASP.NET Core" => Local("C#"),
                "Tauri" => Local("Rust") + localWeb,
                "Nuxt" => Local("Vue") + localWeb,
                _ => localWeb + Local(kind),
            };
            int strength = w + 2 * files;
            if (kind is "Flutter" or "Laravel" or "Ruby on Rails" or "Blazor" or "ASP.NET Core" or "Nuxt" or "Next.js")
                strength += 3;
            if (kind == "Android" && w == 2 && files > 0)
                strength = 1;
            // A framework used by a small nested demo shouldn't outweigh the root codebase.
            if (scope.Length > 0 && files * 2 < totalFiles)
                strength = Math.Min(strength, 2 * files + 1);
            Scores[kind] = Math.Max(strength, Scores.GetValueOrDefault(kind));
        }
        if (solution == "")
            return;
        string[] dotnet = ["C#", "F#", "VB.NET", "C++"];
        foreach (var lang in dotnet.Where(Scores.ContainsKey))
            Scores[lang] += solutionDepth == 1 ? 12 : 2;
        if (!dotnet.Any(Scores.ContainsKey))
            Scores[".NET"] = solutionDepth == 1 ? 6 : 1;
    }

    public string Kind(string primary)
    {
        if (solution != "" && primary is "C#" or "F#" or "VB.NET" or "C++" or ".NET")
            return (primary == ".NET" ? "Visual Studio" : primary) + " 解决方案 · " + solution[1..].ToUpperInvariant();
        return primary == "C#" && IsProject("C#") ? "C# 项目" : primary;
    }

    internal static string ReadPrefix(string? root, string relative, int limit)
    {
        if (root == null || Path.IsPathRooted(relative) || relative.Contains(':'))
            return "";
        try
        {
            var path = root;
            foreach (var part in relative.Split(['/', '\\']))
            {
                if (part is "" or "." or "..")
                    return "";
                path = Path.Combine(path, part);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    return "";
            }
            using var input = File.OpenRead(path);
            int size = (int)Math.Min(input.Length, limit);
            byte[] bytes = new byte[size];
            input.ReadExactly(bytes);
            if (bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble))
                return Encoding.UTF8.GetString(bytes, Encoding.UTF8.Preamble.Length, size - Encoding.UTF8.Preamble.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return "";
        }
    }
}
