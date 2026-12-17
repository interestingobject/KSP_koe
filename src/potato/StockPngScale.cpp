#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <wincodec.h>
#include <wrl/client.h>
#include <memory>
#include <new>

namespace {
using Microsoft::WRL::ComPtr;

bool IsOpaque(IWICBitmapSource* source, UINT width, UINT height) {
    const UINT stride = width * 4;
    const UINT batch = 16;
    std::unique_ptr<BYTE[]> pixels(new (std::nothrow) BYTE[stride * batch]);
    if (!pixels) return false;
    for (UINT top = 0; top < height; top += batch) {
        UINT rows = height - top < batch ? height - top : batch;
        WICRect rect{0, static_cast<INT>(top), static_cast<INT>(width), static_cast<INT>(rows)};
        UINT bytes = stride * rows;
        if (FAILED(source->CopyPixels(&rect, stride, bytes, pixels.get()))) return false;
        for (UINT alpha = 3; alpha < bytes; alpha += 4)
            if (pixels[alpha] != 255) return false;
    }
    return true;
}

HRESULT WritePreview(const wchar_t* source, const wchar_t* target, UINT width, UINT height) {
    ComPtr<IWICImagingFactory> factory;
    HRESULT status = CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER,
                                      IID_PPV_ARGS(&factory));
    if (FAILED(status)) return status;

    ComPtr<IWICBitmapDecoder> decoder;
    status = factory->CreateDecoderFromFilename(source, nullptr, GENERIC_READ, WICDecodeMetadataCacheOnDemand, &decoder);
    if (FAILED(status)) return status;
    GUID container{};
    if (FAILED(status = decoder->GetContainerFormat(&container))) return status;
    if (!IsEqualGUID(container, GUID_ContainerFormatPng)) return WINCODEC_ERR_UNKNOWNIMAGEFORMAT;
    UINT count;
    if (FAILED(status = decoder->GetFrameCount(&count))) return status;
    if (count != 1) return WINCODEC_ERR_UNSUPPORTEDOPERATION;

    ComPtr<IWICBitmapFrameDecode> frame;
    if (FAILED(status = decoder->GetFrame(0, &frame))) return status;
    UINT originalWidth, originalHeight;
    if (FAILED(status = frame->GetSize(&originalWidth, &originalHeight))) return status;
    if (width > originalWidth || height > originalHeight || originalWidth > 8192 || originalHeight > 8192)
        return E_INVALIDARG;

    ComPtr<IWICFormatConverter> convert;
    if (FAILED(status = factory->CreateFormatConverter(&convert))) return status;
    status = convert->Initialize(frame.Get(), GUID_WICPixelFormat32bppBGRA,
                                 WICBitmapDitherTypeNone, nullptr, 0, WICBitmapPaletteTypeCustom);
    if (FAILED(status)) return status;

    ComPtr<IWICBitmapScaler> scaler;
    if (FAILED(status = factory->CreateBitmapScaler(&scaler))) return status;
    status = scaler->Initialize(convert.Get(), width, height, WICBitmapInterpolationModeFant);
    if (FAILED(status)) return status;

    ComPtr<IWICFormatConverter> opaque;
    IWICBitmapSource* pixels = scaler.Get();
    WICPixelFormatGUID format = GUID_WICPixelFormat32bppBGRA;
    if (IsOpaque(convert.Get(), originalWidth, originalHeight)) {
        if (FAILED(status = factory->CreateFormatConverter(&opaque))) return status;
        format = GUID_WICPixelFormat24bppBGR;
        status = opaque->Initialize(scaler.Get(), format, WICBitmapDitherTypeNone, nullptr, 0, WICBitmapPaletteTypeCustom);
        if (FAILED(status)) return status;
        pixels = opaque.Get();
    }

    ComPtr<IWICStream> stream;
    if (FAILED(status = factory->CreateStream(&stream))) return status;
    if (FAILED(status = stream->InitializeFromFilename(target, GENERIC_WRITE))) return status;
    ComPtr<IWICBitmapEncoder> encoder;
    if (FAILED(status = factory->CreateEncoder(GUID_ContainerFormatPng, nullptr, &encoder))) return status;
    if (FAILED(status = encoder->Initialize(stream.Get(), WICBitmapEncoderNoCache))) return status;

    ComPtr<IWICBitmapFrameEncode> output;
    if (FAILED(status = encoder->CreateNewFrame(&output, nullptr))) return status;
    if (FAILED(status = output->Initialize(nullptr))) return status;
    if (FAILED(status = output->SetSize(width, height))) return status;
    WICPixelFormatGUID encoded = format;
    if (FAILED(status = output->SetPixelFormat(&encoded))) return status;
    if (!IsEqualGUID(format, encoded)) return WINCODEC_ERR_UNSUPPORTEDPIXELFORMAT;
    if (FAILED(status = output->WriteSource(pixels, nullptr))) return status;
    if (FAILED(status = output->Commit())) return status;
    return encoder->Commit();
}
}

extern "C" __declspec(dllexport) HRESULT WINAPI KoeScaleStockPng(
    const wchar_t* source, const wchar_t* target, UINT width, UINT height) {
    if (!source || !target || !width || !height) return E_INVALIDARG;
    const HRESULT initialized = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(initialized) && initialized != RPC_E_CHANGED_MODE) return initialized;
    const HRESULT result = WritePreview(source, target, width, height);
    if (SUCCEEDED(initialized)) CoUninitialize();
    return result;
}
