using System.Text.Json;
using System.Text.Json.Serialization;

namespace BeautyGit.Core;

public sealed record UpdateReminder(string Tag, DateTimeOffset Until)
{
    public bool Hides(string tag, DateTimeOffset now) => Tag == tag && now < Until;
}

public sealed class Preferences
{
    public string UiLanguage
    {
        get;
        set => field = UiLocale.Normalize(value);
    } = UiLocale.SystemDefault;
    public string Theme
    {
        get;
        set => field = value is "浅色" or "深色" or "纯黑" or "跟随系统" ? value : "纯白";
    } = "纯白";
    public const string DefaultAccent = "#00A18B";
    public string Accent { get; set; } = DefaultAccent;
    public List<string> Recent { get; set; } = [];
    public TabSession? Session { get; set; }
    public List<ProjectGroup> Projects { get; set; } = [];
    public Dictionary<string, string> RepositoryNames { get; set; } = new(BeautyGit.Core.Projects.Paths);
    public List<string> Favorites { get; set; } = [];
    public Dictionary<string, List<string>> PinnedBranches { get; set; } = [];
    public Dictionary<string, DateTime> LastOpened { get; set; } = [];
    public bool HideProjects { get; set; }
    public bool AutoCheckUpdates { get; set; } = true;
    public UpdateReminder? UpdateReminder { get; set; }
    public int? SidebarWidth { get; set; }
    public int? ProjectsWidth { get; set; }
    public int? WorkFilesWidth { get; set; }
    public int? CommitEditorHeight { get; set; }
    public int? HistoryFilesWidth { get; set; }
    public int? TreeWidth { get; set; }
    public int? InspectorHeight { get; set; }
    public double? CommitMessageRatio { get; set; }
    public double? DiffSplitRatio { get; set; }
    public bool FullFileDiff { get; set; }
    public bool? ParallelDiff { get; set; }
    public bool ImageActualSize { get; set; }
    List<CommitTemplate>? templates;

    // Read full lists from legacy profiles. New profiles only persist edits and custom templates.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public List<CommitTemplate> Templates
    {
        get => templates ??= CommitTemplate.Defaults();
        set => templates = value;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public int Template { get; set; }
    TemplateSettings? savedTemplates;

    [JsonInclude]
    internal TemplateSettings CommitTemplates
    {
        get => TemplateSettings.Capture(Templates, Template);
        set => savedTemplates = value;
    }
    public int Provider { get; set; }
    public string ApiBase { get; set; } = "";
    public string Model { get; set; } = "";
    public string Codex { get; set; } = "codex";
    public string Agy { get; set; } = "agy";
    public string CodexModel { get; set; } = "";
    public string AgyModel { get; set; } = "";

    // Old profiles always saved 简体中文, even if the user never touched the field.
    // An explicit flag lets users pin that same language after upgrading.
    public string Language { get; set; } = "";
    bool? followUiLanguage;
    public bool FollowUiLanguage
    {
        get => followUiLanguage ?? (string.IsNullOrWhiteSpace(Language) || Language == "简体中文");
        set => followUiLanguage = value;
    }

    [JsonIgnore]
    public string CommitLanguage => FollowUiLanguage ? UiLocale.NativeName(UiLocale.Current) : Language.Trim();

    public bool Compact { get; set; }
    public bool ShowReviewMarks { get; set; }
    public CommitTimeFormat CommitTimeFormat { get; set; } = CommitTimeFormat.Relative;
    public FileSaveMode EditorSave { get; set; } = FileSaveMode.Delayed;
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    public bool Avatars { get; set; } = true;

    // Profiles predating the separate details switch used Avatars for both views.
    bool? detailAvatars;
    public bool DetailAvatars
    {
        get => detailAvatars ?? Avatars;
        set => detailAvatars = value;
    }
    public AvatarSource AvatarSource { get; set; } = AvatarSource.Default;
    public AvatarStyle AvatarStyle { get; set; }
    public string AvatarUrls { get; set; } = "";
    public int AvatarCacheDays { get; set; } = 13;
    public FontPreferences Fonts { get; set; } = new();
    public SyncPreferences Sync { get; set; } = new();
    public Dictionary<string, PullMode> RepositoryPullModes { get; set; } = new(BeautyGit.Core.Projects.Paths);
    public string GitPath { get; set; } = "";
    public string WorktreeDirectory { get; set; } = Repository.DefaultWorktreeDirectory;
    public bool IgnoreCrAtEol { get; set; }
    public ExplorerMenuPreferences ExplorerMenu { get; set; } = new();

    public PullMode? RepositoryPull(string? root) => root != null && RepositoryPullModes.TryGetValue(root, out var mode) ? mode : null;

    public PullMode PullFor(string? root) => RepositoryPull(root) ?? Sync.DefaultPull;

    public void SetRepositoryPull(string root, PullMode? mode)
    {
        if (mode is { } value && Enum.IsDefined(value))
            RepositoryPullModes[root] = value;
        else
            RepositoryPullModes.Remove(root);
    }

    // Only the preferences form's values are editable. Navigation and project state stay live.
    public Preferences SettingsDraft()
    {
        var draft = new Preferences();
        draft.ApplySettings(this);
        return draft;
    }

    // Publish the new values in memory only after the profile was replaced successfully.
    public void SaveSettings(Preferences draft, TabSession session, string? path = null)
    {
        var next = (Preferences)MemberwiseClone();
        next.Session = session;
        next.ApplySettings(draft);
        next.Save(path);
        ApplySettings(next);
        Session = session;
    }

    void ApplySettings(Preferences draft)
    {
        Shortcuts = new(draft.Shortcuts);
        UiLanguage = draft.UiLanguage;
        Theme = draft.Theme;
        Accent = draft.Accent;
        AutoCheckUpdates = draft.AutoCheckUpdates;
        Avatars = draft.Avatars;
        Fonts = draft.Fonts.Normalize();
        ShowReviewMarks = draft.ShowReviewMarks;
        CommitTimeFormat = draft.CommitTimeFormat;
        EditorSave = draft.EditorSave;
        DetailAvatars = draft.DetailAvatars;
        AvatarSource = draft.AvatarSource;
        AvatarStyle = draft.AvatarStyle;
        AvatarCacheDays = draft.AvatarCacheDays;
        AvatarUrls = draft.AvatarUrls;
        Sync = draft.Sync;
        GitPath = draft.GitPath;
        WorktreeDirectory = Repository.NormalizeWorktreeDirectory(draft.WorktreeDirectory);
        IgnoreCrAtEol = draft.IgnoreCrAtEol;
        ExplorerMenu = draft.ExplorerMenu.Normalize();
        RepositoryPullModes = new(draft.RepositoryPullModes, BeautyGit.Core.Projects.Paths);
        Provider = draft.Provider;
        Language = draft.Language;
        FollowUiLanguage = draft.FollowUiLanguage;
        ApiBase = draft.ApiBase;
        Model = draft.Model;
        Codex = draft.Codex;
        CodexModel = draft.CodexModel;
        Agy = draft.Agy;
        AgyModel = draft.AgyModel;
        Templates = [.. draft.Templates];
        Template = draft.Template;
    }

    public static string DataPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeautyGit", "settings.json");

    public static Preferences Load(string? path = null)
    {
        path ??= DataPath;
        if (!File.Exists(path))
            return new();
        var p = JsonSerializer.Deserialize(File.ReadAllText(path), ProfileJson.Default.Preferences) ?? new();
        p.Language ??= "";
        p.AvatarUrls ??= "";
        p.Shortcuts ??= [];
        if (!Enum.IsDefined(p.AvatarSource))
            p.AvatarSource = AvatarSource.Default;
        if (!Enum.IsDefined(p.AvatarStyle))
            p.AvatarStyle = AvatarStyle.Initials;
        if (!Enum.IsDefined(p.CommitTimeFormat))
            p.CommitTimeFormat = CommitTimeFormat.Relative;
        if (!Enum.IsDefined(p.EditorSave))
            p.EditorSave = FileSaveMode.Delayed;
        p.AvatarCacheDays = Math.Clamp(p.AvatarCacheDays, 1, 365);
        p.Fonts = p.Fonts?.Normalize() ?? new();
        p.Sync = p.Sync?.Normalize() ?? new();
        p.ExplorerMenu = p.ExplorerMenu?.Normalize() ?? new();
        p.WorktreeDirectory = Repository.NormalizeWorktreeDirectory(p.WorktreeDirectory);
        var overrides = p.RepositoryPullModes;
        p.RepositoryPullModes = new(BeautyGit.Core.Projects.Paths);
        if (overrides != null)
            foreach (var (root, mode) in overrides)
                if (!string.IsNullOrWhiteSpace(root))
                    p.SetRepositoryPull(root, mode);
        p.RepositoryNames = new(p.RepositoryNames, BeautyGit.Core.Projects.Paths);
        var settings = p.savedTemplates ?? TemplateSettings.ImportLegacy(p.templates ?? [], p.Template);
        (p.Templates, p.Template) = settings.Restore();
        p.savedTemplates = null;
        p.Provider = Math.Clamp(p.Provider, 0, 2);
        if (p.DiffSplitRatio is { } ratio)
            p.DiffSplitRatio = double.IsFinite(ratio) ? Math.Clamp(ratio, 0.15, 0.85) : null;
        return p;
    }

    public string Serialize() => JsonSerializer.Serialize(this, ProfileJson.Default.Preferences);

    public void Save(string? path = null) => Write(Serialize(), path);

    public static void Write(string json, string? path = null)
    {
        path ??= DataPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, true);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }
}

[System.Text.Json.Serialization.JsonSourceGenerationOptions(WriteIndented = true)]
[System.Text.Json.Serialization.JsonSerializable(typeof(Preferences))]
internal partial class ProfileJson : System.Text.Json.Serialization.JsonSerializerContext;
