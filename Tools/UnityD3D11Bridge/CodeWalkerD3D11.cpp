#include <windows.h>
#include <d3d11.h>
#include <dxgi.h>

struct FrameTransfer
{
    volatile LONG references;
    volatile LONG status;
    ID3D11Texture2D* destination;
    ID3D11Texture2D* source;
    IDXGIKeyedMutex* consumer;
    ID3D11DeviceContext* context;
};

#define API extern "C" __declspec(dllexport)

API void RetainTransfer(FrameTransfer* frame)
{
    InterlockedIncrement(&frame->references);
}

API void ReleaseTransfer(FrameTransfer* frame)
{
    if (InterlockedDecrement(&frame->references) != 0) return;
    if (frame->context) frame->context->Release();
    if (frame->consumer) frame->consumer->Release();
    if (frame->source) frame->source->Release();
    if (frame->destination) frame->destination->Release();
    HeapFree(GetProcessHeap(), 0, frame);
}

API HRESULT CreateTransfer(ID3D11Texture2D* destination, HANDLE sharedHandle, FrameTransfer** result)
{
    if (!result || !destination || !sharedHandle) return E_INVALIDARG;
    *result = nullptr;
    auto frame = static_cast<FrameTransfer*>(HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sizeof(FrameTransfer)));
    if (!frame) return E_OUTOFMEMORY;
    frame->references = 1;
    frame->destination = destination;
    destination->AddRef();

    ID3D11Device* device = nullptr;
    destination->GetDevice(&device);
    device->GetImmediateContext(&frame->context);
    HRESULT hr = device->OpenSharedResource(sharedHandle, IID_PPV_ARGS(&frame->source));
    device->Release();
    if (SUCCEEDED(hr)) hr = frame->source->QueryInterface(IID_PPV_ARGS(&frame->consumer));
    if (SUCCEEDED(hr))
    {
        D3D11_TEXTURE2D_DESC src = {}, dst = {};
        frame->source->GetDesc(&src);
        destination->GetDesc(&dst);
        // A Unity sRGB texture may use the TYPELESS member of the same DXGI format family.
        bool rgba = dst.Format == DXGI_FORMAT_R8G8B8A8_TYPELESS || dst.Format == DXGI_FORMAT_R8G8B8A8_UNORM ||
                    dst.Format == DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
        if (!rgba || src.Width != dst.Width || src.Height != dst.Height || dst.MipLevels != 1 ||
            dst.ArraySize != 1 || dst.SampleDesc.Count != 1 || dst.Usage == D3D11_USAGE_IMMUTABLE)
            hr = E_INVALIDARG;
    }
    if (FAILED(hr))
    {
        ReleaseTransfer(frame);
        return hr;
    }
    *result = frame;
    return S_OK;
}

API HRESULT GetTransferStatus(FrameTransfer* frame)
{
    return InterlockedCompareExchange(&frame->status, 0, 0);
}

// Unity dispatches this through CommandBuffer.IssuePluginEventAndData on its render thread.
// The copy does not bind either texture to the pipeline, so Unity's current bindings remain valid.
static void __stdcall CopyOnRenderThread(int, void* data)
{
    auto frame = static_cast<FrameTransfer*>(data);
    HRESULT hr = frame->consumer->AcquireSync(1, 2000);
    if (hr == S_OK)
    {
        frame->context->CopyResource(frame->destination, frame->source);
        frame->context->Flush();
        hr = frame->consumer->ReleaseSync(0);
    }
    // WAIT_TIMEOUT/WAIT_ABANDONED are positive Win32 codes despite the HRESULT return type.
    if (hr != S_OK) InterlockedExchange(&frame->status, FAILED(hr) ? hr : HRESULT_FROM_WIN32(hr));
    ReleaseTransfer(frame);
}

using CopyCallback = void (__stdcall*)(int, void*);
API CopyCallback GetCopyEvent() { return &CopyOnRenderThread; }
