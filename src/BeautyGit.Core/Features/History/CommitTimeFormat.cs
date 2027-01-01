using System.Globalization;

namespace BeautyGit.Core;

public enum CommitTimeFormat
{
    Relative,
    Absolute,
}

public static class CommitTime
{
    public static string Full(DateTime localTime) => localTime.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static string Format(DateTime localTime, CommitTimeFormat format, DateTime? now = null)
    {
        if (format == CommitTimeFormat.Absolute)
            return Full(localTime);
        var current = now ?? DateTime.Now;
        var t = current - localTime;
        if (t.TotalSeconds < 0)
            return localTime.Year == current.Year
                ? localTime.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
                : localTime.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
        if (t.TotalMinutes < 1)
            return Strings.JustNow;
        if (t.TotalHours < 1)
            return Strings.MinAgo((int)t.TotalMinutes);
        if (t.TotalDays < 1)
            return Strings.HrAgo((int)t.TotalHours);
        return localTime.Year == current.Year
            ? localTime.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
            : localTime.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
    }

    public static string Sample(CommitTimeFormat format, DateTime? now = null)
    {
        var current = now ?? DateTime.Now;
        return Format(current.AddMinutes(-17), format, current);
    }
}
