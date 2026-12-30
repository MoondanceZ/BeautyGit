using BeautyGit.Core;

static class ReviewChecks
{
    public static void Run(Action<bool, string> test)
    {
        var names = FileLabels.Disambiguate([
            "src/pages/store/index.vue",
            "src/pages/user/index.vue",
            "tests/pages/store/index.vue",
            "index.vue",
            "src/api/data.ts",
            "src/api/data.ts",
            "src/api/index.ts",
            "src/UI/index.ts",
        ]);
        test(
            names["src/pages/store/index.vue"] == "src/pages/store/index.vue"
                && names["tests/pages/store/index.vue"] == "tests/pages/store/index.vue"
                && names["src/pages/user/index.vue"] == "user/index.vue"
                && names["index.vue"] == "./index.vue",
            "Use the shortest distinct suffix for nested and root duplicates"
        );
        test(
            !names.ContainsKey("src/api/data.ts") && names["src/api/index.ts"] == "api/index.ts" && names["src/UI/index.ts"] == "UI/index.ts",
            "Only distinct paths across worktree groups require a directory"
        );

        test(LineEdit.Between("size = 20", "size = 30") is [{ OldStart: 7, OldEnd: 8, NewStart: 7, NewEnd: 8 }], "Highlight just the modified digit");
        test(LineEdit.Between("a=1, b=2", "a=3, b=4") is [{ OldStart: 2, OldEnd: 3 }, { OldStart: 7, OldEnd: 8 }], "Highlight independent edits on one line");
        test(
            LineEdit.Between("a👋🏻e\u0301文", "a👋🏼e\u0301文") is [{ OldStart: 1, OldEnd: 5, NewStart: 1, NewEnd: 5 }]
                && LineEdit.Between("e\u0301", "e\u0300") is [{ OldStart: 0, OldEnd: 2 }],
            "Keep grapheme clusters intact"
        );
        test(
            LineEdit.Between("a", "a!") is [{ OldStart: 1, OldEnd: 1, NewStart: 1, NewEnd: 2 }]
                && LineEdit.Between("abc", "ac") is [{ OldStart: 1, OldEnd: 2, NewStart: 1, NewEnd: 1 }],
            "Pure insertions and deletions only mark existing characters"
        );
        test(
            LineEdit.Between("same", "same").Length == 0
                && LineEdit.Between(new('x', 4097), "short").Length == 0
                && LineEdit.Between("(" + new string('a', 512) + ")", "(" + new string('b', 512) + ")") is [{ OldStart: 1, OldEnd: 513 }],
            "Bound comparison cost for long or generated lines"
        );

        var random = new Random(6);
        string Sample() => new(Enumerable.Range(0, random.Next(60)).Select(_ => "abc <>中文"[random.Next(8)]).ToArray());
        for (int sample = 0; sample < 500; sample++)
        {
            string old = Sample(),
                next = Sample();
            int a = 0,
                b = 0;
            foreach (var edit in LineEdit.Between(old, next))
            {
                if (old[a..edit.OldStart] != next[b..edit.NewStart])
                    throw new Exception("Lost common text between edits");
                a = edit.OldEnd;
                b = edit.NewEnd;
            }
            if (old[a..] != next[b..])
                throw new Exception("Lost common suffix");
        }
        test(true, "Intraline highlights preserve all unchanged text");
    }
}
