using System.Text;

namespace BeautyGit.Core;

public sealed class MergeSession
{
    private readonly Repository _repo;
    private readonly string _index;
    private readonly byte[] _before;
    private readonly List<MergeRange[]> _undo = [];
    private readonly Stack<MergeRange[]> _redo = new();
    public string PathName { get; }
    public MergeRange[] Ranges { get; private set; }
    public int Pending => Ranges.Count(r => !r.Resolved);
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string Result => string.Concat(Ranges.Select(p => p.Result));
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private MergeSession(Repository repo, string file, string index, byte[] before, MergeRange[] ranges)
    {
        _repo = repo;
        PathName = file;
        _index = index;
        _before = before;
        Ranges = ranges;
    }

    public static async Task<MergeSession> Open(Repository repo, Change change)
    {
        if (!change.Conflict)
            throw new InvalidOperationException(Strings.NoConflictsInThisFile);
        var path = Path.Combine(repo.Root, change.Path);
        var index = await repo.Git("ls-files", "-u", "-z", "--", change.Path);
        var entries = index.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(row => row.Split('\t')[0].Split(' ')).ToDictionary(x => x[2]);
        if (!entries.ContainsKey("2") || !entries.ContainsKey("3") || entries.Values.Any(x => !x[0].StartsWith("100")))
            throw new InvalidOperationException(Strings.UseAnExternalToolForDeletionSymlink);
        var info = new FileInfo(path);
        if (info.LinkTarget != null || info.Length > 2_000_000)
            throw new InvalidOperationException(Strings.OnlyPlainTextFilesUnder2MB);
        var bytes = await File.ReadAllBytesAsync(path);
        var content = Utf8.GetString(bytes);
        if (content.Contains('\0') || !content.Contains("<<<<<<<"))
            throw new InvalidOperationException(Strings.NoConflictMarkersFoundReviewExternalEdits);
        var temp = Directory.CreateTempSubdirectory("BeautyGit-Merge-");
        try
        {
            async Task WriteStage(string n)
            {
                var blob = entries.TryGetValue(n, out var e) ? await repo.Git("cat-file", "blob", e[1]) : "";
                if (blob.Contains('\0') || blob.Contains('\uFFFD'))
                    throw new InvalidOperationException(Strings.CannotAutoMergeBinaryOrNonUTF);
                await File.WriteAllTextAsync(Path.Combine(temp.FullName, n), blob, Utf8);
            }
            await Task.WhenAll(WriteStage("1"), WriteStage("2"), WriteStage("3"));
            var id = Guid.NewGuid().ToString("N");
            var args = new[] { "merge-file", "-p", "--diff3", "--marker-size=24", "-L", id + "L", "-L", id + "B", "-L", id + "R", "2", "1", "3" };
            var merged = await Runner.Run(temp.FullName, GitInstallation.Executable, args);
            if (merged.Code > 127 || merged.Output.Contains('\uFFFD'))
                throw new InvalidOperationException(Strings.CannotReadThreeWayDiff + merged.Error);
            var parts = Parse(merged.Output.Replace("\r\n", "\n"), id);
            if (parts.All(p => !p.Conflict))
                throw new InvalidOperationException(Strings.CannotMatchConflictsInTheIndexCheck);
            return new MergeSession(repo, change.Path, index, bytes, parts);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private static MergeRange[] Parse(string text, string label)
    {
        var l = new string('<', 24) + " " + label + "L\n";
        var b = new string('|', 24) + " " + label + "B\n";
        var s = new string('=', 24) + "\n";
        var r = new string('>', 24) + " " + label + "R\n";
        List<MergeRange> result = [];
        var pos = 0;
        string Before(string marker)
        {
            var end = text.IndexOf(marker, pos, StringComparison.Ordinal);
            if (end < 0)
                throw new InvalidDataException(Strings.IncompleteConflictMarkers);
            var part = text[pos..end];
            pos = end + marker.Length;
            return part;
        }
        while (text.IndexOf(l, pos, StringComparison.Ordinal) >= 0)
        {
            var keep = Before(l);
            if (keep.Length > 0)
                result.Add(new(keep));
            var left = Before(b);
            var original = Before(s);
            var right = Before(r);
            result.Add(new(original, left, right));
        }
        if (pos < text.Length)
            result.Add(new(text[pos..]));
        return result.ToArray();
    }

    private void Remember()
    {
        _undo.Add([.. Ranges]);
        if (_undo.Count > 100)
            _undo.RemoveAt(0);
        _redo.Clear();
    }

    public void Change(int n, MergeRange r)
    {
        Remember();
        Ranges[n] = r;
    }

    public void ChooseRest(bool left)
    {
        Remember();
        Ranges = Ranges.Select(p => p.Resolved ? p : p.Reset().Choose(left, true, true)).ToArray();
    }

    public void Undo()
    {
        if (!CanUndo)
            return;
        _redo.Push(Ranges);
        Ranges = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
    }

    public void Redo()
    {
        if (!CanRedo)
            return;
        _undo.Add(Ranges);
        Ranges = _redo.Pop();
    }

    public async Task Apply()
    {
        if (Pending != 0)
            throw new InvalidOperationException(Strings.SomeConflictsRemainUnresolved);
        var path = Path.Combine(_repo.Root, PathName);
        if (
            new FileInfo(path).LinkTarget != null
            || _index != await _repo.Git("ls-files", "-u", "-z", "--", PathName)
            || !Enumerable.SequenceEqual(_before, await File.ReadAllBytesAsync(path))
        )
            throw new InvalidOperationException(Strings.AnotherProgramChangedTheFileOrIndex);
        var backup = (await _repo.Git("rev-parse", "--absolute-git-dir")).TrimEnd('\n', '\r');
        var dir = Directory.CreateDirectory(Path.Combine(backup, "beautygit-backups"));
        await File.WriteAllBytesAsync(Path.Combine(dir.FullName, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(path)), _before);
        var text = Result.Replace("\r\n", "\n");
        if (Utf8.GetString(_before).Contains("\r\n"))
            text = text.Replace("\n", "\r\n");
        var bom = _before.AsSpan().StartsWith(Encoding.UTF8.GetPreamble());
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(tmp, text.TrimStart('\uFEFF'), new UTF8Encoding(bom));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tmp, File.GetUnixFileMode(path));
            File.Move(tmp, path, true);
            await _repo.Git("add", "--", PathName);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }
}
