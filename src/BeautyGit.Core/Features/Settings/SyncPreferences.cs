namespace BeautyGit.Core;

/// <summary>BeautyGit defaults only. These do not modify global or repository Git configuration.</summary>
public sealed record SyncPreferences
{
    public PushRejectionMode RejectedPush { get; init; } = PushRejectionMode.Ask;
    public PullMode DefaultPull { get; init; } = PullMode.FastForward;
    public bool AutoStash { get; init; }
    public bool AutoStashBranches { get; init; }
    public bool CheckSubmodules { get; init; }
    public bool Prune { get; init; }
    public bool AutoFetch { get; init; }
    public int FetchMinutes { get; init; } = 10;

    public PushRejectionMode RejectionFor(PullMode pull) =>
        RejectedPush != PushRejectionMode.FollowPull
            ? RejectedPush
            : pull switch
            {
                PullMode.Rebase => PushRejectionMode.Rebase,
                PullMode.Merge => PushRejectionMode.Merge,
                _ => PushRejectionMode.Stop,
            };

    internal SyncPreferences Normalize() =>
        this with
        {
            RejectedPush = Enum.IsDefined(RejectedPush) ? RejectedPush : PushRejectionMode.Ask,
            DefaultPull = Enum.IsDefined(DefaultPull) ? DefaultPull : PullMode.FastForward,
            FetchMinutes = FetchMinutes is >= 1 and <= 1440 ? FetchMinutes : 10,
        };
}
