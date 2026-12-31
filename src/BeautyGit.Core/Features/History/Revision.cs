namespace BeautyGit.Core;

public sealed record RefLabel(string Reference, bool Current)
{
    public bool Remote => Reference.StartsWith("refs/remotes/", StringComparison.Ordinal);
    public bool Tag => Reference.StartsWith("refs/tags/", StringComparison.Ordinal);
    public string Name =>
        Remote ? Reference[13..]
        : Tag ? Reference[10..]
        : Reference.StartsWith("refs/heads/", StringComparison.Ordinal) ? Reference[11..]
        : Reference;
    public string Display =>
        (
            Current ? "HEAD -> "
            : Tag ? "tag: "
            : ""
        ) + Name;

    public static RefLabel Parse(string raw) =>
        raw.StartsWith("HEAD -> ", StringComparison.Ordinal) ? new(raw[8..], true) : new(raw.StartsWith("tag: ", StringComparison.Ordinal) ? raw[5..] : raw, false);
}

public sealed record Revision(string Id, string[] Parents, string Author, string Mail, DateTimeOffset When, string Decorations, string Subject)
{
    public string Short => Id[..8];
    public RefLabel[] Labels { get; } = Decorations.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(RefLabel.Parse).ToArray();
    public string Refs => string.Join(", ", Labels.Select(d => d.Display));
}
