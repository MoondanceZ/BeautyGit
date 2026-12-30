using BeautyGit.Core;

static class CommitTimeChecks
{
    public static void Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var now = new DateTime(2026, 12, 30, 11, 20, 45, DateTimeKind.Local);

        test(CommitTime.Full(new DateTime(2026, 12, 29, 10, 50, 12)) == "2026/12/29 10:50:12",
            "absolute time uses yyyy/MM/dd HH:mm:ss with invariant slashes");
        test(CommitTime.Full(new DateTime(2026, 1, 5, 3, 4, 9)) == "2026/01/05 03:04:09",
            "absolute time zero-pads month, day, hour, minute, and second");

        test(CommitTime.Format(now.AddSeconds(-30), CommitTimeFormat.Relative, now) == "刚刚",
            "relative time under 1 minute shows 刚刚");
        test(CommitTime.Format(now.AddMinutes(-17), CommitTimeFormat.Relative, now) == "17 分钟前",
            "relative time under 1 hour shows minutes ago");
        test(CommitTime.Format(now.AddHours(-16), CommitTimeFormat.Relative, now) == "16 小时前",
            "relative time under 24 hours shows hours ago");
        test(CommitTime.Format(new DateTime(2026, 12, 28, 21, 26, 8), CommitTimeFormat.Relative, now) == "12-28 21:26",
            "relative time older than 24h in same year shows MM-dd HH:mm");
        test(CommitTime.Format(new DateTime(2025, 11, 3, 9, 5, 42), CommitTimeFormat.Relative, now) == "2025/11/03 09:05",
            "relative time in prior year shows yyyy/MM/dd HH:mm");
        test(CommitTime.Format(now.AddMinutes(10), CommitTimeFormat.Relative, now) == "12-30 11:30",
            "relative time with future clock skew falls back to date");

        test(CommitTime.Format(now.AddSeconds(-5), CommitTimeFormat.Absolute, now) == "2026/12/30 11:20:40",
            "absolute mode always shows full timestamp with seconds for recent commits");
        test(CommitTime.Format(new DateTime(2025, 11, 3, 9, 5, 42), CommitTimeFormat.Absolute, now) == "2025/11/03 09:05:42",
            "absolute mode always shows full timestamp with seconds for older commits");

        test(CommitTime.Sample(CommitTimeFormat.Relative, now) == "17 分钟前",
            "sample preview matches relative mode");
        test(CommitTime.Sample(CommitTimeFormat.Absolute, now) == "2026/12/30 11:03:45",
            "sample preview matches absolute mode with seconds");

        var prefs = new Preferences();
        test(prefs.CommitTimeFormat == CommitTimeFormat.Relative,
            "default commit time format is relative");
        var draft = prefs.SettingsDraft();
        draft.CommitTimeFormat = CommitTimeFormat.Absolute;
        test(prefs.CommitTimeFormat == CommitTimeFormat.Relative,
            "modifying draft commit time format does not mutate live preferences");
        var path = Path.Combine(dir.FullName, "commit-time-prefs.json");
        prefs.SaveSettings(draft, TabSession.Empty, path);
        test(prefs.CommitTimeFormat == CommitTimeFormat.Absolute,
            "SaveSettings applies commit time format in memory");
        var loaded = Preferences.Load(path);
        test(loaded.CommitTimeFormat == CommitTimeFormat.Absolute,
            "commit time format persists across save and load");

        var invalidPath = Path.Combine(dir.FullName, "commit-time-invalid.json");
        File.WriteAllText(invalidPath, "{\"CommitTimeFormat\":999}");
        test(Preferences.Load(invalidPath).CommitTimeFormat == CommitTimeFormat.Relative,
            "invalid commit time format falls back to relative on load");
    }
}
