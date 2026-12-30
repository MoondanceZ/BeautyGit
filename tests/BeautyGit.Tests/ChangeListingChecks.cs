using BeautyGit.Core;

static class ChangeListingChecks
{
    public static void Run(Action<bool, string> test)
    {
        FileDelta[] source =
        [
            new("src/orders/index.vue", null, 'M', 3, 4, false),
            new("src/orders/icon.png", null, 'A', 0, 0, true),
            new("src/Orders/index.vue", null, 'D', 0, 7, false),
            new("src/account/Card.vue", "old/users/Card.vue", 'R', 1, 2, false),
            new("docs/readme.md", null, 'M', 8, 0, false),
            new("CHANGELOG", null, 'A', 1, 0, false),
        ];
        var closed = new HashSet<string>(StringComparer.Ordinal);
        ChangeListing List(string filter = "", char? status = null, bool tree = false, bool sort = false) => new(source, filter, status, tree, sort, closed);

        var flat = List();
        test(flat.Files.SequenceEqual(source) && flat.Rows.Count == 6 && flat.RowOf(source[3].Path) == 3, "Changes preserve Git ordering in the flat list");
        test(
            List(@"  SRC\Orders\ ", 'D').Files.SequenceEqual([source[2]]) && List("old/users", 'R').Files.SequenceEqual([source[3]]),
            "Combine status and normalized path filters, including a rename's previous path"
        );
        var none = List("orders", 'R', tree: true);
        test(
            none.Files.Count == 0 && none.Rows.Count == 0 && none.Step(null, 1) == null && none.Step("absent", -1) == null,
            "Empty filters expose no folders or navigation targets"
        );
        var sorted = List(sort: true);
        test(
            sorted.Files.SequenceEqual([source[4], source[2], source[0], source[3], source[5], source[1]]),
            "Order by inserted plus deleted lines with stable case-sensitive ties and binary entries"
        );
        test(
            sorted.Step(source[4].Path, -1) == source[1]
                && sorted.Step(source[1].Path, 1) == source[4]
                && sorted.Step("filtered-out", 1) == source[4]
                && sorted.Step(null, -1) == source[1],
            "Navigation wraps and starts at the appropriate end of the current results"
        );
        var tree = List(tree: true, sort: true);
        test(
            tree.Rows[0] is { Path: "src", Count: 4, Depth: 0 }
                && tree.Folders.Count == 5
                && tree.Rows[1] is { Path: "src/Orders", Count: 1, Depth: 1 }
                && tree.Rows[2].File == source[2]
                && tree.Rows[3] is { Path: "src/orders", Count: 2, Depth: 1 }
                && tree.Rows[4].File == source[0],
            "Rank folders by total lines and preserve distinct Git path casing"
        );
        closed.Add("src/orders");
        var folded = List("orders", tree: true);
        test(
            folded.Files.Count == 3
                && folded.RowOf(source[2].Path) >= 0
                && folded.RowOf(source[0].Path) == -1
                && folded.Contains(source[0].Path)
                && folded.Step(source[2].Path, 1) == source[1],
            "A folded path is navigable but has no visible row"
        );
        closed.Add("src");
        test(List(tree: true).Rows.Count == 4 && List(tree: true).Folders.Contains("src/orders"), "Closing a parent hides descendants without losing nested folders");
        var batch = Enumerable.Range(0, 212).Select(i => new FileDelta($"area/{i:D3}.vue", null, 'A', i, 0, false)).ToArray();
        var many = new ChangeListing(batch, ".vue", null, true, true, closed);
        test(
            many.Files.Count == 212 && many.RowOf(batch[0].Path) == 212 && many.Step(batch[0].Path, 1) == batch[^1],
            "Jump across a large commit beyond the first page of rendered rows"
        );
    }
}
