#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <psapi.h>
#include <algorithm>
#include <cwchar>

namespace {
constexpr SIZE_T MiB = 1024 * 1024;
constexpr DWORD Batch = 4096;
PSAPI_WORKING_SET_EX_INFORMATION pageInfo[Batch];
LONG active = 0;

bool ShaderCacheFolder(wchar_t* path, DWORD capacity) {
    wchar_t local[32768];
    DWORD length = GetEnvironmentVariableW(L"LOCALAPPDATA", local, static_cast<DWORD>(sizeof(local) / sizeof(*local)));
    if (length < 4 || length >= sizeof(local) / sizeof(*local) || local[1] != L':' || local[2] != L'\\') return false;
    wchar_t drive[] = { local[0], L':', L'\0' };
    if (!QueryDosDeviceW(drive, path, capacity)) return false;
    constexpr wchar_t suffix[] = L"\\NVIDIA\\DXCache\\";
    size_t end = wcslen(path);
    if (end + length - 2 + sizeof(suffix) / sizeof(*suffix) > capacity) return false;
    wcscpy_s(path + end, capacity - end, local + 2);
    wcscat_s(path, capacity, suffix);
    return true;
}

bool IsMappedShaderCache(HANDLE process, void* base, const wchar_t* folder, size_t folderLength) {
    wchar_t file[32768];
    DWORD length = GetMappedFileNameW(process, base, file, static_cast<DWORD>(sizeof(file) / sizeof(*file)));
    if (length <= folderLength || length >= sizeof(file) / sizeof(*file)) return false;
    file[length] = L'\0';
    if (_wcsnicmp(file, folder, folderLength) != 0 || wcschr(file + folderLength, L'\\')) return false;
    const wchar_t* extension = wcsrchr(file + folderLength, L'.');
    return extension && _wcsicmp(extension, L".nvph") == 0;
}

bool IsEvictable(const PSAPI_WORKING_SET_EX_INFORMATION& page) {
    const auto flags = page.VirtualAttributes;
    return flags.Valid && flags.Shared && !flags.Locked && !flags.LargePage;
}

SIZE_T TrimResident(HANDLE process, BYTE* first, BYTE* end, DWORD pageSize, SIZE_T remaining) {
    SIZE_T evicted = 0;
    for (auto* cursor = end; cursor > first && remaining;) {
        const auto count = static_cast<DWORD>(std::min<SIZE_T>(Batch,
            std::min<SIZE_T>((cursor - first) / pageSize, remaining / pageSize)));
        if (!count) break;
        cursor -= count * pageSize;
        for (DWORD i = 0; i < count; ++i) pageInfo[i].VirtualAddress = cursor + i * pageSize;
        if (!QueryWorkingSetEx(process, pageInfo, count * sizeof(*pageInfo))) continue;

        for (DWORD i = 0; i < count;) {
            if (!IsEvictable(pageInfo[i])) { ++i; continue; }
            const DWORD start = i++;
            while (i < count && IsEvictable(pageInfo[i])) ++i;
            const SIZE_T bytes = (i - start) * pageSize;
            // Windows can evict unlocked working-set pages while retaining their file mapping.
            if (!VirtualUnlock(pageInfo[start].VirtualAddress, bytes) && GetLastError() == ERROR_NOT_LOCKED) {
                evicted += bytes;
                remaining -= bytes;
            }
        }
    }
    return evicted;
}

SIZE_T ReleaseShaderCachePages(UINT limitMiB) {
    wchar_t folder[32768];
    if (!ShaderCacheFolder(folder, static_cast<DWORD>(sizeof(folder) / sizeof(*folder)))) return 0;
    const size_t folderLength = wcslen(folder);
    SYSTEM_INFO system{};
    GetSystemInfo(&system);
    auto process = GetCurrentProcess();
    const SIZE_T goal = std::min(limitMiB, 160u) * MiB;
    SIZE_T evicted = 0;
    MEMORY_BASIC_INFORMATION region{};
    for (BYTE* address = nullptr; evicted < goal && VirtualQuery(address, &region, sizeof(region));) {
        auto* start = static_cast<BYTE*>(region.BaseAddress);
        auto* end = start + region.RegionSize;
        if (end <= address) break;
        address = end;
        if (region.Type != MEM_MAPPED || region.State != MEM_COMMIT || region.RegionSize < 8 * MiB ||
            (region.Protect != PAGE_READONLY && region.Protect != PAGE_READWRITE) ||
            !IsMappedShaderCache(process, start, folder, folderLength)) continue;
        evicted += TrimResident(process, start, end, system.dwPageSize, goal - evicted);
    }
    return evicted;
}
}

extern "C" __declspec(dllexport) ULONGLONG WINAPI KoeReleaseWarmShaderCachePages(UINT limitMiB) {
    if (!GetModuleHandleW(L"nvwgf2umx.dll") || InterlockedCompareExchange(&active, 1, 0) != 0) return 0;
    auto evicted = ReleaseShaderCachePages(limitMiB);
    InterlockedExchange(&active, 0);
    return evicted;
}
