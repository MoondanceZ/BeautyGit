#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <wrl.h>
#include <cwchar>
#include <string>

using namespace Microsoft::WRL;

static bool IsCheckout(const std::wstring& directory)
{
    std::wstring marker = directory;
    if (!marker.empty() && marker.back() != L'\\' && marker.back() != L'/')
        marker += L'\\';
    marker += L".git";
    const auto attrs = GetFileAttributesW(marker.c_str());
    if (attrs == INVALID_FILE_ATTRIBUTES)
        return false;
    if (attrs & FILE_ATTRIBUTE_DIRECTORY)
    {
        marker += L"\\HEAD";
        const auto head = GetFileAttributesW(marker.c_str());
        return head != INVALID_FILE_ATTRIBUTES && !(head & FILE_ATTRIBUTE_DIRECTORY);
    }
    if (attrs & (FILE_ATTRIBUTE_OFFLINE | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS))
        return false;
    HANDLE file = CreateFileW(marker.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                              nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
        return false;
    char prefix[8];
    DWORD count = 0;
    const bool valid = ReadFile(file, prefix, sizeof(prefix), &count, nullptr) && count == sizeof(prefix)
                       && memcmp(prefix, "gitdir: ", sizeof(prefix)) == 0;
    CloseHandle(file);
    return valid;
}

static bool IsLocalDrivePath(const std::wstring& path)
{
    size_t offset = 0;
    if (path.size() >= 4 && path.compare(0, 4, L"\\\\?\\") == 0)
    {
        if (path.size() >= 8 && _wcsnicmp(path.c_str() + 4, L"UNC\\", 4) == 0)
            return false;
        offset = 4;
    }
    if (path.size() < offset + 2 || path[offset + 1] != L':')
        return false;
    const wchar_t drive = path[offset];
    if (!((drive >= L'A' && drive <= L'Z') || (drive >= L'a' && drive <= L'z')))
        return false;
    wchar_t root[4] = { drive, L':', L'\\', L'\0' };
    const UINT type = GetDriveTypeW(root);
    return type == DRIVE_FIXED || type == DRIVE_REMOVABLE || type == DRIVE_RAMDISK;
}

static size_t RootLength(const std::wstring& path)
{
    size_t offset = 0;
    if (path.size() >= 4 && path.compare(0, 4, L"\\\\?\\") == 0)
    {
        if (path.size() >= 8 && _wcsnicmp(path.c_str() + 4, L"UNC\\", 4) == 0)
            return path.size();
        offset = 4;
    }
    if (path.size() >= offset + 2 && path[offset + 1] == L':')
        return (path.size() >= offset + 3 && (path[offset + 2] == L'\\' || path[offset + 2] == L'/'))
            ? offset + 3
            : offset + 2;
    return path.size();
}

// Explorer calls this synchronously. Never launch Git; on local drives walk up
// a bounded number of ancestors so subdirectories inside a repository or linked
// worktree also expose "Open with BeautyGit", while skipping .git internals and
// avoiding ancestor walks on network/UNC shares.
static bool IsInsideCheckout(PCWSTR directory)
{
    if (!directory || !directory[0])
        return false;

    std::wstring current(directory);
    const size_t rootLen = RootLength(current);
    while (current.size() > rootLen && (current.back() == L'\\' || current.back() == L'/'))
        current.pop_back();

    const bool walkAncestors = IsLocalDrivePath(current);
    constexpr int MaxDepth = 32;
    for (int depth = 0; depth <= MaxDepth; ++depth)
    {
        if (current.size() > rootLen)
        {
            const size_t sep = current.find_last_of(L"\\/");
            const wchar_t* leaf = (sep == std::wstring::npos) ? current.c_str() : current.c_str() + sep + 1;
            if (_wcsicmp(leaf, L".git") == 0)
                return false;
        }

        if (IsCheckout(current))
            return true;

        if (!walkAncestors || current.size() <= rootLen)
            return false;

        const size_t sep = current.find_last_of(L"\\/");
        if (sep == std::wstring::npos || sep < rootLen)
        {
            if (current.size() > rootLen)
                current.resize(rootLen);
            else
                return false;
        }
        else if (sep + 1 == rootLen)
        {
            current.resize(rootLen);
        }
        else
        {
            current.resize(sep);
        }
    }
    return false;
}

class __declspec(uuid("BC8F5F5C-B971-4A09-95EE-6E67336DC423")) OpenState final
    : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommandState, IObjectWithSite>
{
    ComPtr<IUnknown> site;

public:
    IFACEMETHODIMP SetSite(IUnknown* newSite) override
    {
        site = newSite;
        return S_OK;
    }

    IFACEMETHODIMP GetSite(REFIID iid, void** result) override
    {
        if (!result)
            return E_POINTER;
        *result = nullptr;
        return site ? site.CopyTo(iid, result) : E_FAIL;
    }

    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
    {
        if (!state)
            return E_POINTER;
        *state = ECS_HIDDEN;
        ComPtr<IShellItem> folder;
        DWORD count = 0;
        if (items && FAILED(items->GetCount(&count)))
            return S_OK;
        if (count == 1)
            items->GetItemAt(0, &folder);
        else if (count == 0 && site)
        {
            // A background click may provide a folder view without a selection.
            ComPtr<IFolderView> view;
            if (SUCCEEDED(IUnknown_QueryService(site.Get(), SID_SFolderView, IID_PPV_ARGS(&view))))
                view->GetFolder(IID_PPV_ARGS(&folder));
        }
        PWSTR path = nullptr;
        if (folder && SUCCEEDED(folder->GetDisplayName(SIGDN_FILESYSPATH, &path)))
        {
            try
            {
                if (IsInsideCheckout(path))
                    *state = ECS_ENABLED;
            }
            catch (...) { /* Leave the verb hidden on allocation failure. */ }
            CoTaskMemFree(path);
        }
        return S_OK;
    }
};

CoCreatableClass(OpenState);

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** result)
{
    return Module<InProc>::Create().GetClassObject(clsid, iid, result);
}

STDAPI DllCanUnloadNow()
{
    return Module<InProc>::Create().Terminate() ? S_OK : S_FALSE;
}
