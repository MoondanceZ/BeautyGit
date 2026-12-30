using BeautyGit.Core;

internal static class TechnologyChecks
{
    public static void Run(DirectoryInfo temp, Action<bool, string> test)
    {
        var catalog = TechnologyCatalog.All;
        var covered = new HashSet<string>();
        var root = temp.CreateSubdirectory("technology").FullName;
        test(catalog.Select(t => t.Icon).Distinct().Count() == catalog.Count, "unique icon per catalog entry");
        test(catalog.SelectMany(t => t.Suffixes).Count() == TechnologyCatalog.BySuffix.Count, "no overlapping static suffix rules");
        foreach (var type in catalog.Where(t => t.Extensions != ""))
        {
            foreach (string ext in type.Suffixes)
            {
                var result = TechnologyDetector.Analyze(["source." + ext]);
                if (result.Icon != type.Icon || result.Languages.GetValueOrDefault(type.Name) != 1 || !result.Matches("." + ext) || !result.Matches(type.Name))
                    throw new Exception($"Bad extension mapping for .{ext}: {result.Icon}, expected {type.Icon}");
            }
            covered.Add(type.Icon);
            test(TechnologyDetector.IconFor(type.Name) == type.Icon, type.Name + " suffixes and search");
        }
        Technology Case(string expected, params string[] paths)
        {
            var result = TechnologyDetector.Analyze(paths, root);
            test(result.Icon == expected, $"{string.Join(", ", paths)} => {expected} (got {result.Icon})");
            covered.Add(result.Icon);
            return result;
        }
        void Put(string path, string text) => File.WriteAllText(Path.Combine(root, path), text);

        Case("cpp", "stdio.h", "src/widget.cpp");
        Case("cpp", "main.C");
        Case("c", "main.c", "app.h");
        Case("objectivec", "Test.xcodeproj/project.pbxproj", "App.m", "App.h");
        Put("test.m", "function out=calc(x)\n out=x+1;\nend");
        Case("matlab", "test.m");
        Case("vlang", "v.mod", "main.v");
        Case("verilog", "main.v", "uart.vh");
        Case("sln", "App.slnx");
        Case("svelte", "App.svelte", "vite.config.ts", "tsconfig.json");
        Case("vue", "App.vue", "vite.config.ts", "tsconfig.json");
        Case("kt", "build.gradle.kts", "settings.gradle.kts", "core.kt");
        Case("dart", "lib/main.dart", "pubspec.yaml");
        Case("unity", "ProjectSettings/ProjectVersion.txt", "Assets/Game.cs");
        Case("docker", "Dockerfile.dev");
        Case("cmake", "CMakeLists.txt");
        Case("godot", "project.godot");
        Case("repo", "public/app.min.js", "vendor/one.rs", ".next/foo.js", "src/types.d.ts", "site-packages/a.py", "obj/Debug/g.cs");
        Case("py", "a.py", "b.py", "nested/nuxt.config.ts");
        Case("ts", "app.ts", "model.ts", "main.ts", "examples/next.config.js", "examples/index.tsx");
        Case("vue", "src/components/Main.vue", "src/main.ts", "tsconfig.json");
        Case("cs", "app.sln", "src/App.csproj", "App.cs", "wwwroot/lib/xx/b.js", "Web/box.vue");
        Case("go", "go.mod", "cmd/main.go", "ui/src/other.ts", "ui/src/item.vue");
        Case("tauri", "src-tauri/tauri.conf.json", "src/main.rs", "index.ts");
        Case("ng", "angular.json", "main.ts");
        Case("nestjs", "nest-cli.json", "src/main.ts");
        Case("nextjs", "next.config.mjs", "pages/main.tsx");
        Case("nuxt", "nuxt.config.ts", "App.vue");
        foreach (
            var (dep, id) in new (string, string)[]
            {
                ("react", "react"),
                ("next", "nextjs"),
                ("vue", "vue"),
                ("nuxt", "nuxt"),
                ("svelte", "svelte"),
                ("@angular/core", "ng"),
                ("@nestjs/core", "nestjs"),
                ("electron", "electron"),
                ("react-native", "reactnative"),
                ("expo", "reactnative"),
                ("express", "nodejs"),
                ("astro", "astro"),
            }
        )
        {
            Put("package.json", "{\"dependencies\":{\"" + dep + "\":\"1.2\"}}");
            var found = Case(id, "package.json", "src/app.ts", "src/index.tsx");
            test(found.Languages.Count == 1 && found.Languages["TypeScript"] == 2 && found.Matches("ts"), "no double counting for " + dep);
        }
        Put("package.json", "{\"dependencies\":{\"vue\":\"3\",\"nuxt\":\"3\",\"typescript\":\"5\"}}");
        Case("nuxt", "package.json", "tsconfig.json", "app.vue", "index.ts");
        Put("package.json", "{\"dependencies\":{\"react\":\"1\",\"next\":\"2\"}}");
        var next = Case("nextjs", "package.json", "tsconfig.json", "src/a.tsx");
        test(!next.Matches("js") && next.Matches(".tsx"), "js does not match package.json alone");
        test(TechnologyDetector.Analyze(["demo.sln", "client.csproj"]).Matches(".NET"), "find .NET solution via alias");
        Put("package.json", "// incomplete file");
        Case("js", "package.json", "src/index.js");
        Put("pubspec.yaml", "dependencies:\n  flutter:\n    sdk: flutter\n");
        Case("flutter", "pubspec.yaml", "lib/main.dart", "android/app/src/main/AndroidManifest.xml");
        Put("pom.xml", "<groupId>org.springframework.boot</groupId>");
        Case("spring", "pom.xml", "App.java", "Other.java");
        Put("build.gradle.kts", "plugins { id(\"com.android.application\") }");
        Case("android", "build.gradle.kts", "MainActivity.kt");
        Put("App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\"/>");
        Case("dotnetcore", "App.csproj", "src/App.cs");
        Case("cs", "App.sln", "App.csproj", "src/App.cs");
        Put("App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.BlazorWebAssembly\"/>");
        Case("blazor", "App.csproj", "App.razor");
        Put("requirements.txt", "# dependencies\ndjango==6.0\n");
        Case("django", "requirements.txt", "service.py");
        Put("requirements.txt", "Flask>=3.0");
        Case("flask", "requirements.txt", "app.py");
        Put("pyproject.toml", "[project]\ndependencies = [\"fastapi>=0.100\"]");
        Case("fastapi", "pyproject.toml", "app.py");
        Put("composer.json", "{\"require\":{\"laravel/framework\":\"*\"}}");
        Case("laravel", "composer.json", "index.php");
        Put("Gemfile", "gem 'rails'\n");
        Case("rails", "Gemfile", "index.rb");
        var missing = catalog.Where(t => !covered.Contains(t.Icon)).Select(t => t.Name).ToArray();
        test(missing.Length == 0, "primary detection for every catalog entry " + string.Join(", ", missing));
        test(TechnologyDetector.Analyze(["README.md"]).Icon == "repo", "README alone stays generic");
    }
}
