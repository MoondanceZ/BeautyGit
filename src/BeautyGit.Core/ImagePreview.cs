namespace BeautyGit.Core;

public static class ImageFiles
{
    public const int MaxPreviewBytes = 20 * 1024 * 1024;

    static readonly HashSet<string> RasterExtensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".ico" };

    public static bool IsRasterImage(string path) => !string.IsNullOrEmpty(path) && RasterExtensions.Contains(Path.GetExtension(path));

    public static string FormatBytes(long bytes) =>
        bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
            _ => $"{bytes / (1024.0 * 1024.0):F2} MB",
        };

    public static string FormatDelta(long before, long after)
    {
        long diff = after - before;
        if (diff == 0)
            return "大小不变";
        string sign = diff > 0 ? "+" : "−";
        return sign + FormatBytes(Math.Abs(diff));
    }
}

public sealed record BinaryFileData(byte[]? Bytes, long Size, string? Message = null);

public sealed record ImageDiffData(BinaryFileData? Before, BinaryFileData? After);

public sealed partial class Repository
{
    public async Task<BinaryFileData> ReadBinary(string path, string? tree, int maxBytes = ImageFiles.MaxPreviewBytes, CancellationToken ct = default)
    {
        string tooLarge = $"图片超过 {Math.Max(1, maxBytes / (1024 * 1024))} MiB，已跳过预览。";
        if (tree == null)
        {
            string full = CheckedFile(path);
            if (!File.Exists(full))
                return new(null, 0, "找不到文件。");
            await using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 8192, FileOptions.Asynchronous);
            long size = stream.Length;
            if (size == 0)
                return new(null, 0, "空文件");
            if (size > maxBytes)
                return new(null, size, tooLarge);
            var data = new byte[(int)size];
            await stream.ReadExactlyAsync(data, ct).ConfigureAwait(false);
            return new(data, size);
        }

        string spec = tree + ":" + path;
        if (spec.Contains('\0') || spec.Contains('\n') || spec.Contains('\r'))
            throw new ArgumentException("文件路径包含无效字符。");

        var check = await Run(["cat-file", "--batch-check=%(objecttype) %(objectsize)"], spec + "\n", ct, log: false);
        string meta = check.Require().Trim();
        if (meta.EndsWith(" missing", StringComparison.Ordinal))
            return new(null, 0, "找不到该版本的图片。");
        var parts = meta.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != "blob" || !long.TryParse(parts[1], out long blobSize))
            return new(null, 0, "无法读取图片对象。");
        if (blobSize == 0)
            return new(null, 0, "空文件");
        if (blobSize > maxBytes)
            return new(null, blobSize, tooLarge);

        var raw = await Runner.RunBytes(
            Root,
            GitInstallation.Executable,
            ["--no-pager", "--literal-pathspecs", "-c", "core.quotepath=false", "cat-file", "blob", spec],
            ct: ct,
            maxBytes: maxBytes,
            localOnly: preload
        );
        if (raw.Code != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(raw.Error) ? "读取图片失败。" : raw.Error.Trim());
        return new(raw.Output, raw.Output.Length);
    }

    public async Task<ImageDiffData> ReadImageDiff(FileVersion version, CancellationToken ct = default)
    {
        if (version.Deleted)
            return new(await ReadBinary(version.Path, version.Tree, ct: ct), null);
        if (version.Before is { } prev)
        {
            var beforeTask = ReadBinary(prev.Path, prev.Tree, ct: ct);
            var afterTask = ReadBinary(version.Path, version.Tree, ct: ct);
            await Task.WhenAll(beforeTask, afterTask);
            return new(await beforeTask, await afterTask);
        }
        return new(null, await ReadBinary(version.Path, version.Tree, ct: ct));
    }
}
