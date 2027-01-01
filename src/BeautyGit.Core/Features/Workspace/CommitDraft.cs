using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BeautyGit.Core;

public sealed record CommitDraft(string Title, string Body)
{
    public static readonly CommitDraft Empty = new("", "");
    public string Message => Body.Length == 0 ? Title : Title + "\n\n" + Body;

    public static CommitDraft FromMessage(string message)
    {
        // Retain the existing on-disk layout only where it round-trips exactly.
        // A single Enter or a trailing blank line is part of the editor text.
        var text = message.Replace("\r\n", "\n");
        var separator = text.IndexOf("\n\n", StringComparison.Ordinal);
        return separator < 0 || separator + 2 == text.Length ? new(text, "") : new(text[..separator], text[(separator + 2)..]);
    }
}

[JsonSerializable(typeof(CommitDraft))]
internal partial class DraftJson : JsonSerializerContext;

// Independent files prevent two running windows editing different repositories
// from overwriting each other's drafts when they save their preferences.
public sealed class CommitDraftStore(string settingsPath)
{
    readonly string directory = Path.GetFullPath(settingsPath) + ".drafts";

    string DraftPath(string root)
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (OperatingSystem.IsWindows())
            key = key.ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(directory, id + ".json");
    }

    public CommitDraft Read(string root)
    {
        var path = DraftPath(root);
        try
        {
            var draft = JsonSerializer.Deserialize(File.ReadAllText(path), DraftJson.Default.CommitDraft);
            return draft is { Title: not null, Body: not null } ? draft : throw new InvalidDataException(Strings.InvalidDraftFormat);
        }
        catch (FileNotFoundException)
        {
            return CommitDraft.Empty;
        }
        catch (DirectoryNotFoundException)
        {
            return CommitDraft.Empty;
        }
    }

    public void Write(string root, CommitDraft draft)
    {
        var path = DraftPath(root);
        if (draft == CommitDraft.Empty)
        {
            if (Directory.Exists(directory))
                File.Delete(path);
            return;
        }
        Directory.CreateDirectory(directory);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(draft, DraftJson.Default.CommitDraft));
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}
