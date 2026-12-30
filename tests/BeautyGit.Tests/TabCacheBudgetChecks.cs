using BeautyGit.Core;

static class TabCacheBudgetChecks
{
    public static void Run(Action<bool, string> test)
    {
        const long MiB = 1L << 20,
            GiB = 1L << 30;
        test(TabCacheBudget.Calculate(0, GiB) == 0 && TabCacheBudget.Calculate(8 * GiB, -1) == 0, "Unknown or exhausted headroom cannot allocate a cache");
        test(TabCacheBudget.Calculate(4 * GiB, 256 * MiB) == 0 && TabCacheBudget.Calculate(32 * GiB, GiB) == 0, "Reserve headroom on small and large machines");
        test(
            TabCacheBudget.Calculate(8 * GiB, GiB) == 32 * MiB && TabCacheBudget.Calculate(8 * GiB, 2 * GiB) == 96 * MiB,
            "Inactive cache shrinks under pressure and recovers with free memory"
        );
        test(
            TabCacheBudget.Calculate(8 * GiB, 8 * GiB) == 256 * MiB && TabCacheBudget.Calculate(512 * MiB, 4 * GiB) == 16 * MiB,
            "Cache is bounded by the smaller host or runtime limit"
        );
        test(TabCacheBudget.Calculate(64 * GiB, 5 * GiB) == 256 * MiB, "Large machines keep a bounded reserve");
        long current = TabCacheBudget.Current();
        test(current >= 0 && current <= GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 32, "Live cache budget fits the runtime limit");
    }
}
