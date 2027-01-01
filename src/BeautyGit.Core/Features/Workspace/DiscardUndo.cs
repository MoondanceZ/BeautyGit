using System.Security.Cryptography;

namespace BeautyGit.Core;

public sealed partial class Repository
{
    // The backup contains file bytes only. Paths come from the verified Git
    // selection, never from an archive on disk. The OS removes it on exit.
    public sealed class DiscardUndo : IDisposable
    {
        readonly Repository source;
        readonly FileStream storage;
        readonly WorkReview review;
        readonly long[] offsets;
        string[] restored = [];
        public IReadOnlyList<Change> Files => review.Files;

        internal DiscardUndo(Repository source, WorkReview review)
        {
            this.source = source;
            this.review = review;
            offsets = new long[review.Files.Length + 1];
            storage = new(
                Path.Combine(Path.GetTempPath(), "BeautyGit-" + Guid.NewGuid().ToString("N") + ".undo"),
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                65536,
                FileOptions.Asynchronous | FileOptions.DeleteOnClose
            );
        }

        public void Dispose() => storage.Dispose();

        internal async Task Capture(CancellationToken ct)
        {
            for (var i = 0; i < Files.Count; i++)
            {
                if (review.Fingerprints[i] != "-")
                {
                    await using var input = File.OpenRead(source.CheckedFile(Files[i].Path));
                    await input.CopyToAsync(storage, ct);
                    input.Position = 0;
                    if (Convert.ToHexString(await SHA256.HashDataAsync(input, ct)) != review.Fingerprints[i])
                        throw new WorkReviewChangedException(Strings.FileChangedSelectAgain);
                }
                offsets[i + 1] = storage.Position;
            }
            await storage.FlushAsync(ct);
        }

        async Task<string> Fingerprint(int i, CancellationToken ct)
        {
            var path = source.CheckedFile(Files[i].Path);
            if (!File.Exists(path))
                return "-";
            await using var input = File.OpenRead(path);
            return Convert.ToHexString(await SHA256.HashDataAsync(input, ct));
        }

        internal async Task Seal(CancellationToken ct)
        {
            var changed = (await source.ReadChanges(ct)).Where(c => c.Unstaged || c.Conflict).Select(c => c.Path).ToHashSet(Projects.Paths);
            var hashes = new string[Files.Count];
            for (var i = 0; i < Files.Count; i++)
            {
                if (changed.Contains(Files[i].Path))
                    throw new InvalidOperationException(Strings.FileChangedAgainAfterDiscardCheckYour);
                hashes[i] = await Fingerprint(i, ct);
            }
            restored = hashes;
        }

        public async Task Restore(CancellationToken ct = default)
        {
            var stale = new InvalidOperationException(Strings.FileOrIndexChangedAfterDiscardRestore);
            if (restored.Length != Files.Count)
                throw stale;
            var index = new System.Text.StringBuilder();
            foreach (var paths in WorkBatches(review.Files, false))
                index.Append((await source.Run(["ls-files", "--stage", "-z", "--", .. paths], ct: ct)).Require());
            if (index.ToString() != review.Index)
                throw stale;
            for (var i = 0; i < Files.Count; i++)
                if (await Fingerprint(i, ct) != restored[i])
                    throw stale;
            var buffer = new byte[65536];
            for (var i = 0; i < Files.Count; i++)
            {
                var path = source.CheckedFile(Files[i].Path);
                if (review.Fingerprints[i] == "-")
                {
                    if (await Fingerprint(i, ct) != restored[i])
                        throw stale;
                    File.Delete(path); // The discarded change was a deletion.
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                    {
                        storage.Position = offsets[i];
                        var left = offsets[i + 1] - offsets[i];
                        while (left > 0)
                        {
                            var count = (int)Math.Min(buffer.Length, left);
                            await storage.ReadExactlyAsync(buffer.AsMemory(0, count), ct);
                            await output.WriteAsync(buffer.AsMemory(0, count), ct);
                            left -= count;
                        }
                    }
                    if (await Fingerprint(i, ct) != restored[i])
                        throw stale;
                    File.Move(temp, path, restored[i] != "-");
                }
                finally
                {
                    if (File.Exists(temp))
                        File.Delete(temp);
                }
            }
            restored = [];
            Dispose();
        }
    }

    public async Task<DiscardUndo> DiscardWithUndo(WorkReview review, CancellationToken ct = default)
    {
        if (review.Action != WorkAction.Discard)
            throw new InvalidOperationException(Strings.OnlyDiscardedChangesCanBeBackedUp);
        var undo = new DiscardUndo(this, review);
        try
        {
            await undo.Capture(ct);
            await ApplyWork(review, ct);
            await undo.Seal(ct);
            return undo;
        }
        catch
        {
            undo.Dispose();
            throw;
        }
    }
}
