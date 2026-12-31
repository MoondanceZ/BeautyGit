using BeautyGit.Core;
using static BeautyGit.Core.SourceKind;

static class SourceHighlightChecks
{
    public static void Run(Action<bool, string> test)
    {
        void Check(SourceHighlighter syntax, string line, params (string Text, SourceKind Kind)[] expected)
        {
            var tokens = syntax.Highlight(line);
            var end = 0;
            foreach (var t in tokens)
            {
                if (t.Start < end || t.End <= t.Start || t.End > line.Length)
                    throw new Exception($"Invalid span on {line}");
                end = t.End;
            }
            foreach (var (text, kind) in expected)
                test(tokens.Any(t => t.Kind == kind && line[t.Start..t.End] == text), $"{kind} highlights {text} in {line}");
        }

        var vue = new SourceHighlighter("src/layouts/tabbar.VUE");
        Check(vue, "<script setup lang=\"ts\">", ("<script", Tag), ("setup", Property), ("lang", Property), ("\"ts\"", Literal));
        Check(vue, "import { useAuthInfo } from '@/auth'", ("import", Keyword), ("from", Keyword), ("'@/auth'", Literal));
        Check(vue, "import { computed, ref } from 'vue'", ("computed", Name), ("ref", Name));
        Check(vue, "const small = size <maxSize && visible", ("const", Keyword));
        Check(vue, "const get = <T extends Item>(x: T) => x", ("extends", Keyword), ("Item", Name));
        Check(vue, "const title = computed(() => `会员 · ${count}`)", ("const", Keyword), ("computed", Name), ("`会员 · ${count}`", Literal));
        Check(vue, "const url = 'https://example.org' // 注释", ("'https://example.org'", Literal), ("// 注释", Comment));
        Check(vue, "</script><template>", ("</script", Tag), ("<template", Tag));
        Check(vue, "  <user-card", ("<user-card", Tag));
        Check(vue, "    v-if=\"ok\" :user-id=\"id\" @click.stop=\"go\">", ("v-if", Property), (":user-id", Property), ("@click.stop", Property));
        Check(vue, "    你好 👋 {{ user.name }}</user-card>", ("user", Name), ("name", Name), ("</user-card", Tag));
        Check(vue, "<!-- 隐藏", ("<!-- 隐藏", Comment));
        Check(vue, "<view/> --> </template>", ("<view/> -->", Comment), ("</template", Tag));
        Check(vue, "<style scoped lang=\"scss\">", ("scoped", Property));
        Check(vue, ".page { background-color: #08afed; margin: 12px; }", ("background-color", Property), ("#08afed", Number), ("12px", Number));
        Check(vue, "</style>", ("</style", Tag));
        Check(vue, "<script lang='tsx'>return <Button />;</script>", ("<Button", Tag), ("return", Keyword));

        Check(new("app.tsx"), "return <Button kind=\"light\" />", ("return", Keyword), ("<Button", Tag), ("kind", Property));
        Check(new("page.wxml"), "<view wx:if=\"{{active}}\">首页</view>", ("wx:if", Property), ("</view", Tag));
        Check(new("app.csproj"), "<TargetFramework>net10.0</TargetFramework>", ("<TargetFramework", Tag));
        Check(new("main.CS"), "public record Result(int Count);", ("public", Keyword), ("record", Keyword), ("Result", Name));
        Check(new("widget.h"), "#include <string>", ("#include", Keyword));
        Check(new("CMakeLists.txt"), "project(Hello) #build", ("project", Name), ("#build", Comment));
        Check(new("types.d.ts"), "export interface User { id: number }", ("interface", Keyword), ("number", Keyword));
        Check(new("hello.go"), "func main() { fmt.Println(123) }", ("func", Keyword), ("Println", Name), ("123", Number));
        Check(new("lib.rs"), "pub fn hello() {}", ("pub", Keyword), ("fn", Keyword));
        Check(new("test.py"), "return 8 // 2 #half", ("return", Keyword), ("2", Number), ("#half", Comment));
        Check(new("users.sql"), "SELECT count(*) FROM users -- active", ("SELECT", Keyword), ("count", Keyword), ("FROM", Keyword), ("-- active", Comment));
        Check(new(".env.local"), "HOST=localhost # dev", ("HOST", Property), ("# dev", Comment));
        Check(new("config.yaml"), "  retry-limit: 3 # attempts", ("retry-limit", Property), ("3", Number), ("# attempts", Comment));
        Check(new("app.json"), "{\"中文\": true, \"value\": \"//文字\"}", ("\"中文\"", Property), ("true", Keyword), ("\"//文字\"", Literal));
        Check(new("Dockerfile"), "FROM scratch AS build", ("FROM", Keyword), ("AS", Keyword));
        Check(new("script.ps1"), "function Write-Value { $x = 42 }", ("function", Keyword), ("$x", Name));
        Check(new(".bashrc"), "export NAME='value' # title", ("export", Keyword), ("# title", Comment));
        var md = new SourceHighlighter("README.md");
        Check(md, "## 安装", ("## 安装", Keyword));
        Check(md, "```ts");
        Check(md, "const ok = true", ("const", Keyword));
        Check(md, "```");
        var left = new SourceHighlighter("old.ts");
        var right = new SourceHighlighter("new.ts");
        Check(left, "/* removed", ("/* removed", Comment));
        Check(right, "const added = true", ("const", Keyword));
        Check(left, "still here */ return 1;", ("still here */", Comment), ("return", Keyword));
        test(new SourceHighlighter("plain.txt").Highlight("const x = 42").Count == 0, "plain text stays uncolored");
        test(right.Highlight("const " + new string('x', 5000)).Count == 0, "long lines skip tokenization");
        foreach (var file in new[] { "x.vue", "x.py", "x.sql", "x.xml", "x.ts", "x.css", "x.json", "README.md" })
        {
            var syntax = new SourceHighlighter(file);
            foreach (var line in new[] { "", "<", "</", "</a", "'\\", "\"foo\\", "<!--", "-->", "'''", "/*", "*/", "<style>", "#aa", "x: 1.2em;" })
                Check(syntax, line);
        }
    }
}
