namespace BeautyGit.Core;

public sealed record FileDelta(string Path, string? Previous, char Status, int Added, int Deleted, bool Binary);

public sealed record CommitDetail(string Body, FileDelta[] Files)
{
    public int Added { get; } = Files.Sum(f => f.Added);
    public int Deleted { get; } = Files.Sum(f => f.Deleted);

    public static CommitDetail Parse(string output) => Parse(output.AsSpan());

    internal static CommitDetail Parse(ReadOnlySpan<char> output)
    {
        var end = output.IndexOf('\0');
        if (end < 0)
            return new(output.TrimEnd("\n\r").ToString(), []);
        return ParseChanges(output[(end + 1)..], output[..end].TrimEnd("\n\r").ToString());
    }

    // --raw --numstat -z emits the status records first. Reuse those paths
    // when reading statistics, even for names containing tabs and newlines.
    internal static CommitDetail ParseChanges(ReadOnlySpan<char> output, string body = "")
    {
        static ReadOnlySpan<char> Read(ref ReadOnlySpan<char> rest)
        {
            if (rest.IsEmpty)
                throw new InvalidDataException(Strings.IncompleteCommitFileInformation);
            var end = rest.IndexOf('\0');
            if (end < 0)
                end = rest.Length;
            var value = rest[..end];
            rest = end == rest.Length ? default : rest[(end + 1)..];
            return value;
        }
        var status = new Dictionary<string, (char Type, string? From)>(StringComparer.Ordinal);
        var paths = status.GetAlternateLookup<ReadOnlySpan<char>>();
        var changes = new List<FileDelta>();
        Span<Range> fields = stackalloc Range[3];
        while (!output.IsEmpty)
        {
            var record = Read(ref output).TrimStart("\n\r");
            if (record.IsEmpty)
                continue;
            if (record[0] == ':')
            {
                var start = record.LastIndexOf(' ') + 1;
                if (start == 0 || start == record.Length)
                    throw new InvalidDataException(Strings.IncompleteCommitFileInformation);
                var kind = record[start];
                var previous = kind is 'R' or 'C' ? Read(ref output).ToString() : null;
                status[Read(ref output).ToString()] = (kind, previous);
                continue;
            }
            if (record.Split(fields, '\t') != 3)
                throw new InvalidDataException(Strings.CannotReadCommitFileStatistics);
            var name = record[fields[2]];
            if (name.IsEmpty)
            {
                Read(ref output);
                name = Read(ref output);
            }
            if (!paths.TryGetValue(name, out var path, out var meta))
                throw new InvalidDataException(Strings.IncompleteCommitFileInformation);
            var added = record[fields[0]];
            var deleted = record[fields[1]];
            var binary = added.SequenceEqual("-") || deleted.SequenceEqual("-");
            changes.Add(new(path, meta.From, meta.Type, binary ? 0 : int.Parse(added), binary ? 0 : int.Parse(deleted), binary));
        }
        return new(body, changes.ToArray());
    }
}
