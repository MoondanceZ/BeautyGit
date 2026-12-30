namespace BeautyGit.Core;

/// <summary>A shared span, or one editable range from git merge-file --diff3.</summary>
public sealed record MergeRange(string Base, string? Left = null, string? Right = null)
{
    public string Result { get; init; } = Base;
    public bool Conflict => Left != null;
    public bool? TakeLeft { get; init; }
    public bool? TakeRight { get; init; }
    public bool Manual { get; init; }
    public bool Resolved => !Conflict || (TakeLeft.HasValue && TakeRight.HasValue);

    public MergeRange Choose(bool left, bool accept, bool exclusive = false)
    {
        if (!Conflict)
            return this;
        var other =
            exclusive ? false
            : left ? TakeRight
            : TakeLeft;
        var source = left ? Left! : Right!;
        var text = accept ? ((!exclusive && (other == true || Manual)) ? Result + source : source) : Result;
        return this with { TakeLeft = left ? accept : other, TakeRight = left ? other : accept, Result = text, Manual = Manual && !exclusive };
    }

    public MergeRange Reset() => new(Base, Left, Right);
}
