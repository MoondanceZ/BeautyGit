#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <wrl.h>
#include <string>

using namespace Microsoft::WRL;

// Explorer calls this synchronously. Only inspect the selected directory, never
// walk ancestors or launch Git. Linked worktrees use a gitfile instead of a folder.
static bool IsCheckout(PCWSTR directory)
{
    std::wstring marker(directory);
    marker += L"\\.git";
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
                if (IsCheckout(path))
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
