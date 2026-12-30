namespace BeautyGit.Core;

// Points only into the immutable patch string, never a rented buffer. Most
// lines of a virtualized diff are never drawn. Materialize each visited line
// once, without making the rendering cache part of record equality.
internal struct PatchText(ReadOnlyMemory<char> content) : IEquatable<PatchText>
{
    string? cached;
    public readonly ReadOnlyMemory<char> Content => content;

    public override string ToString() => cached ??= content.ToString();

    public readonly bool Equals(PatchText other) => content.Span.SequenceEqual(other.Content.Span);

    public override readonly bool Equals(object? obj) => obj is PatchText other && Equals(other);

    public override readonly int GetHashCode() => string.GetHashCode(content.Span);
}
