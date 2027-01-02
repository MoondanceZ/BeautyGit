namespace BeautyGit.Core;

// Only navigation belongs in the profile. Neither Git objects, file contents,
// nor pending operations (amend, merge edits, etc.) are part of a bookmark.
public sealed record TabPosition
{
    public sealed record Comparison(string? Anchor, bool Reversed, string? File, int Limit);

    public sealed record Search(string Filter, string? Branch, bool Remote);

    public sealed record Window(int Offset, int Count, bool More);

    public sealed record FirstRow(double Y, string? Id);

    public sealed record Branches(bool Local, bool Remote, bool Tags, string Query, int Limit, bool Worktrees = false, bool Submodules = false, bool ModuleTree = false);

    public sealed record Inspector(int Tab, string? Path, bool Expanded, int Limit, bool Collapsed = false);

    public sealed record FileTree(string Dir, string Query, int Limit);

    public sealed record Workspace(string? File, bool Staged, bool Focus, bool Rail, bool Parallel);

    public sealed record MultiSelect(bool Index, bool Conflict, string? Anchor);

    public sealed record Storage(string? Id, string Search, int Limit, bool Index, string? File, int FileLimit);

    public sealed record Preview(FileVersion? File, double Y, int Limit, int Current, int[] Collapsed, bool Full, double DiffY, int FullLimit);

    public string Page { get; init; } = "history";
    public string? Selected { get; init; }
    public string[] Selection { get; init; } = [];
    public Comparison Pair { get; init; } = new(null, false, null, 120);
    public Search History { get; init; } = new("", null, false);
    public Window Range { get; init; } = new(0, 0, false);
    public FirstRow Top { get; init; } = new(0, null);
    public Branches Refs { get; init; } = new(true, true, false, "", 60);
    public string[] BranchFolders { get; init; } = [];
    public string[] Folders { get; init; } = [];
    public string[] Closed { get; init; } = [];
    public string[] Files { get; init; } = [];
    public Inspector Detail { get; init; } = new(0, null, false, 24);
    public FileTree Tree { get; init; } = new("", "", 150);
    public Workspace Work { get; init; } = new(null, false, false, false, false);
    public MultiSelect FileSelection { get; init; } = new(false, false, null);
    public Storage Stash { get; init; } = new(null, "", 100, false, null, 120);
    public Dictionary<string, double> Scrolls { get; init; } = [];
    public Preview Diff { get; init; } = new(null, 0, 400, -1, [], false, 0, 400);

    // A stale or malformed bookmark should never prevent its repository opening.
    internal bool Usable() =>
        Page is "history" or "work" or "stash"
        && (Selected == null || Selected.Length is 40 or 64 && Selected.All(char.IsAsciiHexDigit))
        && Selection != null
        && Pair != null
        && History?.Filter != null
        && Top is { Y: >= 0 }
        && Range is { Offset: >= 0, Count: >= 0 and <= int.MaxValue - 150 }
        && Refs is { Query: not null, Limit: > 0 }
        && BranchFolders != null
        && Folders != null
        && Closed != null
        && Files != null
        && Detail is { Tab: >= 0 and <= 2, Limit: > 0 }
        && Tree is { Dir: not null, Query: not null, Limit: > 0 }
        && Work != null
        && FileSelection != null
        && Stash is { Search: not null, Limit: > 0 }
        && Scrolls != null
        && Diff is { Collapsed: not null, Y: >= 0 };
}
