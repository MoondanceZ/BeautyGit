namespace BeautyGit.Core;

/// <summary>A single rejected push to the current branch's own upstream.</summary>
public sealed class RejectedPush
{
    public PushOptions Options { get; }
    internal string Address { get; }
    internal string PreviousTip { get; }

    internal RejectedPush(PushOptions options, string address, string previousTip)
    {
        Options = options;
        Address = address;
        PreviousTip = previousTip;
    }
}
