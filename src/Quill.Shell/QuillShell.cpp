// Quill File Explorer extension: thumbnails (Large icons, Details pane) and the preview pane for .quill files.
//
// Quill stores a PNG of the top of each page in the file itself ("preview": "<base64>", near the start; see
// PageFile.cs and PagePreview.cs). Both handlers just find that string, decode it with WIC and show it, so this
// DLL never has to understand the page format and stays small. Built for x64 and ARM64 (scripts/build-shell.ps1)
// with the static CRT, so it needs no Visual C++ runtime on the machine. Registered per user by Quill itself
// (Services/ShellPreview.cs).

#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <objbase.h>
#include <ocidl.h>
#include <propsys.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <thumbcache.h>
#include <wincodec.h>
#include <new>
#include <string.h>

// {0C9290E4-9375-405C-BA3C-172EC08A2E3C}
static const CLSID CLSID_QuillThumbnail = {0x0c9290e4, 0x9375, 0x405c, {0xba, 0x3c, 0x17, 0x2e, 0xc0, 0x8a, 0x2e, 0x3c}};
// {1D093725-E966-49D5-A38B-D06031DFAD07}
static const CLSID CLSID_QuillPreview = {0x1d093725, 0xe966, 0x49d5, {0xa3, 0x8b, 0xd0, 0x60, 0x31, 0xdf, 0xad, 0x07}};

static HINSTANCE g_module = nullptr;
static volatile LONG g_objects = 0;
static volatile LONG g_locks = 0;

// ------------------------------------------------------------------------------------------------ preview reading

// Base64 value of a character, -1 for characters to skip (whitespace, JSON escapes), -2 for the end.
static int B64(unsigned char c)
{
    if (c >= 'A' && c <= 'Z') return c - 'A';
    if (c >= 'a' && c <= 'z') return c - 'a' + 26;
    if (c >= '0' && c <= '9') return c - '0' + 52;
    if (c == '+') return 62;
    if (c == '/') return 63;
    if (c == '"' || c == '=') return -2;
    return -1;
}

// Reads the stream until the "preview" string is complete and decodes it. Gives up after 8 MB or at the end of
// the stream. Page files keep the preview right after the header, so this normally reads only the first chunk.
static HRESULT ReadPreviewPng(IStream* stream, BYTE** png, ULONG* pngSize)
{
    *png = nullptr;
    *pngSize = 0;
    if (!stream) return E_INVALIDARG;
    LARGE_INTEGER zero = {};
    stream->Seek(zero, STREAM_SEEK_SET, nullptr);

    const ULONG chunk = 64 * 1024, limit = 8 * 1024 * 1024;
    ULONG cap = chunk, len = 0;
    char* buf = static_cast<char*>(HeapAlloc(GetProcessHeap(), 0, cap + 1));
    if (!buf) return E_OUTOFMEMORY;
    buf[0] = 0;

    static const char key[] = "\"preview\":";
    size_t valueOff = 0, endOff = 0; // first base64 character, closing quote (0 = not found yet)
    for (;;)
    {
        if (len == cap)
        {
            if (cap >= limit) break;
            char* grown = static_cast<char*>(HeapReAlloc(GetProcessHeap(), 0, buf, cap * 2 + 1));
            if (!grown) break;
            buf = grown;
            cap *= 2;
        }
        ULONG got = 0;
        HRESULT hr = stream->Read(buf + len, cap - len, &got);
        if (FAILED(hr) || got == 0) break;
        len += got;
        buf[len] = 0;
        if (valueOff == 0)
        {
            // Plain text search: the file is UTF-8 JSON, so it has no zero bytes. A key split across two reads is
            // found on the next pass, since the whole buffer is searched again.
            const char* k = strstr(buf, key);
            if (!k) continue;
            const char* p = k + sizeof(key) - 1;
            while (*p == ' ' || *p == '\t' || *p == '\r' || *p == '\n') p++;
            if (*p == 0) continue; // need more data
            if (*p != '"') break;  // not a string: no preview
            valueOff = (p + 1) - buf;
        }
        const char* q = static_cast<const char*>(memchr(buf + valueOff, '"', len - valueOff));
        if (q)
        {
            endOff = q - buf;
            break;
        }
    }

    const char* value = valueOff ? buf + valueOff : nullptr;
    const char* end = endOff ? buf + endOff : nullptr;
    HRESULT result = E_FAIL; // no preview in this file
    if (value && end && end > value)
    {
        size_t n = end - value;
        BYTE* out = static_cast<BYTE*>(CoTaskMemAlloc(n / 4 * 3 + 3));
        if (!out) result = E_OUTOFMEMORY;
        else
        {
            ULONG o = 0, acc = 0;
            int bits = 0;
            for (size_t i = 0; i < n; i++)
            {
                int v = B64(static_cast<unsigned char>(value[i]));
                if (v == -2) break;
                if (v < 0) continue;
                acc = (acc << 6) | static_cast<ULONG>(v);
                bits += 6;
                if (bits >= 8)
                {
                    bits -= 8;
                    out[o++] = static_cast<BYTE>((acc >> bits) & 0xFF);
                }
            }
            static const BYTE magic[] = {0x89, 'P', 'N', 'G'};
            if (o > 8 && memcmp(out, magic, 4) == 0)
            {
                *png = out;
                *pngSize = o;
                result = S_OK;
            }
            else CoTaskMemFree(out);
        }
    }
    HeapFree(GetProcessHeap(), 0, buf);
    return result;
}

// Decodes a PNG and scales it to fit within maxW x maxH (never upscales unless allowUpscale). Returns a top-down
// 32 bpp DIB section, opaque (the preview has a white background).
static HRESULT DecodePng(const BYTE* png, ULONG size, UINT maxW, UINT maxH, bool allowUpscale, HBITMAP* result, UINT* outW, UINT* outH)
{
    *result = nullptr;
    IWICImagingFactory* factory = nullptr;
    HRESULT hr = CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&factory));
    if (FAILED(hr)) return hr;

    IWICStream* wicStream = nullptr;
    IWICBitmapDecoder* decoder = nullptr;
    IWICBitmapFrameDecode* frame = nullptr;
    IWICBitmapScaler* scaler = nullptr;
    IWICFormatConverter* converter = nullptr;

    hr = factory->CreateStream(&wicStream);
    if (SUCCEEDED(hr)) hr = wicStream->InitializeFromMemory(const_cast<BYTE*>(png), size);
    if (SUCCEEDED(hr)) hr = factory->CreateDecoderFromStream(wicStream, nullptr, WICDecodeMetadataCacheOnDemand, &decoder);
    if (SUCCEEDED(hr)) hr = decoder->GetFrame(0, &frame);
    UINT w = 0, h = 0;
    if (SUCCEEDED(hr)) hr = frame->GetSize(&w, &h);
    if (SUCCEEDED(hr) && (w == 0 || h == 0)) hr = E_FAIL;

    UINT tw = w, th = h;
    if (SUCCEEDED(hr))
    {
        double s = (double)maxW / w;
        if ((double)maxH / h < s) s = (double)maxH / h;
        if (s > 1 && !allowUpscale) s = 1;
        tw = (UINT)(w * s + 0.5);
        th = (UINT)(h * s + 0.5);
        if (tw < 1) tw = 1;
        if (th < 1) th = 1;
    }

    IWICBitmapSource* source = frame;
    if (SUCCEEDED(hr) && (tw != w || th != h))
    {
        hr = factory->CreateBitmapScaler(&scaler);
        if (SUCCEEDED(hr)) hr = scaler->Initialize(frame, tw, th, WICBitmapInterpolationModeFant);
        if (SUCCEEDED(hr)) source = scaler;
    }
    if (SUCCEEDED(hr)) hr = factory->CreateFormatConverter(&converter);
    if (SUCCEEDED(hr)) hr = converter->Initialize(source, GUID_WICPixelFormat32bppPBGRA, WICBitmapDitherTypeNone, nullptr, 0, WICBitmapPaletteTypeCustom);

    if (SUCCEEDED(hr))
    {
        BITMAPINFO bmi = {};
        bmi.bmiHeader.biSize = sizeof(bmi.bmiHeader);
        bmi.bmiHeader.biWidth = (LONG)tw;
        bmi.bmiHeader.biHeight = -(LONG)th; // top-down
        bmi.bmiHeader.biPlanes = 1;
        bmi.bmiHeader.biBitCount = 32;
        bmi.bmiHeader.biCompression = BI_RGB;
        void* bits = nullptr;
        HBITMAP dib = CreateDIBSection(nullptr, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
        if (!dib || !bits) hr = E_OUTOFMEMORY;
        else
        {
            hr = converter->CopyPixels(nullptr, tw * 4, tw * 4 * th, static_cast<BYTE*>(bits));
            if (SUCCEEDED(hr))
            {
                *result = dib;
                if (outW) *outW = tw;
                if (outH) *outH = th;
            }
            else DeleteObject(dib);
        }
    }

    if (converter) converter->Release();
    if (scaler) scaler->Release();
    if (frame) frame->Release();
    if (decoder) decoder->Release();
    if (wicStream) wicStream->Release();
    factory->Release();
    return hr;
}

// ------------------------------------------------------------------------------------------------ thumbnail handler

class ThumbnailProvider final : public IInitializeWithStream, public IThumbnailProvider
{
    LONG _refs = 1;
    IStream* _stream = nullptr;

public:
    ThumbnailProvider() { InterlockedIncrement(&g_objects); }
    ~ThumbnailProvider()
    {
        if (_stream) _stream->Release();
        InterlockedDecrement(&g_objects);
    }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IInitializeWithStream)) *ppv = static_cast<IInitializeWithStream*>(this);
        else if (riid == __uuidof(IThumbnailProvider)) *ppv = static_cast<IThumbnailProvider*>(this);
        else { *ppv = nullptr; return E_NOINTERFACE; }
        AddRef();
        return S_OK;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&_refs); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&_refs);
        if (r == 0) delete this;
        return r;
    }

    IFACEMETHODIMP Initialize(IStream* stream, DWORD) override
    {
        if (_stream) return HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED);
        if (!stream) return E_INVALIDARG;
        _stream = stream;
        _stream->AddRef();
        return S_OK;
    }

    IFACEMETHODIMP GetThumbnail(UINT cx, HBITMAP* bitmap, WTS_ALPHATYPE* alpha) override
    {
        if (!bitmap || !alpha) return E_POINTER;
        *bitmap = nullptr;
        *alpha = WTSAT_RGB;
        BYTE* png = nullptr;
        ULONG size = 0;
        HRESULT hr = ReadPreviewPng(_stream, &png, &size);
        if (FAILED(hr)) return hr; // Explorer falls back to the file type icon
        if (cx == 0) cx = 256;
        hr = DecodePng(png, size, cx, cx, false, bitmap, nullptr, nullptr);
        CoTaskMemFree(png);
        return hr;
    }
};

// ------------------------------------------------------------------------------------------------ preview pane handler

static const wchar_t PreviewWindowClass[] = L"QuillPreviewPane";
static volatile LONG g_classRegistered = 0;
static LRESULT CALLBACK PreviewWndProc(HWND, UINT, WPARAM, LPARAM);

static bool EnsureWindowClass()
{
    if (g_classRegistered) return true;
    WNDCLASSEXW wc = {};
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = PreviewWndProc;
    wc.hInstance = g_module;
    wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    wc.lpszClassName = PreviewWindowClass;
    if (!RegisterClassExW(&wc) && GetLastError() != ERROR_CLASS_ALREADY_EXISTS) return false;
    g_classRegistered = 1;
    return true;
}

class PreviewHandler final : public IPreviewHandler, public IInitializeWithStream, public IObjectWithSite, public IOleWindow
{
    LONG _refs = 1;
    IStream* _stream = nullptr;
    IUnknown* _site = nullptr;
    HWND _parent = nullptr;
    HWND _window = nullptr;
    RECT _rect = {};
    BYTE* _png = nullptr;
    ULONG _pngSize = 0;
    HBITMAP _bitmap = nullptr; // decoded at the size it is shown
    UINT _bw = 0, _bh = 0;
    UINT _lastMaxW = 0, _lastMaxH = 0;

public:
    PreviewHandler() { InterlockedIncrement(&g_objects); }
    ~PreviewHandler()
    {
        Unload();
        if (_site) _site->Release();
        InterlockedDecrement(&g_objects);
    }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IPreviewHandler)) *ppv = static_cast<IPreviewHandler*>(this);
        else if (riid == __uuidof(IInitializeWithStream)) *ppv = static_cast<IInitializeWithStream*>(this);
        else if (riid == __uuidof(IObjectWithSite)) *ppv = static_cast<IObjectWithSite*>(this);
        else if (riid == __uuidof(IOleWindow)) *ppv = static_cast<IOleWindow*>(this);
        else { *ppv = nullptr; return E_NOINTERFACE; }
        AddRef();
        return S_OK;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&_refs); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&_refs);
        if (r == 0) delete this;
        return r;
    }

    // IInitializeWithStream
    IFACEMETHODIMP Initialize(IStream* stream, DWORD) override
    {
        if (!stream) return E_INVALIDARG;
        if (_stream) _stream->Release();
        _stream = stream;
        _stream->AddRef();
        return S_OK;
    }

    // IObjectWithSite
    IFACEMETHODIMP SetSite(IUnknown* site) override
    {
        if (_site) _site->Release();
        _site = site;
        if (_site) _site->AddRef();
        return S_OK;
    }
    IFACEMETHODIMP GetSite(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        return _site ? _site->QueryInterface(riid, ppv) : E_FAIL;
    }

    // IOleWindow
    IFACEMETHODIMP GetWindow(HWND* hwnd) override
    {
        if (!hwnd) return E_INVALIDARG;
        *hwnd = _parent;
        return S_OK;
    }
    IFACEMETHODIMP ContextSensitiveHelp(BOOL) override { return E_NOTIMPL; }

    // IPreviewHandler
    IFACEMETHODIMP SetWindow(HWND parent, const RECT* rect) override
    {
        if (!parent || !rect) return E_INVALIDARG;
        _parent = parent;
        _rect = *rect;
        if (_window)
        {
            SetParent(_window, _parent);
            Layout();
        }
        return S_OK;
    }
    IFACEMETHODIMP SetRect(const RECT* rect) override
    {
        if (!rect) return E_INVALIDARG;
        _rect = *rect;
        Layout();
        return S_OK;
    }
    IFACEMETHODIMP DoPreview() override
    {
        if (_window || !_parent || !_stream) return _window ? S_OK : E_FAIL;
        HRESULT hr = ReadPreviewPng(_stream, &_png, &_pngSize);
        if (FAILED(hr)) return hr; // the pane says "No preview available"
        if (!EnsureWindowClass()) return HRESULT_FROM_WIN32(GetLastError());
        _window = CreateWindowExW(0, PreviewWindowClass, L"", WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS, _rect.left, _rect.top,
                                  _rect.right - _rect.left, _rect.bottom - _rect.top, _parent, nullptr, g_module, this);
        if (!_window) return HRESULT_FROM_WIN32(GetLastError());
        Layout();
        return S_OK;
    }
    IFACEMETHODIMP Unload() override
    {
        if (_window)
        {
            DestroyWindow(_window);
            _window = nullptr;
        }
        if (_bitmap)
        {
            DeleteObject(_bitmap);
            _bitmap = nullptr;
        }
        if (_png)
        {
            CoTaskMemFree(_png);
            _png = nullptr;
        }
        if (_stream)
        {
            _stream->Release();
            _stream = nullptr;
        }
        return S_OK;
    }
    IFACEMETHODIMP SetFocus() override { return S_FALSE; }
    IFACEMETHODIMP QueryFocus(HWND* hwnd) override
    {
        if (!hwnd) return E_INVALIDARG;
        *hwnd = ::GetFocus();
        return S_OK;
    }
    IFACEMETHODIMP TranslateAccelerator(MSG* msg) override
    {
        // Pass keys on to Explorer.
        IPreviewHandlerFrame* frame = nullptr;
        HRESULT hr = S_FALSE;
        if (_site && SUCCEEDED(_site->QueryInterface(IID_PPV_ARGS(&frame))))
        {
            hr = frame->TranslateAccelerator(msg);
            frame->Release();
        }
        return hr;
    }

    static LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
    {
        if (msg == WM_NCCREATE)
        {
            auto* cs = reinterpret_cast<CREATESTRUCTW*>(lp);
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(cs->lpCreateParams));
        }
        auto* self = reinterpret_cast<PreviewHandler*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
        switch (msg)
        {
        case WM_ERASEBKGND:
            return 1;
        case WM_PAINT:
        {
            PAINTSTRUCT ps;
            HDC dc = BeginPaint(hwnd, &ps);
            if (self) self->Paint(hwnd, dc);
            EndPaint(hwnd, &ps);
            return 0;
        }
        case WM_NCDESTROY:
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, 0);
            break;
        }
        return DefWindowProcW(hwnd, msg, wp, lp);
    }

private:
    static const int Pad = 12;

    void Layout()
    {
        if (!_window) return;
        int w = _rect.right - _rect.left, h = _rect.bottom - _rect.top;
        SetWindowPos(_window, nullptr, _rect.left, _rect.top, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
        // Re-decode at the shown size: WIC's Fant scaler looks much better than StretchBlt.
        UINT maxW = w > 2 * Pad ? (UINT)(w - 2 * Pad) : 1, maxH = h > 2 * Pad ? (UINT)(h - 2 * Pad) : 1;
        if (_png && (!_bitmap || maxW != _lastMaxW || maxH != _lastMaxH))
        {
            _lastMaxW = maxW;
            _lastMaxH = maxH;
            HBITMAP bmp = nullptr;
            UINT bw = 0, bh = 0;
            if (SUCCEEDED(DecodePng(_png, _pngSize, maxW, maxH, true, &bmp, &bw, &bh)))
            {
                if (_bitmap) DeleteObject(_bitmap);
                _bitmap = bmp;
                _bw = bw;
                _bh = bh;
            }
        }
        InvalidateRect(_window, nullptr, FALSE);
    }

    void Paint(HWND hwnd, HDC dc)
    {
        RECT rc;
        GetClientRect(hwnd, &rc);
        // Neutral grey backdrop so the white sheet reads as a page in both light and dark Explorer.
        HBRUSH back = CreateSolidBrush(RGB(0xE6, 0xE6, 0xE6));
        FillRect(dc, &rc, back);
        DeleteObject(back);
        if (!_bitmap) return;
        int x = (rc.right - (int)_bw) / 2, y = Pad;
        if (x < 0) x = 0;
        RECT shadow = {x + 2, y + 2, x + (int)_bw + 2, y + (int)_bh + 2};
        HBRUSH sb = CreateSolidBrush(RGB(0xC8, 0xC8, 0xC8));
        FillRect(dc, &shadow, sb);
        DeleteObject(sb);
        HDC mem = CreateCompatibleDC(dc);
        HGDIOBJ old = SelectObject(mem, _bitmap);
        BitBlt(dc, x, y, (int)_bw, (int)_bh, mem, 0, 0, SRCCOPY);
        SelectObject(mem, old);
        DeleteDC(mem);
    }
};

// ------------------------------------------------------------------------------------------------ class factory

template <class T>
class ClassFactory final : public IClassFactory
{
    LONG _refs = 1;

public:
    ClassFactory() { InterlockedIncrement(&g_objects); }
    ~ClassFactory() { InterlockedDecrement(&g_objects); }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IClassFactory))
        {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&_refs); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&_refs);
        if (r == 0) delete this;
        return r;
    }
    IFACEMETHODIMP CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        T* obj = new (std::nothrow) T();
        if (!obj) return E_OUTOFMEMORY;
        HRESULT hr = obj->QueryInterface(riid, ppv);
        obj->Release();
        return hr;
    }
    IFACEMETHODIMP LockServer(BOOL lock) override
    {
        if (lock) InterlockedIncrement(&g_locks);
        else InterlockedDecrement(&g_locks);
        return S_OK;
    }
};

// ------------------------------------------------------------------------------------------------ exports

static LRESULT CALLBACK PreviewWndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    return PreviewHandler::WndProc(hwnd, msg, wp, lp);
}

BOOL APIENTRY DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = instance;
        DisableThreadLibraryCalls(instance);
    }
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, void** ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    IClassFactory* factory = nullptr;
    if (clsid == CLSID_QuillThumbnail) factory = new (std::nothrow) ClassFactory<ThumbnailProvider>();
    else if (clsid == CLSID_QuillPreview) factory = new (std::nothrow) ClassFactory<PreviewHandler>();
    else return CLASS_E_CLASSNOTAVAILABLE;
    if (!factory) return E_OUTOFMEMORY;
    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}

STDAPI DllCanUnloadNow()
{
    if (g_objects != 0 || g_locks != 0) return S_FALSE;
    // The window procedure lives in this DLL: drop the class before COM unloads us.
    if (g_classRegistered && UnregisterClassW(PreviewWindowClass, g_module)) g_classRegistered = 0;
    return S_OK;
}
