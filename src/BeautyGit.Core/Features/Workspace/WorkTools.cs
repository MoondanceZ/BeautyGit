using System.Text;

namespace BeautyGit.Core;

public enum IgnoreScope
{
    Files,
    Extension,
    ExtensionInFolder,
    Folder,
}

public sealed record BlameLine(string Id, string Author, string Date, int Number, string Content, string Mail = "", DateTimeOffset? When = null, string Summary = "");

public sealed record FileTools(bool Lfs, string? Diff, string? Merge);

public sealed partial class Repository
{
    static string IgnoreLiteral(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text)
        {
            if (c is '\n' or '\r' or '\0')
                throw new ArgumentException(Strings.AFileNameContainsANewlineCannot);
            if (c is '[' or ']' or '*' or '?' or '\\' or ' ')
                sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    public static string[] IgnoreRules(Change[] files, IgnoreScope scope)
    {
        if (files.Length == 0 || files.Any(c => c.Index != '?'))
            throw new ArgumentException(Strings.OnlyUntrackedFilesCanBeIgnored);
        var path = files[0].Path;
        var dir = IgnoreLiteral(path[..(path.LastIndexOf('/') + 1)]);
        var ext = IgnoreLiteral(Path.GetExtension(path));
        return scope switch
        {
            IgnoreScope.Files => files.Select(c => "/" + IgnoreLiteral(c.Path)).Distinct().ToArray(),
            IgnoreScope.Folder when dir != "" && files.Length == 1 => ["/" + dir],
            IgnoreScope.Extension when ext != "" && files.Length == 1 => ["*" + ext],
            IgnoreScope.ExtensionInFolder when ext != "" && files.Length == 1 => ["/" + dir + "*" + ext],
            _ => throw new ArgumentException(Strings.CannotCreateAnIgnoreRuleForThis),
        };
    }

    public async Task AddIgnored(Change[] files, IgnoreScope scope, CancellationToken ct = default)
    {
        await VerifyFiles(files, ct);
        var rules = IgnoreRules(files, scope);
        await AppendIgnoreRules(CheckedFile(".gitignore"), rules, ct);
    }

    static async Task AppendIgnoreRules(string path, string[] rules, CancellationToken ct)
    {
        var utf8 = new UTF8Encoding(false, true);
        await using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        if (stream.Length > 4_194_304)
            throw new InvalidOperationException(Strings.IsTooLargeEditItManually(Path.GetFileName(path)));
        var bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes, ct);
        var old = utf8.GetString(bytes);
        if (old.Contains('\0'))
            throw new InvalidOperationException(Strings.SaveAsUTF8First(Path.GetFileName(path)));
        var ending = old.Contains("\r\n") ? "\r\n" : "\n";
        var last = old.TrimStart('\uFEFF').TrimEnd('\r', '\n').Split('\n').Select(x => x.TrimEnd('\r')).TakeLast(rules.Length);
        if (last.SequenceEqual(rules))
            return;
        var prefix = old.Length > 0 && !old.EndsWith('\n') ? ending : "";
        await stream.WriteAsync(utf8.GetBytes(prefix + string.Join(ending, rules) + ending), ct);
    }

    public async Task<string[]> AssumedFiles(CancellationToken ct = default)
    {
        var entries = (await Run(["ls-files", "-v", "-z"], ct: ct)).Require().Split('\0');
        return entries.Where(s => s.Length > 2 && char.IsAsciiLetterLower(s[0])).Select(s => s[2..]).ToArray();
    }

    public async Task SetAssumed(string[] files, bool hide, CancellationToken ct = default)
    {
        if (files.Length == 0)
            throw new ArgumentException(Strings.SelectAFile);
        foreach (var name in files)
            WorkPath(name);
        var actual = hide
            ? ParseStatus((await Run(["status", "--porcelain=v1", "-z", "--untracked-files=no"], ct: ct)).Require())
                .Where(c => c is { Index: ' ', Tree: 'M' })
                .Select(c => c.Path)
                .ToHashSet()
            : (await AssumedFiles(ct)).ToHashSet();
        if (files.Any(f => !actual.Contains(f)))
            throw new InvalidOperationException(Strings.FileStatusChangedRefresh);
        (await Run(["update-index", hide ? "--assume-unchanged" : "--no-assume-unchanged", "-z", "--stdin"], PathsInput(files), ct)).Require();
    }

    // Incremental output omits the source text, even if the requested line is several MiB.
    public async Task<Dictionary<int, BlameLine>> BlameEditorLines(string path, int first, int last, string? draft = null, CancellationToken ct = default)
    {
        CheckedFile(path);
        if (first < 1 || last < first || last - first > 64)
            throw new ArgumentOutOfRangeException(nameof(first));
        string[] contents = draft == null ? [] : ["--contents", "-"];
        var result = await Run(
            ["blame", "--incremental", "--encoding=UTF-8", "-L", $"{first},{last}", .. contents, "--", path],
            stdin: draft,
            ct: ct,
            log: false,
            background: true
        );
        if (result.Code != 0 || string.IsNullOrWhiteSpace(result.Output))
            return [];
        // Git emits runs out of order and supplies the metadata only once per commit.
        Dictionary<int, BlameLine> rows = [];
        Dictionary<string, BlameLine> commits = [];
        var lines = result.Require().Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var header = lines[i].Split(' ');
            if (header.Length != 4 || !int.TryParse(header[2], out var start) || !int.TryParse(header[3], out var count))
                continue;
            var id = CommitId(header[0]);
            var begin = ++i;
            while (i < lines.Length && !lines[i].StartsWith("filename ", StringComparison.Ordinal))
                i++;
            if (!commits.TryGetValue(id, out var row))
            {
                string Field(string key)
                {
                    for (var j = begin; j < i; j++)
                        if (lines[j].StartsWith(key, StringComparison.Ordinal))
                            return lines[j][key.Length..].TrimEnd('\r');
                    return "";
                }
                DateTimeOffset? time = long.TryParse(Field("author-time "), out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime() : null;
                commits[id] = row = new(id, Field("author "), time?.ToString("yyyy-MM-dd") ?? "", start, "", Field("author-mail ").Trim('<', '>'), time, Field("summary "));
            }
            for (var n = Math.Max(first, start); n <= last && n < start + count; n++)
                rows[n] = row with { Number = n };
        }
        return rows;
    }

    public async Task<BlameLine[]> BlameAt(string head, string path, CancellationToken ct = default)
    {
        WorkPath(path);
        var raw = (await Run(["blame", "--porcelain", "--encoding=UTF-8", CommitId(head), "--", path], ct: ct)).Require();
        if (raw.Contains('\0'))
            throw new InvalidOperationException(Strings.BlameIsUnavailableForBinaryFiles);
        var authors = new Dictionary<string, string>();
        var mails = new Dictionary<string, string>();
        var dates = new Dictionary<string, string>();
        var times = new Dictionary<string, DateTimeOffset>();
        var summaries = new Dictionary<string, string>();
        var rows = new List<BlameLine>();
        var id = "";
        var number = 0;
        foreach (var line in raw.Split('\n'))
        {
            if (line.StartsWith('\t'))
            {
                DateTimeOffset? when = times.TryGetValue(id, out var ts) ? ts : null;
                rows.Add(
                    new(
                        id,
                        authors.GetValueOrDefault(id, ""),
                        dates.GetValueOrDefault(id, ""),
                        number,
                        line[1..].TrimEnd('\r'),
                        mails.GetValueOrDefault(id, ""),
                        when,
                        summaries.GetValueOrDefault(id, "")
                    )
                );
            }
            else if (line.StartsWith("author "))
                authors[id] = line[7..].TrimEnd('\r');
            else if (line.StartsWith("author-mail "))
                mails[id] = line[12..].Trim('\r', ' ', '<', '>');
            else if (line.StartsWith("author-time ") && long.TryParse(line[12..].Trim(), out var at))
            {
                var local = DateTimeOffset.FromUnixTimeSeconds(at).ToLocalTime();
                times[id] = local;
                dates[id] = local.ToString("yyyy-MM-dd");
            }
            else if (line.StartsWith("summary "))
                summaries[id] = line[8..].TrimEnd('\r');
            else if (line.Length > head.Length && line[head.Length] == ' ' && char.IsAsciiHexDigit(line[0]))
            {
                var parts = line.Split(' ');
                if (parts.Length >= 3 && parts[0].Length == head.Length && int.TryParse(parts[2], out var n))
                {
                    id = CommitId(parts[0]);
                    number = n;
                }
            }
        }
        return [.. rows];
    }

    public async Task<FileTools> ReadFileTools() => (await ReadConfiguration(default)).Tools;

    public async Task ExternalFileTool(Change file, bool staged, string tool, CancellationToken ct = default)
    {
        await VerifyFiles([file], ct);
        var tools = await ReadFileTools();
        if (string.IsNullOrWhiteSpace(tool) || tool != (file.Conflict ? tools.Merge : tools.Diff))
            throw new InvalidOperationException(Strings.CheckGitSDiffToolOrMerge);
        string[] opts =
            file.Conflict ? []
            : staged ? ["--cached"]
            : [];
        (await Run([file.Conflict ? "mergetool" : "difftool", "--no-prompt", "--tool=" + tool, .. opts, "--", .. WorkBatches([file], staged).Single()], ct: ct)).Require();
    }

    public async Task TrackLfs(Change file, bool extension, CancellationToken ct = default)
    {
        await VerifyFiles([file], ct);
        CheckedFile(".gitattributes");
        CheckedFile(file.Path);
        var ext = Path.GetExtension(file.Path);
        if (extension && (ext.Length < 2 || ext.Any(c => !char.IsLetterOrDigit(c) && c is not ('.' or '_' or '-'))))
            throw new ArgumentException(Strings.ThisExtensionCannotFormAWildcardRule);
        string[] args = extension ? ["--", "*" + ext] : ["--filename", "--", file.Path];
        (await Run(["lfs", "track", .. args], ct: ct)).Require();
    }

    public async Task LockLfs(Change file, string remote, bool unlock, CancellationToken ct = default)
    {
        await VerifyFiles([file], ct);
        if (!Lines(await Git("remote")).Contains(remote))
            throw new ArgumentException(Strings.ChooseAValidRemote);
        (await Run(["lfs", unlock ? "unlock" : "lock", "--remote=" + remote, "--", file.Path], ct: ct)).Require();
    }
}
