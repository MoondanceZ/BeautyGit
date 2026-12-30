using System.Runtime.InteropServices;

namespace BeautyGit.Core;

/// <summary>Shared budget in bytes for reconstructible data in inactive tabs.</summary>
public static class TabCacheBudget
{
    public static long Calculate(long total, long available)
    {
        if (total <= 0 || available <= 0)
            return 0;
        // Leave room for Git and other applications. Use up to 1/16 of the
        // remaining headroom, never more than 1/32 of the memory limit.
        long reserve = Math.Min(total / 16, 1L << 30);
        return Math.Min(total / 32, Math.Max(0, available - reserve) / 16);
    }

    public static long Current()
    {
        var gc = GC.GetGCMemoryInfo();
        long total = gc.TotalAvailableMemoryBytes;
        long available = total - gc.MemoryLoadBytes;
        // GC's load is sampled at collection time. Check live physical and
        // commit headroom even while the application is idle or minimized.
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (OperatingSystem.IsWindows() && GlobalMemoryStatusEx(ref status))
        {
            total = total > 0 ? Math.Min(total, status.Physical) : status.Physical;
            available = Math.Min(status.FreePhysical, status.FreeCommit);
        }
        return Calculate(total, Math.Min(available, total - GC.GetTotalMemory(false)));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length,
            Load;
        public long Physical,
            FreePhysical,
            Commit,
            FreeCommit,
            Virtual,
            FreeVirtual,
            Extended;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
