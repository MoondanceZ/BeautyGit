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
        for (var sample = 0; sample < 500; sample++)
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

        // LineEdit.Highlights suppresses confetti on unrelated or deeply indented rewrites.
        test(
            LineEdit.Highlights("  width: 16rpx;", "  background: #fff4f4;").Length == 0
                && LineEdit.Highlights(".status-dot {", ".connection-banner.disconnected {").Length == 0
                && LineEdit.Highlights("  height: 16rpx;", "  border-bottom-color: #f7c6c6;").Length == 0
                && LineEdit.Highlights("                var a = 1;", "                return false;").Length == 0,
            "Suppress intraline highlights when lines are unrelated"
        );
        // Clean token-level highlights keep hex colors, CSS units and selectors intact.
        test(
            LineEdit.Highlights("  gap: 10rpx;", "  gap: 16rpx;") is [{ OldStart: 7, OldEnd: 9, NewStart: 7, NewEnd: 9 }]
                && LineEdit.Highlights("  background: #9ca3af;", "  background: #f59e0b;") is [{ OldStart: 15, OldEnd: 21, NewStart: 15, NewEnd: 21 }]
                && LineEdit.Highlights(".status-dot.reconnecting {", ".status-dot {") is [{ OldStart: 11, OldEnd: 24, NewStart: 11, NewEnd: 11 }],
            "Highlight changed CSS values, hex colors and selector suffixes cleanly"
        );
        test(
            LineEdit.Highlights("  box-shadow: 0 0 0 6rpx rgba(156, 163, 175, 0.16);", "  box-shadow: 0 0 0 6rpx rgba(245, 158, 11, 0.18);")
                is [{ OldStart: 30, OldEnd: 43, NewStart: 30, NewEnd: 42 }, { OldStart: 47, OldEnd: 49, NewStart: 46, NewEnd: 48 }],
            "Merge tiny connector gaps across contiguous argument changes"
        );
        test(
            LineEdit.Highlights("    width: 16rpx;", "  width: 16rpx;") is [{ OldStart: 2, OldEnd: 4, NewStart: 2, NewEnd: 2 }]
                && LineEdit.Highlights("a👋🏻e\u0301文", "a👋🏼e\u0301文") is [{ OldStart: 1, OldEnd: 5, NewStart: 1, NewEnd: 5 }],
            "Preserve indentation deltas and grapheme clusters in highlights"
        );
        for (var sample = 0; sample < 200; sample++)
        {
            string old = Sample(),
                next = Sample();
            var marks = LineEdit.Highlights(old, next);
            if (marks.Length == 0)
                continue;
            int a = 0,
                b = 0;
            foreach (var edit in marks)
            {
                if (old[a..edit.OldStart] != next[b..edit.NewStart])
                    throw new Exception("Highlights lost common text between edits");
                a = edit.OldEnd;
                b = edit.NewEnd;
            }
            if (old[a..] != next[b..])
                throw new Exception("Highlights lost common suffix");
        }
        test(true, "Filtered intraline highlights preserve exact unchanged text");

        // SideBySide aligns similar lines inside a replacement block without breaking order.
        var cssPatch = PatchView.Parse(
            "@@ -1,6 +1,11 @@\n"
                + "-  gap: 10rpx;\n"
                + "-  margin-top: 6rpx;\n"
                + "-  min-width: 0;\n"
                + "+  justify-content: space-between;\n"
                + "+  gap: 16rpx;\n"
                + "+  background: #fff8eb;\n"
                + "+  color: #9a5b00;\n"
                + " }\n"
                + "-.status-dot.reconnecting {\n"
                + "-  background: #9ca3af;\n"
                + "-  box-shadow: 0 0 0 6rpx rgba(156, 163, 175, 0.16);\n"
                + "+.status-dot {\n"
                + "+  width: 14rpx;\n"
                + "+  height: 14rpx;\n"
                + "+  flex-shrink: 0;\n"
                + "+  border-radius: 999rpx;\n"
                + "+  background: #f59e0b;\n"
                + "+  box-shadow: 0 0 0 6rpx rgba(245, 158, 11, 0.18);\n"
        );
        var aligned = cssPatch.Hunks[0].SideBySide().ToArray();
        test(
            aligned[0].Left == null
                && aligned[0].Right?.Text == "  justify-content: space-between;"
                && aligned[1].Left?.Text == "  gap: 10rpx;"
                && aligned[1].Right?.Text == "  gap: 16rpx;",
            "SideBySide aligns shifted matching declarations"
        );
        test(
            aligned.Any(p => p.Left?.Text == "  background: #9ca3af;" && p.Right?.Text == "  background: #f59e0b;")
                && aligned.Any(p => p.Left?.Text == "  box-shadow: 0 0 0 6rpx rgba(156, 163, 175, 0.16);" && p.Right?.Text == "  box-shadow: 0 0 0 6rpx rgba(245, 158, 11, 0.18);")
                && aligned.Count(p => p.Left?.Kind == '-') == 6
                && aligned.Count(p => p.Right?.Kind == '+') == 11,
            "SideBySide aligns matching CSS properties across inserted lines without dropping lines"
        );
        var wsPatch = PatchView.Parse("@@ -1,2 +1,3 @@\n-  oldCall();\n-  keepCall();\n+  newCall();\n+  extraCall();\n+    keepCall();\n");
        var wsFiltered = wsPatch.WithoutWhitespace();
        test(wsFiltered.Hunks.Single().Lines.Any(l => l.Kind == ' ' && l.Text == "    keepCall();"), "WithoutWhitespace benefits from aligned whitespace-only matches");
    }
}
