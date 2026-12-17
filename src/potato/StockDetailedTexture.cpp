#define WIN32_LEAN_AND_MEAN
#include <d3d11.h>
#include <dxgi1_3.h>
#include <wrl/client.h>
#include <array>

using Microsoft::WRL::ComPtr;

extern "C" __declspec(dllexport) HRESULT WINAPI KoeTrimStockSceneDevice(ID3D11Resource* reference)
{
    if (!reference) return E_INVALIDARG;
    ComPtr<ID3D11Device> device;
    reference->GetDevice(&device);
    if (!device) return E_FAIL;
    ComPtr<IDXGIDevice3> dxgi;
    const HRESULT status = device.As(&dxgi);
    if (FAILED(status)) return status;
    dxgi->Trim();
    return S_OK;
}

static ID3D11Texture2D* CreateDetailedTexture(
    ID3D11Resource* reference, const BYTE* bytes, UINT length, UINT width, UINT height,
    UINT levels, UINT blockBytes, DXGI_FORMAT format
) {
    if (!reference || !bytes || !width || !height || width > 4096 || height > 4096 ||
        width % 4 || height % 4 || levels < 2 || levels > 13 ||
        (blockBytes != 8 && blockBytes != 16)) return nullptr;
    std::array<D3D11_SUBRESOURCE_DATA, 13> initial{};
    UINT offset = 0, w = width, h = height;
    for (UINT mip = 0; mip < levels; ++mip) {
        UINT row = ((w + 3) / 4) * blockBytes;
        UINT slice = row * ((h + 3) / 4);
        if (slice > length - offset) return nullptr;
        initial[mip] = {bytes + offset, row, slice};
        offset += slice;
        w = w > 1 ? w / 2 : 1;
        h = h > 1 ? h / 2 : 1;
    }
    if (offset != length) return nullptr;
    ComPtr<ID3D11Device> device;
    reference->GetDevice(&device);
    if (!device) return nullptr;
    D3D11_TEXTURE2D_DESC desc{width, height, levels, 1, format,
                            {1, 0}, D3D11_USAGE_IMMUTABLE, D3D11_BIND_SHADER_RESOURCE, 0, 0};
    ID3D11Texture2D* created = nullptr;
    return SUCCEEDED(device->CreateTexture2D(&desc, initial.data(), &created)) ? created : nullptr;
}

extern "C" __declspec(dllexport) ID3D11Texture2D* WINAPI KoeCreateDetailedPartTexture(
    ID3D11Resource* reference, const BYTE* bytes, UINT length, UINT width, UINT height,
    UINT levels, UINT blockBytes, BOOL srgb
) {
    if (width > 512 || height > 512) return nullptr;
    auto format = blockBytes == 8 ? (srgb ? DXGI_FORMAT_BC1_UNORM_SRGB : DXGI_FORMAT_BC1_UNORM)
                                 : (srgb ? DXGI_FORMAT_BC3_UNORM_SRGB : DXGI_FORMAT_BC3_UNORM);
    return CreateDetailedTexture(reference, bytes, length, width, height, levels, blockBytes, format);
}

extern "C" __declspec(dllexport) ID3D11Texture2D* WINAPI KoeCreateStockPlanetMipTexture(
    ID3D11Resource* reference, const BYTE* bytes, UINT length, UINT width, UINT height,
    UINT levels
) {
    if (!reference) return nullptr;
    ComPtr<ID3D11Texture2D> original;
    if (FAILED(reference->QueryInterface(IID_PPV_ARGS(&original)))) return nullptr;
    D3D11_TEXTURE2D_DESC desc{};
    original->GetDesc(&desc);
    UINT block;
    switch (desc.Format) {
    case DXGI_FORMAT_BC1_UNORM: case DXGI_FORMAT_BC1_UNORM_SRGB:
    case DXGI_FORMAT_BC4_UNORM: case DXGI_FORMAT_BC4_SNORM: block = 8; break;
    case DXGI_FORMAT_BC2_UNORM: case DXGI_FORMAT_BC2_UNORM_SRGB:
    case DXGI_FORMAT_BC3_UNORM: case DXGI_FORMAT_BC3_UNORM_SRGB:
    case DXGI_FORMAT_BC5_UNORM: case DXGI_FORMAT_BC5_SNORM:
    case DXGI_FORMAT_BC6H_UF16: case DXGI_FORMAT_BC6H_SF16:
    case DXGI_FORMAT_BC7_UNORM: case DXGI_FORMAT_BC7_UNORM_SRGB: block = 16; break;
    default: return nullptr;
    }
    return CreateDetailedTexture(reference, bytes, length, width, height, levels, block, desc.Format);
}
