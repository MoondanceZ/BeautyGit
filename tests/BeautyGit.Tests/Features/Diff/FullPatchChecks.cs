using BeautyGit.Core;

static class FullPatchChecks
{
    public static void Run(Action<bool, string> test)
    {
        FileDelta[] files = [new("代码 1.ts", "old.ts", 'R', 2, 1, false), new("icon.png", null, 'A', 0, 0, true)];
        var raw =
            "diff --git a/old.ts b/代码 1.ts\r\nrename from old.ts\r\nrename to 代码 1.ts\r\n--- a/old.ts\r\n+++ b/代码 1.ts\r\n"
            + "@@ -2,2 +2,2 @@\r\n context\r\n---old\r\n\\ No newline at end of file\r\n+++new\r\n@@ -10,0 +11 @@\n+tail\n"
            + "diff --git a/icon.png b/icon.png\nnew file mode 100644\nBinary files /dev/null and b/icon.png differ";
        var patch = FullPatch.Parse(raw, files);
        test(
            patch.Raw == raw && patch.Files.Length == 2 && patch.Files[0] == new FullPatch.Section("代码 1.ts", 0, 5, 12, 2, 1),
            "complete patch with renamed Unicode paths and exact clipboard source"
        );
        test(
            patch.Lines[6] is { Before: 2, After: 2 } && patch.Lines[7] is { Before: 3, After: 0 } && patch.Lines[9] is { Before: 0, After: 3 } && patch.Lines[11].After == 11,
            "patch line numbers restart per hunk and skip missing-newline markers"
        );
        test(
            patch.Text(7, false).SequenceEqual("--old") && patch.Text(9, true).SequenceEqual("+++new") && patch.Added == 2 && patch.Deleted == 1,
            "header lookalikes in source are counted only inside hunks"
        );
        test(patch.Files[1].Body == 13 && patch.Text(14, false).StartsWith("Binary files") && patch.Lines[14].Kind == '\0', "binary files preserve metadata after text files");
        var large = FullPatch.Parse("diff --git a/long b/long\n@@ -0,0 +1,1001 @@\n" + string.Concat(Enumerable.Repeat("+row\n", 1000)) + "+" + new string('x', 1024) + "\n", []);
        test(large.Lines.Length == 1003 && large.Text(1002, false).Length == 1024 && large.Lines[^1].After == 1001, "complete patch retains long lines and rows beyond 600");
        test(FullPatch.Parse("", []).Files.Length == 0 && FullPatch.Parse("unrecognized metadata", []).Files[0].Body == 0, "empty and unrecognized patch output");
        var reorder = FullPatch.Parse("diff --git a/icon.png b/icon.png\nold mode 100644\nnew mode 100755\n", files);
        test(
            reorder.Files[0].Path == "icon.png" && reorder.Text(reorder.Files[0].Body, false).SequenceEqual("old mode 100644"),
            "header paths take precedence over supplied file order"
        );
    }
}
