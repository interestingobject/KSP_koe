#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <intrin.h>
#include <MinHook.h>
#include <atomic>
#include <filesystem>
#include <string>

namespace
{
    namespace fs = std::filesystem;
    using CreateDevice = decltype(&D3D11CreateDevice);
    using CreateSwapChain = decltype(&D3D11CreateDeviceAndSwapChain);
    using UnityMain = int (WINAPI*)(HINSTANCE, HINSTANCE, PWSTR, int);
    using UseFile = BOOL (*)(LPCWSTR);
    using Enable = BOOL (*)();
    using PrepareTextures = int (*)(ID3D11Device*, LPCWSTR, LPCWSTR, LPCWSTR, LPCWSTR);
    fs::path data;
    HMODULE unity;
    HMODULE shaderBank;
    PrepareTextures prepareTextures;
    CreateDevice originalDevice;
    CreateSwapChain originalSwapChain;
    std::atomic<bool> prepared;

    void Report(const wchar_t* line)
    {
        HANDLE log = CreateFileW((data / L"bootstrap.log").c_str(), FILE_APPEND_DATA,
            FILE_SHARE_READ, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (log == INVALID_HANDLE_VALUE) return;
        DWORD written = 0;
        WriteFile(log, line, static_cast<DWORD>(wcslen(line) * sizeof(wchar_t)), &written, nullptr);
        CloseHandle(log);
    }

    HMODULE OpenModule(const fs::path& path)
    {
        return LoadLibraryExW(path.c_str(), nullptr,
            LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    }

    template <class T>
    T Export(HMODULE module, const char* name)
    {
        return reinterpret_cast<T>(GetProcAddress(module, name));
    }

    bool CalledByUnity(void* address)
    {
        HMODULE caller = nullptr;
        return GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
            GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, static_cast<PCWSTR>(address), &caller) &&
            caller == unity;
    }

    void BindBeforeFirstUpload(ID3D11Device** device)
    {
        if (!device || !*device || prepared.exchange(true)) return;
        const auto install = Export<UseFile>(shaderBank, "InstallEpicShaderWorld");
        const auto cache = Export<Enable>(shaderBank, "UseLegendarySmallSceneFileCache");
        const auto mesh = Export<Enable>(shaderBank, "UseLegendaryEarlyMesh");
        const auto vertices = Export<UseFile>(shaderBank, "UseLegendaryVertexBank");
        const auto objects = Export<UseFile>(shaderBank, "UseLegendaryShaderObjectBank");
        if (!install || !install((data / L"ShaderWorld.raw").c_str()))
        {
            Report(L"Shader archive failed to bind\r\n");
            return;
        }
        bool ready = cache && cache() && mesh && mesh() &&
            vertices && vertices((data / L"vertices.tmp").c_str()) &&
            objects && objects((data / L"shader-objects.tmp").c_str());
        int textures = prepareTextures(*device, (data / L"stock-render-texture-catalog.tsv").c_str(),
            (data / L"boot-textures.tmp").c_str(), (data / L"stock-worker-texture-catalog.tsv").c_str(),
            (data / L"cold-textures.tsv").c_str());
        Report(ready && textures == 0 ? L"Legendary preboot ready\r\n"
            : L"Legendary preboot incomplete\r\n");
    }

    HRESULT WINAPI CreateDeviceHook(IDXGIAdapter* adapter, D3D_DRIVER_TYPE type, HMODULE software,
        UINT flags, const D3D_FEATURE_LEVEL* levels, UINT levelCount, UINT sdk,
        ID3D11Device** device, D3D_FEATURE_LEVEL* level, ID3D11DeviceContext** context)
    {
        const bool fromUnity = CalledByUnity(_ReturnAddress());
        const HRESULT result = originalDevice(adapter, type, software, flags, levels, levelCount,
            sdk, device, level, context);
        if (SUCCEEDED(result) && fromUnity) BindBeforeFirstUpload(device);
        return result;
    }

    HRESULT WINAPI CreateSwapChainHook(IDXGIAdapter* adapter, D3D_DRIVER_TYPE type, HMODULE software,
        UINT flags, const D3D_FEATURE_LEVEL* levels, UINT levelCount, UINT sdk,
        const DXGI_SWAP_CHAIN_DESC* desc, IDXGISwapChain** chain,
        ID3D11Device** device, D3D_FEATURE_LEVEL* level, ID3D11DeviceContext** context)
    {
        const bool fromUnity = CalledByUnity(_ReturnAddress());
        const HRESULT result = originalSwapChain(adapter, type, software, flags, levels, levelCount,
            sdk, desc, chain, device, level, context);
        if (SUCCEEDED(result) && fromUnity) BindBeforeFirstUpload(device);
        return result;
    }

    bool InstallLegendaryBoot()
    {
        wchar_t modulePath[32768];
        const DWORD length = GetEnvironmentVariableW(L"KOE_PREBOOT_SHADER_MODULE",
            modulePath, ARRAYSIZE(modulePath));
        if (!length || length >= ARRAYSIZE(modulePath)) return false;
        const auto shaderPath = fs::path(modulePath);
        if (!shaderPath.is_absolute() || shaderPath.filename() != L"KoeEpicShaderWorld.dll")
            return false;
        shaderBank = OpenModule(shaderPath);
        auto* textures = OpenModule(data / L"SoeTextureCacheD3D11.dll");
        if (!shaderBank || !textures) return false;
        prepareTextures = Export<PrepareTextures>(textures, "SoePrepareBootTextureCache");
        auto* dx = LoadLibraryExW(L"d3d11.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!prepareTextures || !dx || MH_Initialize() != MH_OK) return false;
        auto* create = reinterpret_cast<void*>(GetProcAddress(dx, "D3D11CreateDevice"));
        auto* swap = reinterpret_cast<void*>(GetProcAddress(dx, "D3D11CreateDeviceAndSwapChain"));
        if (create && swap &&
            MH_CreateHook(create, reinterpret_cast<void*>(CreateDeviceHook),
                reinterpret_cast<void**>(&originalDevice)) == MH_OK &&
            MH_CreateHook(swap, reinterpret_cast<void*>(CreateSwapChainHook),
                reinterpret_cast<void**>(&originalSwapChain)) == MH_OK &&
            MH_QueueEnableHook(create) == MH_OK && MH_QueueEnableHook(swap) == MH_OK &&
            MH_ApplyQueued() == MH_OK)
            return true;
        MH_Uninitialize();
        return false;
    }
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR arguments, int show)
{
    wchar_t exe[32768];
    const DWORD length = GetModuleFileNameW(nullptr, exe, ARRAYSIZE(exe));
    if (!length || length == ARRAYSIZE(exe)) return ERROR_INVALID_NAME;
    const auto root = fs::path(exe).parent_path();
    data = root / L"KOE-Boot";
    unity = OpenModule(root / L"UnityPlayer.dll");
    const auto main = unity ? Export<UnityMain>(unity, "UnityMain") : nullptr;
    if (!main) return ERROR_MOD_NOT_FOUND;
    if (fs::exists(data / L"legendary") && !InstallLegendaryBoot())
    {
        Report(L"Legendary preboot failed to initialize\r\n");
        MessageBoxW(nullptr, L"KOE could not initialize Legendary Potato. Check KOE-Boot/bootstrap.log.",
            L"Kerbal OverEngineering", MB_OK | MB_ICONERROR);
        return ERROR_INVALID_DATA;
    }
    return main(instance, previous, arguments, show);
}
