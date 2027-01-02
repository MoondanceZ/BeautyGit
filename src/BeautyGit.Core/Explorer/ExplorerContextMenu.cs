using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
    public static string CloneLabel => Strings.CloneWithBeautyGit;
    public static string OpenLabel => Strings.OpenWithBeautyGit;
    const string OpenStateId = "{BC8F5F5C-B971-4A09-95EE-6E67336DC423}";
    const string OpenStateDll = "BeautyGit.OpenState.dll";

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
        if (!menu.Active)
        {
            ClearAll(root);
            DeleteTree($@"{root}\CLSID\{OpenStateId}");
            return;
        }

        if (string.IsNullOrWhiteSpace(executablePath))
            throw new InvalidOperationException(Strings.CannotLocateTheBeautyGitExecutable);
        var exe = Path.GetFullPath(executablePath.Trim().Trim('"'));
        var icon = exe + ",0";
        var cascade = menu.Submenu && menu.ShowOpen && menu.ShowClone;
        if (menu.ShowOpen)
            RegisterOpenState(root);
        else
            DeleteTree($@"{root}\CLSID\{OpenStateId}");
        ClearAll(root);

        foreach (var (context, arg) in Contexts)
        {
            var basePath = $@"{root}\{context}";
            if (cascade)
            {
                var parent = $@"{basePath}\{SubmenuKeyName}";
                SetString(parent, "MUIVerb", "BeautyGit");
                SetString(parent, "Icon", icon);
                SetString(parent, "SubCommands", "");

                WriteOpenCommand($@"{parent}\shell\01_Open", icon, BuildCommand(exe, "open", arg), true);
                WriteSubCommand($@"{parent}\shell\02_Clone", CloneLabel, icon, BuildCommand(exe, "clone", arg));
            }
            else
            {
                if (menu.ShowOpen)
                    WriteOpenCommand($@"{basePath}\{OpenKeyName}", icon, BuildCommand(exe, "open", arg), false);
                if (menu.ShowClone)
                    WriteFlatCommand($@"{basePath}\{CloneKeyName}", CloneLabel, icon, BuildCommand(exe, "clone", arg));
            }
        }
    }

    // Explorer can keep a previous DLL mapped until it exits. Give each build
    // its own file and publish it atomically before pointing the shell at it.
    static void RegisterOpenState(string root)
    {
        using var stream = typeof(ExplorerContextMenu).Assembly.GetManifestResourceStream(OpenStateDll) ?? throw new IOException(Strings.FileExplorerMenuComponentMissing);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var hash = SHA256.HashData(bytes);
        var basePath = root == DefaultClassesRoot ? Path.GetDirectoryName(Preferences.DataPath)! : Path.GetTempPath();
        var folder = Path.Combine(basePath, "BeautyGit.Shell", Convert.ToHexString(hash));
        var dll = Path.Combine(folder, OpenStateDll);
        if (!File.Exists(dll) || !SHA256.HashData(File.ReadAllBytes(dll)).AsSpan().SequenceEqual(hash))
        {
            Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder, Path.GetRandomFileName());
            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, dll, true);
            }
            finally
            {
                File.Delete(temp);
            }
        }
        var server = $@"{root}\CLSID\{OpenStateId}\InprocServer32";
        if (GetString(server, null) != dll || GetString(server, "ThreadingModel") != "Apartment")
        {
            SetString(server, "ThreadingModel", "Apartment");
            SetString(server, null, dll);
        }
    }

    static void SetOpenState(string path)
    {
        SetString(path, "CommandStateHandler", OpenStateId);
        SetString(path, "CommandStateSync", "");
    }

    static void WriteOpenCommand(string path, string icon, string command, bool submenu)
    {
        SetOpenState(path);
        if (!submenu)
            SetString(path, null, OpenLabel);
        WriteSubCommand(path, OpenLabel, icon, command);
    }

    public static void UpgradeCommands(string executablePath, string? classesRoot = null)
    {
        if (!OperatingSystem.IsWindows())
            return;
        var root = EffectiveRoot(classesRoot);
        var registered = false;
        foreach (var (context, arg) in Contexts)
        {
            var parent = $@"{root}\{context}";
            var submenu = KeyExists($@"{parent}\{SubmenuKeyName}");
            var open = submenu ? $@"{parent}\{SubmenuKeyName}\shell\01_Open" : $@"{parent}\{OpenKeyName}";
            var clone = submenu ? $@"{parent}\{SubmenuKeyName}\shell\02_Clone" : $@"{parent}\{CloneKeyName}";
            bool Owned(string path, string verb) => string.Equals(GetString($@"{path}\command", null), BuildCommand(executablePath, verb, arg), StringComparison.OrdinalIgnoreCase);
            if (Owned(open, "open"))
            {
                if (!registered)
                {
                    RegisterOpenState(root);
                    registered = true;
                }
                if (GetString(open, "CommandStateHandler") != OpenStateId || GetString(open, "CommandStateSync") == null)
                    SetOpenState(open);
                if (GetString(open, "MUIVerb") != OpenLabel)
                {
                    if (!submenu)
                        SetString(open, null, OpenLabel);
                    SetString(open, "MUIVerb", OpenLabel);
                }
            }
            if (GetString(clone, "MUIVerb") != CloneLabel && Owned(clone, "clone"))
            {
                if (!submenu)
                    SetString(clone, null, CloneLabel);
                SetString(clone, "MUIVerb", CloneLabel);
            }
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

    public static string? FindGitCheckoutRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return null;
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
        {
            if (string.Equals(dir.Name, ".git", StringComparison.OrdinalIgnoreCase))
                return null;
            if (IsCheckoutDirectory(dir.FullName))
                return dir.FullName;
        }
        return null;
    }

    static bool IsCheckoutDirectory(string directory)
    {
        var marker = Path.Combine(directory, ".git");
        if (Directory.Exists(marker))
            return File.Exists(Path.Combine(marker, "HEAD"));
        if (!File.Exists(marker))
            return false;
        try
        {
            using var stream = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> prefix = stackalloc byte[8];
            return stream.Read(prefix) == prefix.Length && prefix.SequenceEqual("gitdir: "u8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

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
            throw new IOException(Strings.CannotRegisterContextMenuError(create));
        try
        {
            var data = Encoding.Unicode.GetBytes(value + '\0');
            var write = RegSetValueExW(handle, valueName, 0, RegSz, data, (uint)data.Length);
            if (write != ErrorSuccess)
                throw new IOException(Strings.CannotUpdateContextMenuError(write));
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
            throw new IOException(Strings.CannotRemoveContextMenuError(result));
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
