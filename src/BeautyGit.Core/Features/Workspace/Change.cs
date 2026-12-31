namespace BeautyGit.Core;

public sealed record Change(string Path, char Index, char Tree, string? From = null)
{
    public bool Conflict => Index == 'U' || Tree == 'U' || (Index, Tree) is ('A', 'A') or ('D', 'D');
    public bool Staged => !Conflict && Index is not (' ' or '?');
    public bool Unstaged => !Conflict && Tree != ' ';
    public string Name => System.IO.Path.GetFileName(Path);
}
