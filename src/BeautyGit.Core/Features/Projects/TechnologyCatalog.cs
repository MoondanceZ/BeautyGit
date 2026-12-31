using System.Collections.Frozen;

namespace BeautyGit.Core;

/// <summary>Only entries with source extensions contribute to the language breakdown.</summary>
public sealed record TechnologyType(string Name, string Icon, string Color, string Extensions = "", string Aliases = "")
{
    public IEnumerable<string> Suffixes => Extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>Shared definitions for detection, search aliases, the project tree and detail colors.</summary>
public static class TechnologyCatalog
{
    public static IReadOnlyList<TechnologyType> All { get; } =
        Array.AsReadOnly<TechnologyType>([
            // Desktop, mobile and systems
            new("C#", "cs", "#804BC4", "cs csx razor cshtml", "csharp csproj"),
            new("C", "c", "#487CB9", "c"),
            new("C++", "cpp", "#23629D", "cpp cc cxx c++ hpp hh hxx h++ ipp inl ixx tpp cppm", "cplusplus vcxproj"),
            new("F#", "fs", "#378BC0", "fs fsi fsx fsscript", "fsharp fsproj"),
            new("VB.NET", "vb", "#7355B9", "vb vbhtml", "visualbasic vbnet vbproj"),
            new("Java", "java", "#ED7743", "java jav jsp jspx"),
            new("Kotlin", "kt", "#9952DC", "kt kts"),
            new("Scala", "scala", "#DC3439", "scala sc"),
            new("Groovy", "groovy", "#4985A3", "groovy gvy gy gsh"),
            new("Swift", "swift", "#F37040", "swift"),
            new("Objective-C", "objectivec", "#3171B2", "m", "objc"),
            new("Objective-C++", "objcpp", "#33597C", "mm"),
            new("Go", "go", "#00A4C0", "go", "golang"),
            new("Rust", "rs", "#AC543A", "rs"),
            new("Dart", "dart", "#1489C8", "dart"),
            new("Zig", "zig", "#E89926", "zig zon"),
            new("Nim", "nim", "#D8AA30", "nim nims"),
            new("D", "dlang", "#B44344", "d di"),
            new("Odin", "odin", "#4587AE", "odin"),
            new("V", "vlang", "#52769B", "vsh vv"),
            new("Pascal", "delphi", "#D84845", "pas dpr lpr pp", "objectpascal"),
            new("Assembly", "asm", "#66758B", "asm s nasm masm", "汇编"),
            new("Arduino", "arduino", "#00979D", "ino"),
            new("QML", "qt", "#65B638", "qml qmltypes", "qtquick"),
            new("Vala", "vala", "#7964A8", "vala vapi"),
            // Web and server-side sources
            new("TypeScript", "ts", "#3178C6", "ts tsx mts cts"),
            new("JavaScript", "js", "#E8BF3D", "js jsx mjs cjs es6"),
            new("Vue", "vue", "#2EB284", "vue", "vuejs vue3"),
            new("Svelte", "svelte", "#E84B13", "svelte"),
            new("Astro", "astro", "#864CD5", "astro"),
            new("HTML", "html", "#E16132", "html htm xhtml shtml"),
            new("CSS", "css", "#427ACE", "css pcss"),
            new("Sass", "sass", "#C86499", "sass scss"),
            new("Less", "less", "#315681", "less"),
            new("Stylus", "stylus", "#719038", "styl"),
            new("PHP", "php", "#747AB2", "php php3 php4 php5 php7 php8 phtml phps"),
            new("Ruby", "rb", "#C73940", "rb rbw rake gemspec erb ru"),
            new("CoffeeScript", "coffeescript", "#334B63", "coffee litcoffee"),
            new("GraphQL", "graphql", "#DD3999", "graphql graphqls gql"),
            new("SQL", "sql", "#3B88B9", "sql ddl dml plsql psql"),
            new("Prisma", "prisma", "#344C65", "prisma"),
            new("Solidity", "solidity", "#535866", "sol"),
            new("WebAssembly", "wasm", "#6655E7", "wat wast"),
            new("ArkTS", "arkts", "#2965D6", "ets", "harmonyos 鸿蒙"),
            new("微信小程序", "wx", "#11AE6A", "wxml wxss wxs", "wechat miniprogram 小程序"),
            // Data, scientific computing, scripting and automation
            new("Python", "py", "#397DAE", "py pyw pyx pxd pxi pyi"),
            new("Jupyter", "jupyter", "#E87930", "ipynb", "notebook"),
            new("R", "r", "#3468B3", "r rmd rnw"),
            new("Julia", "julia", "#905CBB", "jl"),
            new("MATLAB", "matlab", "#D56B27", "mlx matlab"),
            new("Fortran", "fortran", "#7D4BA5", "f for ftn f77 f90 f95 f03 f08 f18"),
            new("COBOL", "cobol", "#165A9C", "cob cbl cpy"),
            new("CUDA", "cuda", "#73A532", "cu cuh"),
            new("OpenCL", "opencl", "#C83E35", "cl opencl"),
            new("Lua", "lua", "#273896", "lua"),
            new("Luau", "luau", "#2973C4", "luau"),
            new("Perl", "perl", "#405879", "pl pm perl"),
            new("Shell", "sh", "#476655", "sh bash bashrc bash_profile zsh zshrc ksh fish", "shellscript"),
            new("PowerShell", "ps", "#3176BA", "ps1 psd1 psm1", "pwsh"),
            new("Batch", "batch", "#516077", "bat cmd"),
            new("Vim Script", "vim", "#249A49", "vim vimrc", "vimscript"),
            new("AWK", "awk", "#576D82", "awk gawk mawk"),
            new("LaTeX", "latex", "#177871", "tex ltx sty"),
            // Functional programming, games, hardware and infrastructure
            new("Haskell", "haskell", "#7159A1", "hs lhs hsc"),
            new("Elixir", "elixir", "#6A4C85", "ex exs eex heex leex"),
            new("Erlang", "erlang", "#A6083A", "erl hrl escript"),
            new("Clojure", "clojure", "#60983D", "clj cljc cljs cljx"),
            new("OCaml", "ocaml", "#E88225", "ml mli mll mly"),
            new("Elm", "elm", "#43A1BC", "elm"),
            new("PureScript", "purescript", "#475566", "purs"),
            new("Racket", "racket", "#C8494E", "rkt rktl"),
            new("Gleam", "gleam", "#DA7AAF", "gleam"),
            new("Crystal", "crystal", "#42516A", "cr"),
            new("GDScript", "godot", "#4989B4", "gd gdshader", "godot"),
            new("Haxe", "haxe", "#EE8A20", "hx hxml"),
            new("UnrealScript", "unrealengine", "#333943", "uc"),
            new("GLSL", "glsl", "#4383A9", "glsl vert frag comp geom tesc tese"),
            new("HLSL", "hlsl", "#6461AC", "hlsl hlsli fx fxh"),
            new("Verilog", "verilog", "#298E84", "v vh"),
            new("SystemVerilog", "systemverilog", "#345C9C", "sv svh"),
            new("Terraform", "terraform", "#7851CD", "tf tfvars hcl"),
            new("Nix", "nixos", "#5481C1", "nix"),
            new("CMake", "cmake", "#357ABB", "cmake"),
            // Framework and project badges are metadata, never extra source files.
            new(".NET", "sln", "#7646B7", Aliases: "dotnet"),
            new("React", "react", "#159DBA", Aliases: "reactjs"),
            new("Angular", "ng", "#CD2851"),
            new("Next.js", "nextjs", "#343942", Aliases: "next"),
            new("Nuxt", "nuxt", "#00A979", Aliases: "nuxtjs"),
            new("Node.js", "nodejs", "#529642", Aliases: "node"),
            new("NestJS", "nestjs", "#DB254D", Aliases: "nest"),
            new("Electron", "electron", "#3B879D"),
            new("Tauri", "tauri", "#36B8C4"),
            new("React Native", "reactnative", "#199CBC", Aliases: "rn expo"),
            new("Flutter", "flutter", "#319EDB"),
            new("Spring Boot", "spring", "#659E3B", Aliases: "springboot"),
            new("Django", "django", "#157450"),
            new("FastAPI", "fastapi", "#069688"),
            new("Flask", "flask", "#36414F"),
            new("Laravel", "laravel", "#EB4538"),
            new("Ruby on Rails", "rails", "#BE2834"),
            new("Unity", "unity", "#394352"),
            new("Docker", "docker", "#288ED0", Aliases: "dockerfile containerfile"),
            new("Android", "android", "#43AE69"),
            new("Blazor", "blazor", "#7038BD"),
            new("ASP.NET Core", "dotnetcore", "#5A36AF", Aliases: "aspnet"),
        ]);

    public static readonly FrozenDictionary<string, TechnologyType> ByName = All.ToFrozenDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

    public static readonly FrozenDictionary<string, string> BySuffix = All.SelectMany(t => t.Suffixes.Select(s => new KeyValuePair<string, string>("." + s, t.Name)))
        .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    static readonly FrozenDictionary<string, string> SearchKeys = All.SelectMany(t =>
            t.Suffixes.Concat(t.Aliases.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Append(t.Icon).Select(s => new KeyValuePair<string, string>(s, t.Name))
        )
        .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static string? Lookup(string key) => SearchKeys.GetValueOrDefault(key.TrimStart('.'));
}
