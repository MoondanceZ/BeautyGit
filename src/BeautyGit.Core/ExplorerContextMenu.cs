using System.Runtime.InteropServices;
using System.Text;

namespace BeautyGit.Core;

public sealed record ExplorerMenuPreferences(bool Enabled = false, bool Submenu = true, bool ShowOpen = true, bool ShowClone = true)
{
    public bool AnyAction => ShowOpen || ShowClone;
    public bool Active => Enabled && AnyAction;

    public ExplorerMenuPreferences Normalize() => Enabled && !AnyAction ? this with { Enabled = false } : this;
}

public enum ExplorerMenuState
{
    Disabled,
    Active,
    Outdated,
}

public sealed record ExplorerMenuStatus(ExplorerMenuState State, string? RegisteredExecutable, bool RegisteredSubmenu, bool RegisteredOpen, bool RegisteredClone);

public static class ExplorerContextMenu
{
    public const string DefaultClassesRoot = @"Software\Classes";
    public const string RootOverrideEnv = "BEAUTYGIT_EXPLORER_REG_ROOT";
    public const string SubmenuKeyName = "BeautyGit";
    public const string OpenKeyName = "BeautyGitOpen";
    public const string CloneKeyName = "BeautyGitClone";
    public const string CloneLabel = "使用 BeautyGit 克隆";

    static readonly (string Context, string Arg)[] Contexts = [(@"Directory\shell", "%1"), (@"Directory\Background\shell", "%V")];

    static readonly string[] ManagedKeys = [SubmenuKeyName, OpenKeyName, CloneKeyName];

    public static string EffectiveRoot(string? classesRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(classesRoot))
            return classesRoot.Trim().Trim('\\');
        var env = Environment.GetEnvironmentVariable(RootOverrideEnv);
        return string.IsNullOrWhiteSpace(env) ? DefaultClassesRoot : env.Trim().Trim('\\');
    }

    public static void Apply(ExplorerMenuPreferences preferences, string executablePath, string? classesRoot = null)
    {
        if (!OperatingSystem.IsWindows())
            return;
        var menu = preferences.Normalize();
        var root = EffectiveRoot(classesRoot);
        ClearAll(root);
        if (!menu.Active)
            return;

        if (string.IsNullOrWhiteSpace(executablePath))
            throw new InvalidOperationException("无法确定当前 BeautyGit 程序路径。");
        var exe = Path.GetFullPath(executablePath.Trim().Trim('"'));
        var icon = exe + ",0";
        var cascade = menu.Submenu && menu.ShowOpen && menu.ShowClone;

        foreach (var (context, arg) in Contexts)
        {
            var basePath = $@"{root}\{context}";
            if (cascade)
            {
                var parent = $@"{basePath}\{SubmenuKeyName}";
                SetString(parent, "MUIVerb", "BeautyGit");
                SetString(parent, "Icon", icon);
                SetString(parent, "SubCommands", "");

                WriteSubCommand($@"{parent}\shell\01_Open", "用 BeautyGit 打开", icon, BuildCommand(exe, "open", arg));
                WriteSubCommand($@"{parent}\shell\02_Clone", CloneLabel, icon, BuildCommand(exe, "clone", arg));
            }
            else
            {
                if (menu.ShowOpen)
                    WriteFlatCommand($@"{basePath}\{OpenKeyName}", "用 BeautyGit 打开", icon, BuildCommand(exe, "open", arg));
                if (menu.ShowClone)
                    WriteFlatCommand($@"{basePath}\{CloneKeyName}", CloneLabel, icon, BuildCommand(exe, "clone", arg));
            }
        }
    }

    public static void UpgradeCloneLabel(string executablePath, string? classesRoot = null)
    {
        if (!OperatingSystem.IsWindows())
            return;
        var root = EffectiveRoot(classesRoot);
        foreach (var (context, arg) in Contexts)
        foreach (var key in new[] { CloneKeyName, $@"{SubmenuKeyName}\shell\02_Clone" })
        {
            var path = $@"{root}\{context}\{key}";
            if (
                GetString(path, "MUIVerb") != "在此克隆仓库"
                || !string.Equals(GetString($@"{path}\command", null), BuildCommand(executablePath, "clone", arg), StringComparison.OrdinalIgnoreCase)
            )
                continue;
            if (key == CloneKeyName)
                SetString(path, null, CloneLabel);
            SetString(path, "MUIVerb", CloneLabel);
        }
    }

    public static ExplorerMenuStatus Inspect(string currentExecutablePath, string? classesRoot = null)
    {
        if (!OperatingSystem.IsWindows())
            return new(ExplorerMenuState.Disabled, null, false, false, false);

        var root = EffectiveRoot(classesRoot);
        var current = string.IsNullOrWhiteSpace(currentExecutablePath) ? "" : Path.GetFullPath(currentExecutablePath.Trim().Trim('"'));
        var folder = InspectContext($@"{root}\{Contexts[0].Context}");
        var background = InspectContext($@"{root}\{Contexts[1].Context}");

        if (!folder.AnyKey && !background.AnyKey)
            return new(ExplorerMenuState.Disabled, null, false, false, false);

        var exe = folder.FirstExecutable ?? background.FirstExecutable;
        var consistentShape =
            folder.Consistent
            && background.Consistent
            && folder.Submenu == background.Submenu
            && folder.HasOpen == background.HasOpen
            && folder.HasClone == background.HasClone
            && (folder.HasOpen || folder.HasClone);
        var allMatchCurrent = consistentShape && current.Length > 0 && folder.Executables.Concat(background.Executables).All(p => Projects.Paths.Equals(p, current));

        return new(allMatchCurrent ? ExplorerMenuState.Active : ExplorerMenuState.Outdated, exe, folder.Submenu, folder.HasOpen, folder.HasClone);
    }

    public static string? ParseCommandExecutable(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return null;
        var text = commandLine.Trim();
        string raw;
        if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            if (end <= 1)
                return null;
            raw = text[1..end];
        }
        else
        {
            var space = text.IndexOf(' ');
            raw = space > 0 ? text[..space] : text;
        }
        try
        {
            return Path.GetFullPath(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return raw;
        }
    }

    public static string BuildCommand(string exePath, string verb, string placeholder) => $"\"{exePath}\" {verb} \"{placeholder}\"";

    static void WriteSubCommand(string keyPath, string label, string icon, string command)
    {
        SetString(keyPath, "MUIVerb", label);
        SetString(keyPath, "Icon", icon);
        SetString($@"{keyPath}\command", null, command);
    }

    static void WriteFlatCommand(string keyPath, string label, string icon, string command)
    {
        SetString(keyPath, null, label);
        SetString(keyPath, "MUIVerb", label);
        SetString(keyPath, "Icon", icon);
        SetString($@"{keyPath}\command", null, command);
    }

    static void ClearAll(string root)
    {
        foreach (var (context, _) in Contexts)
        foreach (var name in ManagedKeys)
            DeleteTree($@"{root}\{context}\{name}");
    }

    sealed record ContextState(bool AnyKey, bool Consistent, bool Submenu, bool HasOpen, bool HasClone, List<string> Executables)
    {
        public string? FirstExecutable => Executables.FirstOrDefault();
    }

    static ContextState InspectContext(string basePath)
    {
        var hasSubmenu = KeyExists($@"{basePath}\{SubmenuKeyName}");
        var hasFlatOpen = KeyExists($@"{basePath}\{OpenKeyName}");
        var hasFlatClone = KeyExists($@"{basePath}\{CloneKeyName}");
        var anyKey = hasSubmenu || hasFlatOpen || hasFlatClone;
        if (!anyKey)
            return new(false, true, false, false, false, []);

        var executables = new List<string>();
        var consistent = !(hasSubmenu && (hasFlatOpen || hasFlatClone));
        var open = false;
        var clone = false;

        if (hasSubmenu)
        {
            if (ReadCommand($@"{basePath}\{SubmenuKeyName}\shell\01_Open\command") is { } openExe)
            {
                open = true;
                executables.Add(openExe);
            }
            if (ReadCommand($@"{basePath}\{SubmenuKeyName}\shell\02_Clone\command") is { } cloneExe)
            {
                clone = true;
                executables.Add(cloneExe);
            }
            if (!open || !clone)
                consistent = false;
        }
        if (hasFlatOpen)
        {
            if (ReadCommand($@"{basePath}\{OpenKeyName}\command") is { } openExe)
            {
                open = true;
                executables.Add(openExe);
            }
            else
                consistent = false;
        }
        if (hasFlatClone)
        {
            if (ReadCommand($@"{basePath}\{CloneKeyName}\command") is { } cloneExe)
            {
                clone = true;
                executables.Add(cloneExe);
            }
            else
                consistent = false;
        }

        return new(true, consistent, hasSubmenu, open, clone, executables);
    }

    static string? ReadCommand(string commandKeyPath) => ParseCommandExecutable(GetString(commandKeyPath, null));

    const uint KeyRead = 0x20019;
    const uint KeyWrite = 0x20006;
    const uint RegSz = 1;
    const uint RegExpandSz = 2;
    const int ErrorSuccess = 0;
    const int ErrorFileNotFound = 2;
    const int ErrorPathNotFound = 3;
    static readonly nint HkeyCurrentUser = unchecked((nint)0x80000001);

    static bool KeyExists(string subKey)
    {
        var result = RegOpenKeyExW(HkeyCurrentUser, subKey, 0, KeyRead, out var handle);
        if (result != ErrorSuccess)
            return false;
        RegCloseKey(handle);
        return true;
    }

    static string? GetString(string subKey, string? valueName)
    {
        if (RegOpenKeyExW(HkeyCurrentUser, subKey, 0, KeyRead, out var handle) != ErrorSuccess)
            return null;
        try
        {
            uint size = 0;
            if (RegQueryValueExW(handle, valueName, 0, out var type, null, ref size) != ErrorSuccess || size == 0)
                return null;
            if (type is not (RegSz or RegExpandSz))
                return null;
            var buffer = new byte[size];
            if (RegQueryValueExW(handle, valueName, 0, out _, buffer, ref size) != ErrorSuccess)
                return null;
            return Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
        }
        finally
        {
            RegCloseKey(handle);
        }
    }

    static void SetString(string subKey, string? valueName, string value)
    {
        var create = RegCreateKeyExW(HkeyCurrentUser, subKey, 0, null, 0, KeyWrite, 0, out var handle, out _);
        if (create != ErrorSuccess)
            throw new IOException($"无法写入系统右键菜单注册表（错误码 {create}）。");
        try
        {
            var data = Encoding.Unicode.GetBytes(value + '\0');
            var write = RegSetValueExW(handle, valueName, 0, RegSz, data, (uint)data.Length);
            if (write != ErrorSuccess)
                throw new IOException($"无法更新系统右键菜单值（错误码 {write}）。");
        }
        finally
        {
            RegCloseKey(handle);
        }
    }

    static void DeleteTree(string subKey)
    {
        var result = RegDeleteTreeW(HkeyCurrentUser, subKey);
        if (result is not (ErrorSuccess or ErrorFileNotFound or ErrorPathNotFound))
            throw new IOException($"无法清理系统右键菜单注册表（错误码 {result}）。");
    }

    public static void DeleteRootForTests(string root)
    {
        if (OperatingSystem.IsWindows())
            DeleteTree(root.Trim().Trim('\\'));
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int RegCreateKeyExW(
        nint hKey,
        string lpSubKey,
        uint reserved,
        string? lpClass,
        uint dwOptions,
        uint samDesired,
        nint lpSecurityAttributes,
        out nint phkResult,
        out uint lpdwDisposition
    );

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int RegOpenKeyExW(nint hKey, string lpSubKey, uint ulOptions, uint samDesired, out nint phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int RegQueryValueExW(nint hKey, string? lpValueName, nint lpReserved, out uint lpType, byte[]? lpData, ref uint lpcbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int RegSetValueExW(nint hKey, string? lpValueName, uint reserved, uint dwType, byte[] lpData, uint cbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int RegDeleteTreeW(nint hKey, string lpSubKey);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    static extern int RegCloseKey(nint hKey);
}
