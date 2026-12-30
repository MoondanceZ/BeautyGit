using System.Collections.Frozen;

namespace BeautyGit.Core;

public enum SourceKind
{
    Comment,
    Literal,
    Keyword,
    Number,
    Name,
    Tag,
    Property,
}

public readonly record struct SourceToken(int Start, int End, SourceKind Kind);

/// <summary>One forward pass over successive lines of a file or one side of a diff hunk.</summary>
public sealed class SourceHighlighter
{
    static FrozenSet<string> Words(string words, bool ignoreCase = false) =>
        words.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    const string Control = "if else return while for in do break continue switch case default try catch finally throw ";
    const string Types = "class abstract static extends implements interface protected private public new this super enum void ";
    static readonly FrozenSet<string> Common = Words(
        Control
            + Types
            + "using import export from namespace sealed record async await const let var foreach of int string bool true false null "
            + "function def as type readonly override yield base byte char decimal double dynamic event explicit extern float get implicit "
            + "init internal is lock long object operator out params partial ref required set short struct typeof uint ulong unchecked "
            + "unsafe ushort virtual volatile when where with sizeof nameof boolean number undefined instanceof constructor delete "
            + "package final throws native synchronized transient strictfp assert auto constexpr inline template typedef typename "
            + "union signed unsigned friend nullptr static_cast func fun val suspend lateinit companion guard protocol extension "
            + "mutating nil self defer go range chan select fn mut pub impl crate use mod match move trait dyn loop alias and or "
            + "not None True False elif except raise lambda pass global nonlocal del end then local require include echo print "
            + "unless module rescue begin until elsif defined fi done esac exit query mutation fragment schema scalar model"
    );
    static readonly FrozenSet<string> Script = Words(
        Control
            + Types
            + "import export from as async await const let var of function yield true false null undefined readonly type typeof "
            + "boolean number string any never unknown declare keyof infer satisfies instanceof constructor delete debugger "
            + "get set is namespace module override"
    );
    static readonly FrozenSet<string> Python = Words(
        "False None True and as assert async await break class continue def del elif else except finally for from global if "
            + "import in is lambda nonlocal not or pass raise return try while with yield match case"
    );
    static readonly FrozenSet<string> Shell = Words(
        "if then else elif fi case esac for while in do done until function select time export local return break continue "
            + "echo printf source set unset declare readonly shift exit true false"
    );
    static readonly FrozenSet<string> PowerShell = Words(
        "param function filter begin process end return if elseif else for foreach in while do until break continue switch "
            + "try catch finally throw class enum using default $true $false $null",
        true
    );
    static readonly FrozenSet<string> Values = Words("true false null yes no on off", true);
    static readonly FrozenSet<string> Sql = Words(
        "select distinct all as from where and or not group by order asc desc having inner outer left right full cross join on "
            + "with recursive over partition limit offset top union except intersect into insert values update set delete merge create replace "
            + "drop alter truncate table database view index primary key foreign references unique default constraint if exists null true false "
            + "is like in between case when then else end begin commit rollback transaction declare returns function procedure returning "
            + "varchar int integer bigint decimal datetime text date boolean count sum max min avg cast coalesce",
        true
    );
    static readonly FrozenSet<string> Docker = Words(
        "from as run cmd label maintainer expose env add copy entrypoint volume user workdir arg onbuild stopsignal healthcheck shell",
        true
    );

    readonly string language;
    readonly bool markup;
    string mode;
    string? blockEnd,
        afterTag;
    SourceKind blockKind;
    bool inTag,
        interpolation;
    string? fence;
    SourceHighlighter? fencedCode;

    public SourceHighlighter Copy()
    {
        var copy = (SourceHighlighter)MemberwiseClone();
        copy.fencedCode = fencedCode?.Copy();
        return copy;
    }

    public SourceHighlighter(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        language = mode = Path.GetExtension(name) switch
        {
            ".wxs" or ".uts" => "JavaScript",
            ".h" => "C++",
            ".vue" or ".nvue" or ".uvue" or ".svelte" or ".astro" => "Component",
            ".jsx" or ".tsx" or ".mjsx" or ".cjsx" or ".razor" or ".cshtml" or ".jsp" => "JSX",
            ".wxml" or ".axml" or ".html" or ".htm" or ".xhtml" or ".shtml" => "HTML",
            ".xml" or ".xaml" or ".svg" or ".csproj" or ".fsproj" or ".vbproj" or ".vcxproj" or ".props" or ".targets" or ".slnx" or ".resx" or ".config" or ".plist" or ".axaml" =>
                "XML",
            ".wxss" or ".acss" or ".scss" or ".sass" or ".less" or ".css" or ".pcss" or ".styl" => "CSS",
            ".json" or ".json5" or ".jsonc" or ".ipynb" or ".geojson" => "JSON",
            ".yml" or ".yaml" or ".toml" or ".ini" or ".properties" or ".editorconfig" or ".cfg" => "Config",
            ".md" or ".mdx" or ".markdown" => "Markdown",
            _ when name == "cmakelists.txt" => "CMake",
            ".txt" or ".log" or ".csv" or ".tsv" => "Text",
            _ when name.StartsWith(".env", StringComparison.Ordinal) || name is ".gitconfig" or ".gitignore" => "Config",
            _ when name is "dockerfile" or "containerfile" || name.StartsWith("dockerfile.", StringComparison.Ordinal) => "Docker",
            _ when name == "makefile" => "Shell",
            var ext => TechnologyCatalog.BySuffix.GetValueOrDefault(ext, "Code"),
        };
        markup = language is "Component" or "HTML" or "XML" or "JSX";
    }

    FrozenSet<string> Keywords =>
        mode switch
        {
            "JavaScript" or "TypeScript" or "ArkTS" or "Component" or "JSX" => Script,
            "Python" => Python,
            "Shell" => Shell,
            "PowerShell" => PowerShell,
            "SQL" => Sql,
            "Docker" => Docker,
            "Config" or "JSON" or "CSS" => Values,
            _ => Common,
        };

    // A comparison or generic in a Vue script must not consume subsequent lines as tag attributes.
    bool StartsTag(ReadOnlySpan<char> text, int i, char next)
    {
        if (next == '/')
            return true;
        if (interpolation || mode is "TypeScript" or "CSS")
            return false;
        if (!char.IsLetter(next) && next is not ('!' or '?'))
            return false;
        return i == 0 || !char.IsLetterOrDigit(text[i - 1]) || mode is "HTML" or "XML" or "Template";
    }

    bool HashComments =>
        mode
            is "Python"
                or "Shell"
                or "PowerShell"
                or "Ruby"
                or "Perl"
                or "R"
                or "Julia"
                or "Config"
                or "Docker"
                or "GraphQL"
                or "Terraform"
                or "Elixir"
                or "GDScript"
                or "CMake"
                or "Nim"
                or "PHP";
    bool SlashComments => mode is "PHP" or "Terraform" || !HashComments && mode is not ("SQL" or "Lua" or "Markdown");

    bool LineComment(char c, char next) =>
        c switch
        {
            '/' => next == '/' && SlashComments,
            '#' => HashComments || mode == "Code" && char.IsWhiteSpace(next),
            '-' => next == '-' && mode is "SQL" or "Lua" or "Luau" or "Haskell" or "Elm",
            ';' => mode == "Config",
            '\'' => mode == "VB.NET",
            _ => false,
        };

    public List<SourceToken> Highlight(string text)
    {
        List<SourceToken> tokens = [];
        Scan(text, tokens);
        return tokens;
    }

    // Jumping to a distant viewport only needs the lexical state before the
    // first visible line. The same scanner handles block ends and embedded code.
    public void Advance(ReadOnlySpan<char> text) => Scan(text, null);

    void Scan(ReadOnlySpan<char> text, List<SourceToken>? tokens)
    {
        if (text.Length is 0 or > 1600 || language == "Text")
            return;
        if (language == "Markdown")
        {
            var trimmed = text.TrimStart();
            if (fence != null && trimmed.StartsWith(fence, StringComparison.Ordinal))
            {
                fence = null;
                fencedCode = null;
                tokens?.Add(new(0, text.Length, SourceKind.Comment));
                return;
            }
            if (fencedCode != null)
            {
                fencedCode.Scan(text, tokens);
                return;
            }
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                fence = trimmed[..3].ToString();
                var lang = trimmed[3..].Trim().ToString().Split(' ')[0].ToLowerInvariant();
                var ext = lang switch
                {
                    "python" => "py",
                    "typescript" => "ts",
                    "javascript" => "js",
                    "csharp" => "cs",
                    "shell" => "sh",
                    "powershell" => "ps1",
                    "rust" => "rs",
                    "ruby" => "rb",
                    _ => lang,
                };
                fencedCode = new("file." + ext);
                if (fencedCode.language == "Markdown")
                    fencedCode = new("file.txt");
                tokens?.Add(new(0, text.Length, SourceKind.Comment));
                return;
            }
            if (!trimmed.IsEmpty && trimmed[0] == '#')
            {
                tokens?.Add(new(0, text.Length, SourceKind.Keyword));
                return;
            }
        }
        // Outside markup, only these delimiters can change the next line's state.
        if (
            tokens == null
            && !markup
            && blockEnd == null
            && text.IndexOf("/*") < 0
            && (mode != "PowerShell" || text.IndexOf("<#") < 0)
            && (mode is not ("Python" or "C#" or "Java" or "Kotlin") || text.IndexOf("\"\"\"") < 0 && text.IndexOf("'''") < 0)
        )
            return;

        int i = 0;
        bool declaration = false,
            bindings = false;
        void Emit(int end, SourceKind kind)
        {
            tokens?.Add(new(i, end, kind));
            i = end;
        }
        void Block(ReadOnlySpan<char> source, string end, SourceKind kind, int skip)
        {
            int close = source[(i + skip)..].IndexOf(end, StringComparison.Ordinal);
            blockEnd = close < 0 ? end : null;
            blockKind = kind;
            Emit(close < 0 ? source.Length : i + skip + close + end.Length, kind);
        }
        while (i < text.Length)
        {
            if (blockEnd != null)
            {
                Block(text, blockEnd, blockKind, 0);
                continue;
            }
            char c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            char next = i + 1 < text.Length ? text[i + 1] : '\0';
            var rest = text[i..];
            if (markup && c == '<' && rest.StartsWith("<!--"))
            {
                Block(text, "-->", SourceKind.Comment, 4);
                continue;
            }
            if (markup && !inTag && c == '<' && StartsTag(text, i, next))
            {
                int end = i + (next is '/' or '!' or '?' ? 2 : 1);
                while (end < text.Length && NameChar(text[end]))
                    end++;
                var tag = text[(i + (next == '/' ? 2 : 1))..end];
                if (language is "Component" or "HTML")
                {
                    if (tag.Equals("script", StringComparison.OrdinalIgnoreCase))
                        afterTag = next == '/' ? language : "TypeScript";
                    if (tag.Equals("style", StringComparison.OrdinalIgnoreCase))
                        afterTag = next == '/' ? language : "CSS";
                    if (tag.Equals("template", StringComparison.OrdinalIgnoreCase))
                        afterTag = next == '/' ? language : "Template";
                }
                inTag = true;
                Emit(end, SourceKind.Tag);
                continue;
            }
            if (inTag)
            {
                if (c == '>' || c == '/' && next == '>')
                {
                    if (c == '>' && afterTag != null)
                        mode = afterTag;
                    afterTag = null;
                    inTag = false;
                    Emit(i + (c == '>' ? 1 : 2), SourceKind.Tag);
                    continue;
                }
                if (NameChar(c) || c is '@' or '#')
                {
                    int end = i + 1;
                    while (end < text.Length && NameChar(text[end]))
                        end++;
                    Emit(end, SourceKind.Property);
                    continue;
                }
                if (c is not ('"' or '\''))
                {
                    i++;
                    continue;
                }
            }
            else if (markup)
            {
                if (c == '{' && next == '{' && mode is not ("TypeScript" or "CSS" or "JSX"))
                {
                    interpolation = true;
                    Emit(i + 2, SourceKind.Keyword);
                    continue;
                }
                if (c == '}' && next == '}' && interpolation)
                {
                    interpolation = false;
                    Emit(i + 2, SourceKind.Keyword);
                    continue;
                }
                if (!interpolation && mode is "HTML" or "XML" or "Template")
                {
                    i++;
                    continue;
                }
            }

            if (LineComment(c, next))
            {
                Emit(text.Length, SourceKind.Comment);
                continue;
            }
            if (c == '/' && next == '*' && (SlashComments || mode == "SQL"))
            {
                Block(text, "*/", SourceKind.Comment, 2);
                continue;
            }
            if (mode == "PowerShell" && rest.StartsWith("<#"))
            {
                Block(text, "#>", SourceKind.Comment, 2);
                continue;
            }
            if (mode is "Python" or "C#" or "Java" or "Kotlin" && c is '\'' or '"' && next == c && rest.Length >= 3 && rest[2] == c)
            {
                Block(text, c == '"' ? "\"\"\"" : "'''", SourceKind.Literal, 3);
                continue;
            }
            if (c is '"' or '\'' or '`')
            {
                int end = i + 1;
                while (end < text.Length)
                {
                    if (text[end] == '\\' && end + 1 < text.Length)
                    {
                        end += 2;
                        continue;
                    }
                    if (text[end++] == c)
                        break;
                }
                if (afterTag == "TypeScript" && end - i == 5 && text.Slice(i + 1, 3) is "tsx" or "jsx")
                    afterTag = "JSX";
                Emit(end, mode == "JSON" && Following(text, end) == ':' ? SourceKind.Property : SourceKind.Literal);
                continue;
            }
            bool style = mode == "CSS";
            if (style && c == '#' && char.IsAsciiHexDigit(next))
            {
                int end = i + 1;
                while (end < text.Length && char.IsAsciiHexDigit(text[end]))
                    end++;
                if (end - i is 4 or 5 or 7 or 9 && (end == text.Length || !NameChar(text[end])))
                {
                    Emit(end, SourceKind.Number);
                    continue;
                }
            }
            if (char.IsAsciiDigit(c))
            {
                int end = i + 1;
                while (
                    end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_' || text[end] == '.' && end + 1 < text.Length && char.IsAsciiDigit(text[end + 1]))
                )
                    end++;
                if (style && end < text.Length && text[end] == '%')
                    end++;
                Emit(end, SourceKind.Number);
                continue;
            }
            if (c == '#' && mode is "C#" or "C" or "C++" or "Objective-C" || c == '@' && style)
            {
                int end = i + 1;
                while (end < text.Length && char.IsLetter(text[end]))
                    end++;
                Emit(end, SourceKind.Keyword);
                continue;
            }
            if (c == '{' && declaration && Keywords == Script)
                bindings = true;
            if (c == '}')
                bindings = false;
            if (char.IsLetter(c) || c is '_' or '$' || style && c == '-' && next == '-')
            {
                int end = i + 1;
                while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '$' || text[end] == '-' && (style || mode is "Config" or "PowerShell")))
                    end++;
                var word = text[i..end];
                char following = Following(text, end);
                if (mode == "Config" && following is '=' or ':' || style && following == ':' || mode == "JSON" && following == ':')
                    Emit(end, SourceKind.Property);
                else if (Keywords.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word))
                    Emit(end, SourceKind.Keyword);
                else if (style || declaration || bindings || interpolation || c == '$' || char.IsUpper(c) || following == '(' || i > 0 && text[i - 1] is '.' or '@')
                    Emit(end, SourceKind.Name);
                else
                    i = end;
                declaration = word is "var" or "let" or "const" or "def" or "function" or "import" or "class" or "fn" or "func";
                continue;
            }
            i++;
        }
    }

    static bool NameChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or ':' or '.';

    static char Following(ReadOnlySpan<char> text, int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i]))
            i++;
        return i == text.Length ? '\0' : text[i];
    }
}
