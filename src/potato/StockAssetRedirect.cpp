#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstring>
#include <cwchar>

namespace {
using CreateFileWide = decltype(&CreateFileW);
using GetAttributes = decltype(&GetFileAttributesW);
using GetAttributesEx = decltype(&GetFileAttributesExW);
CreateFileWide openOriginal = nullptr;
GetAttributes attributesOriginal = nullptr;
GetAttributesEx attributesExOriginal = nullptr;
LONG active = 0;
const DWORD PathCapacity = 32768;

struct Route {
    LPCWSTR leaf;
    wchar_t source[PathCapacity];
    wchar_t overlay[PathCapacity];
    LONG redirects;
};
Route scene{L"sharedassets9.assets"};
Route swirl{L"koe_potato_jool_rgb8.resS"};
Route atlas{L"sharedassets0.assets"};
LONG atlasActive = 0;
Route visual[24]{};
LONG visualCount = 0;

Route* Lookup(LPCWSTR path) {
    if (!path || !InterlockedCompareExchange(&active, 0, 0)) return nullptr;
    const wchar_t* leaf = path;
    for (const wchar_t* cursor = path; *cursor; ++cursor)
        if (*cursor == L'\\' || *cursor == L'/') leaf = cursor + 1;
    Route* route = nullptr;
    if (_wcsicmp(leaf, scene.leaf) == 0) route = &scene;
    else if (_wcsicmp(leaf, swirl.leaf) == 0) route = &swirl;
    else if (InterlockedCompareExchange(&atlasActive, 0, 0) && _wcsicmp(leaf, atlas.leaf) == 0) route = &atlas;
    else {
        const LONG count = InterlockedCompareExchange(&visualCount, 0, 0);
        for (LONG i = 0; i < count; ++i) {
            if (_wcsicmp(leaf, visual[i].leaf) == 0) {
                route = &visual[i];
                break;
            }
        }
    }
    if (!route) return nullptr;
    wchar_t qualified[PathCapacity];
    DWORD size = GetFullPathNameW(path, PathCapacity, qualified, nullptr);
    return size != 0 && size < PathCapacity && _wcsicmp(qualified, route->source) == 0 ? route : nullptr;
}

HANDLE WINAPI RedirectAsset(
    LPCWSTR name, DWORD access, DWORD share, LPSECURITY_ATTRIBUTES security,
    DWORD disposition, DWORD attributes, HANDLE templateFile
) {
    const DWORD mutate = GENERIC_WRITE | GENERIC_ALL | DELETE | FILE_WRITE_DATA
        | FILE_APPEND_DATA | FILE_WRITE_EA | FILE_WRITE_ATTRIBUTES;
    if (disposition == OPEN_EXISTING && !(access & mutate) && !(attributes & FILE_FLAG_DELETE_ON_CLOSE)) {
        if (auto* route = Lookup(name)) {
            HANDLE file = openOriginal(route->overlay, access, share, security, disposition, attributes, templateFile);
            if (file != INVALID_HANDLE_VALUE) {
                InterlockedIncrement(&route->redirects);
                return file;
            }
        }
    }
    return openOriginal(name, access, share, security, disposition, attributes, templateFile);
}

DWORD WINAPI RedirectAttributes(LPCWSTR name) {
    auto* route = Lookup(name);
    return attributesOriginal(route ? route->overlay : name);
}

BOOL WINAPI RedirectAttributesEx(LPCWSTR name, GET_FILEEX_INFO_LEVELS level, LPVOID data) {
    auto* route = Lookup(name);
    return attributesExOriginal(route ? route->overlay : name, level, data);
}

void** FindUnityFileImport(const char* function) {
    auto* player = reinterpret_cast<unsigned char*>(GetModuleHandleW(L"UnityPlayer.dll"));
    if (!player) return nullptr;
    const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(player);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return nullptr;
    const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS64*>(player + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE || nt->OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR64_MAGIC)
        return nullptr;
    const IMAGE_DATA_DIRECTORY imports = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    if (!imports.VirtualAddress || !imports.Size) return nullptr;
    const auto* library = reinterpret_cast<const IMAGE_IMPORT_DESCRIPTOR*>(player + imports.VirtualAddress);
    for (; library->Name; ++library) {
        if (!library->OriginalFirstThunk || !library->FirstThunk) continue;
        const auto* symbols = reinterpret_cast<const IMAGE_THUNK_DATA64*>(player + library->OriginalFirstThunk);
        auto* slots = reinterpret_cast<IMAGE_THUNK_DATA64*>(player + library->FirstThunk);
        for (; symbols->u1.AddressOfData; ++symbols, ++slots) {
            if (IMAGE_SNAP_BY_ORDINAL64(symbols->u1.Ordinal)) continue;
            const auto* symbol = reinterpret_cast<const IMAGE_IMPORT_BY_NAME*>(player + symbols->u1.AddressOfData);
            if (std::strcmp(symbol->Name, function) == 0)
                return reinterpret_cast<void**>(&slots->u1.Function);
        }
    }
    return nullptr;
}

bool Install(void** slot, void* expected, void* replacement) {
    if (!slot || !expected || *slot != expected) return false;
    DWORD protect = 0;
    if (!VirtualProtect(slot, sizeof(*slot), PAGE_READWRITE, &protect)) return false;
    void* previous = InterlockedCompareExchangePointer(slot, replacement, expected);
    DWORD ignored = 0;
    VirtualProtect(slot, sizeof(*slot), protect, &ignored);
    return previous == expected;
}

bool Configure(Route& route, LPCWSTR original, LPCWSTR overlay) {
    if (!original || !overlay) return false;
    DWORD sourceLen = GetFullPathNameW(original, PathCapacity, route.source, nullptr);
    DWORD overlayLen = GetFullPathNameW(overlay, PathCapacity, route.overlay, nullptr);
    if (!sourceLen || sourceLen >= PathCapacity || !overlayLen || overlayLen >= PathCapacity) return false;
    DWORD attrs = GetFileAttributesW(route.overlay);
    return attrs != INVALID_FILE_ATTRIBUTES && !(attrs & FILE_ATTRIBUTE_DIRECTORY)
        && _wcsicmp(route.source, route.overlay) != 0;
}
}

extern "C" __declspec(dllexport) BOOL WINAPI KoeEnableSceneOverlay(
    LPCWSTR original, LPCWSTR overlay, LPCWSTR swirlAlias, LPCWSTR swirlFile
) {
    if (openOriginal || !Configure(scene, original, overlay) || !Configure(swirl, swirlAlias, swirlFile))
        return FALSE;
    HMODULE kernel = GetModuleHandleW(L"kernel32.dll");
    openOriginal = reinterpret_cast<CreateFileWide>(GetProcAddress(kernel, "CreateFileW"));
    attributesOriginal = reinterpret_cast<GetAttributes>(GetProcAddress(kernel, "GetFileAttributesW"));
    attributesExOriginal = reinterpret_cast<GetAttributesEx>(GetProcAddress(kernel, "GetFileAttributesExW"));
    void** attrSlot = FindUnityFileImport("GetFileAttributesW");
    void** exSlot = FindUnityFileImport("GetFileAttributesExW");
    void** createSlot = FindUnityFileImport("CreateFileW");
    const auto attr = reinterpret_cast<void*>(attributesOriginal);
    const auto attrEx = reinterpret_cast<void*>(attributesExOriginal);
    const auto create = reinterpret_cast<void*>(openOriginal);
    const auto attrHook = reinterpret_cast<void*>(RedirectAttributes);
    const auto attrExHook = reinterpret_cast<void*>(RedirectAttributesEx);
    if (!Install(attrSlot, attr, attrHook)) return FALSE;
    if (!Install(exSlot, attrEx, attrExHook)) {
        Install(attrSlot, attrHook, attr);
        return FALSE;
    }
    if (!Install(createSlot, create, reinterpret_cast<void*>(RedirectAsset))) {
        Install(exSlot, attrExHook, attrEx);
        Install(attrSlot, attrHook, attr);
        return FALSE;
    }
    InterlockedExchange(&active, 1);
    return TRUE;
}

extern "C" __declspec(dllexport) LONG WINAPI KoeMapOverlayRedirectCount() {
    return InterlockedCompareExchange(&scene.redirects, 0, 0);
}

extern "C" __declspec(dllexport) LONG WINAPI KoeSwirlRedirectCount() {
    return InterlockedCompareExchange(&swirl.redirects, 0, 0);
}

extern "C" __declspec(dllexport) BOOL WINAPI KoeEnableAtlasOverlay(LPCWSTR original, LPCWSTR projection) {
    if (InterlockedCompareExchange(&atlasActive, 0, 0) || !Configure(atlas, original, projection)) return FALSE;
    InterlockedExchange(&atlasActive, 1);
    return TRUE;
}

extern "C" __declspec(dllexport) LONG WINAPI KoeAtlasOverlayRedirectCount() {
    return InterlockedCompareExchange(&atlas.redirects, 0, 0);
}

extern "C" __declspec(dllexport) BOOL WINAPI KoeEnableVisualArchive(LPCWSTR original, LPCWSTR overlay) {
    LONG slot = InterlockedCompareExchange(&visualCount, 0, 0);
    if (!InterlockedCompareExchange(&active, 0, 0) ||
        slot >= static_cast<LONG>(sizeof(visual) / sizeof(visual[0])) ||
        !Configure(visual[slot], original, overlay)) return FALSE;
    const wchar_t* leaf = std::wcsrchr(visual[slot].source, L'\\');
    if (!leaf) return FALSE;
    visual[slot].leaf = leaf + 1;
    InterlockedExchange(&visualCount, slot + 1);
    return TRUE;
}
