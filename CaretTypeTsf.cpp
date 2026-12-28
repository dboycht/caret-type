#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <msctf.h>
#include <wrl/client.h>
#include <cstddef>
#include <new>

using Microsoft::WRL::ComPtr;

namespace {
const CLSID ServiceId = {0x86d76c49, 0x4019, 0x45d4, {0xb9, 0xbd, 0x83, 0x81, 0x05, 0xd8, 0x7a, 0xcb}};
const GUID ProfileId = {0x9ddf9245, 0x423d, 0x4d06, {0x93, 0x1a, 0x01, 0x98, 0x2b, 0x11, 0xf0, 0x48}};
const LANGID Languages[] = {
    MAKELANGID(LANG_CHINESE, SUBLANG_CHINESE_SIMPLIFIED),
    MAKELANGID(LANG_ENGLISH, SUBLANG_ENGLISH_US),
};
const wchar_t Name[] = L"CaretType";
const wchar_t WindowClass[] = L"CaretType.WinPrototype.Timer.86d76c49";
const wchar_t MappingName[] = L"Local\\CaretType.WinPrototype.Channel";
const wchar_t MutexName[] = L"Local\\CaretType.WinPrototype.Lock";
const LONG Magic = 0x43545950;
enum Phase : LONG { Pending = 1, Applied, Rejected, Uncertain };
HINSTANCE module;
LONG objects = 0;
SRWLOCK classLock = SRWLOCK_INIT;
unsigned classUsers = 0;

// Offsets match the WinForms controller's MemoryMappedViewAccessor.
struct Payload {
    LONG magic, phase, run, sequence, count, result;
    INT64 window, focus;
    wchar_t text[108];
};
static_assert(sizeof(Payload) == 256 && offsetof(Payload, text) == 40);

class Channel {
    HANDLE mutex_ = nullptr;
    HANDLE mapping_ = nullptr;
    bool locked_ = false;
public:
    Payload* payload = nullptr;
    Channel()
    {
        mutex_ = OpenMutexW(SYNCHRONIZE | MUTEX_MODIFY_STATE, FALSE, MutexName);
        if (!mutex_) return;
        DWORD state = WaitForSingleObject(mutex_, 0);
        locked_ = state == WAIT_OBJECT_0 || state == WAIT_ABANDONED;
        if (state != WAIT_OBJECT_0) return;
        mapping_ = OpenFileMappingW(FILE_MAP_WRITE, FALSE, MappingName);
        if (mapping_) payload = static_cast<Payload*>(MapViewOfFile(mapping_, FILE_MAP_WRITE, 0, 0, sizeof(Payload)));
    }
    ~Channel()
    {
        if (payload) UnmapViewOfFile(payload);
        if (mapping_) CloseHandle(mapping_);
        if (locked_) ReleaseMutex(mutex_);
        if (mutex_) CloseHandle(mutex_);
    }
    Channel(const Channel&) = delete;
    Channel& operator=(const Channel&) = delete;
};

bool IsTarget(const Payload* data)
{
    if (!data || data->magic != Magic || data->phase != Pending ||
        data->count <= 0 || data->count > static_cast<LONG>(ARRAYSIZE(data->text))) return false;
    HWND target = reinterpret_cast<HWND>(data->window);
    if (GetForegroundWindow() != target) return false;
    DWORD pid = 0;
    DWORD thread = GetWindowThreadProcessId(target, &pid);
    if (thread != GetCurrentThreadId() || pid != GetCurrentProcessId()) return false;
    GUITHREADINFO info{};
    info.cbSize = sizeof(info);
    return GetGUIThreadInfo(thread, &info) && info.hwndFocus == reinterpret_cast<HWND>(data->focus);
}

class Service;
class Edit final : public ITfEditSession {
    LONG refs_ = 1;
    Service* owner_;
    ComPtr<ITfContext> context_;
    LONG run_, sequence_;
public:
    Edit(Service* owner, ITfContext* context, LONG run, LONG sequence);
    ~Edit();
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (iid != IID_IUnknown && iid != __uuidof(ITfEditSession)) return E_NOINTERFACE;
        *out = static_cast<ITfEditSession*>(this);
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs_); }
    ULONG STDMETHODCALLTYPE Release() override
    {
        ULONG left = InterlockedDecrement(&refs_);
        if (!left) delete this;
        return left;
    }
    HRESULT STDMETHODCALLTYPE DoEditSession(TfEditCookie cookie) override;
};

class Service final : public ITfTextInputProcessor {
    LONG refs_ = 1;
    ComPtr<ITfThreadMgr> manager_;
    ComPtr<IUnknown> boundContext_;
    TfClientId client_ = 0;
    HWND timer_ = nullptr;
    bool hasClass_ = false;
    LONG boundRun_ = 0;
    LONG queuedRun_ = 0, queuedSequence_ = 0;

    ComPtr<ITfContext> CurrentContext()
    {
        ComPtr<ITfDocumentMgr> document;
        ComPtr<ITfContext> context;
        if (manager_ && SUCCEEDED(manager_->GetFocus(document.GetAddressOf())) && document)
            document->GetTop(context.GetAddressOf());
        return context;
    }

    static LRESULT CALLBACK WindowProc(HWND hwnd, UINT message, WPARAM wparam, LPARAM lparam)
    {
        if (message == WM_NCCREATE) {
            const auto* create = reinterpret_cast<const CREATESTRUCTW*>(lparam);
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(create->lpCreateParams));
        }
        if (message == WM_TIMER) {
            auto* service = reinterpret_cast<Service*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
            if (service) service->Tick();
            return 0;
        }
        return DefWindowProcW(hwnd, message, wparam, lparam);
    }

    void Tick()
    {
        LONG run, sequence;
        {
            Channel channel;
            if (!IsTarget(channel.payload)) return;
            run = channel.payload->run;
            sequence = channel.payload->sequence;
        }
        if (queuedRun_ == run && queuedSequence_ == sequence) return;
        auto context = CurrentContext();
        if (!context) return;
        auto* edit = new (std::nothrow) Edit(this, context.Get(), run, sequence);
        if (!edit) return;
        queuedRun_ = run;
        queuedSequence_ = sequence;
        HRESULT session = E_FAIL;
        const HRESULT result = context->RequestEditSession(client_, edit, TF_ES_ASYNC | TF_ES_READWRITE, &session);
        edit->Release();
        if (FAILED(result) || FAILED(session)) {
            Channel channel;
            if (IsTarget(channel.payload) && channel.payload->run == run && channel.payload->sequence == sequence) {
                channel.payload->result = FAILED(result) ? result : session;
                channel.payload->phase = Rejected;
            }
        }
    }

public:
    Service() { InterlockedIncrement(&objects); }
    ~Service() { Deactivate(); InterlockedDecrement(&objects); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (iid != IID_IUnknown && iid != __uuidof(ITfTextInputProcessor)) return E_NOINTERFACE;
        *out = static_cast<ITfTextInputProcessor*>(this);
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs_); }
    ULONG STDMETHODCALLTYPE Release() override
    {
        ULONG left = InterlockedDecrement(&refs_);
        if (!left) delete this;
        return left;
    }
    HRESULT STDMETHODCALLTYPE Activate(ITfThreadMgr* manager, TfClientId client) override
    {
        if (timer_) return S_OK;
        WNDCLASSW windowClass{};
        windowClass.hInstance = module;
        windowClass.lpfnWndProc = WindowProc;
        windowClass.lpszClassName = WindowClass;
        AcquireSRWLockExclusive(&classLock);
        DWORD classError = ERROR_SUCCESS;
        if (classUsers == 0 && !RegisterClassW(&windowClass)) classError = GetLastError();
        if (classError == ERROR_SUCCESS) {
            ++classUsers;
            hasClass_ = true;
        }
        ReleaseSRWLockExclusive(&classLock);
        if (!hasClass_) return HRESULT_FROM_WIN32(classError);
        manager_ = manager;
        client_ = client;
        timer_ = CreateWindowExW(0, WindowClass, L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, module, this);
        if (!timer_ || !SetTimer(timer_, 1, 25, nullptr)) {
            Deactivate();
            return E_FAIL;
        }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE Deactivate() override
    {
        if (timer_) {
            KillTimer(timer_, 1);
            DestroyWindow(timer_);
            timer_ = nullptr;
        }
        if (hasClass_) {
            AcquireSRWLockExclusive(&classLock);
            if (--classUsers == 0) UnregisterClassW(WindowClass, module);
            ReleaseSRWLockExclusive(&classLock);
            hasClass_ = false;
        }
        manager_.Reset();
        boundContext_.Reset();
        boundRun_ = queuedRun_ = queuedSequence_ = 0;
        client_ = 0;
        return S_OK;
    }

    void ClearQueued(LONG run, LONG sequence)
    {
        if (queuedRun_ == run && queuedSequence_ == sequence)
            queuedRun_ = queuedSequence_ = 0;
    }

    HRESULT Commit(ITfContext* context, LONG run, LONG sequence, TfEditCookie cookie)
    {
        auto current = CurrentContext();
        ComPtr<IUnknown> actual, requested;
        if (!current || FAILED(current.As(&actual)) ||
            FAILED(context->QueryInterface(IID_PPV_ARGS(requested.GetAddressOf()))) ||
            actual.Get() != requested.Get()) return S_FALSE;

        Channel channel;
        auto* data = channel.payload;
        if (!IsTarget(data) || data->run != run || data->sequence != sequence) return S_FALSE;
        if (boundRun_ == run && boundContext_.Get() != actual.Get()) {
            data->result = HRESULT_FROM_WIN32(ERROR_INVALID_STATE);
            data->phase = Rejected;
            return S_FALSE;
        }

        ComPtr<ITfInsertAtSelection> insertion;
        ComPtr<ITfRange> range;
        HRESULT result = context->QueryInterface(IID_PPV_ARGS(insertion.GetAddressOf()));
        if (SUCCEEDED(result))
            result = insertion->InsertTextAtSelection(cookie, 0, data->text, data->count, range.GetAddressOf());
        if (FAILED(result)) {
            data->result = result;
            data->phase = Rejected;
            return result;
        }

        boundRun_ = run;
        boundContext_ = actual;
        result = range ? range->Collapse(cookie, TF_ANCHOR_END) : E_FAIL;
        if (SUCCEEDED(result)) {
            TF_SELECTION selection{};
            selection.range = range.Get();
            selection.style.ase = TF_AE_NONE;
            result = context->SetSelection(cookie, 1, &selection);
        }
        data->result = result;
        data->phase = SUCCEEDED(result) ? Applied : Uncertain;
        return result;
    }
};

Edit::Edit(Service* owner, ITfContext* context, LONG run, LONG sequence)
    : owner_(owner), context_(context), run_(run), sequence_(sequence) { owner_->AddRef(); }
Edit::~Edit() { owner_->ClearQueued(run_, sequence_); owner_->Release(); }
HRESULT Edit::DoEditSession(TfEditCookie cookie) { return owner_->Commit(context_.Get(), run_, sequence_, cookie); }

class Factory final : public IClassFactory {
    LONG refs_ = 1;
public:
    Factory() { InterlockedIncrement(&objects); }
    ~Factory() { InterlockedDecrement(&objects); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (iid != IID_IUnknown && iid != IID_IClassFactory) return E_NOINTERFACE;
        *out = static_cast<IClassFactory*>(this);
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs_); }
    ULONG STDMETHODCALLTYPE Release() override
    {
        ULONG left = InterlockedDecrement(&refs_);
        if (!left) delete this;
        return left;
    }
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID iid, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        auto* service = new (std::nothrow) Service;
        if (!service) return E_OUTOFMEMORY;
        const HRESULT result = service->QueryInterface(iid, out);
        service->Release();
        return result;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override
    {
        if (lock) InterlockedIncrement(&objects); else InterlockedDecrement(&objects);
        return S_OK;
    }
};

const wchar_t RegistryPath[] = L"Software\\Classes\\CLSID\\{86D76C49-4019-45D4-B9BD-838105D87ACB}";
const wchar_t ServerPath[] =
    L"Software\\Classes\\CLSID\\{86D76C49-4019-45D4-B9BD-838105D87ACB}\\InprocServer32";

HRESULT RegisterCom(const wchar_t* dll)
{
    HKEY key = nullptr;
    LONG result = RegCreateKeyExW(HKEY_LOCAL_MACHINE, ServerPath, 0, nullptr, 0, KEY_SET_VALUE, nullptr, &key, nullptr);
    if (result != ERROR_SUCCESS) return HRESULT_FROM_WIN32(result);
    result = RegSetValueExW(key, nullptr, 0, REG_SZ, reinterpret_cast<const BYTE*>(dll),
        static_cast<DWORD>((lstrlenW(dll) + 1) * sizeof(wchar_t)));
    if (result == ERROR_SUCCESS) {
        const wchar_t apartment[] = L"Apartment";
        result = RegSetValueExW(key, L"ThreadingModel", 0, REG_SZ,
            reinterpret_cast<const BYTE*>(apartment), sizeof(apartment));
    }
    RegCloseKey(key);
    return HRESULT_FROM_WIN32(result);
}

HRESULT RegisterTsf(bool install, const wchar_t* dll, DWORD length)
{
    ComPtr<ITfInputProcessorProfiles> profiles;
    ComPtr<ITfCategoryMgr> categories;
    HRESULT result = CoCreateInstance(CLSID_TF_InputProcessorProfiles, nullptr, CLSCTX_INPROC_SERVER,
        IID_PPV_ARGS(profiles.GetAddressOf()));
    if (FAILED(result)) return result;
    const HRESULT category = CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER,
        IID_PPV_ARGS(categories.GetAddressOf()));
    if (!install) {
        if (categories) categories->UnregisterCategory(ServiceId, GUID_TFCAT_TIP_KEYBOARD, ServiceId);
        for (LANGID language : Languages)
            profiles->RemoveLanguageProfile(ServiceId, language, ProfileId);
        return profiles->Unregister(ServiceId);
    }
    if (FAILED(category)) return category;
    result = profiles->Register(ServiceId);
    for (LANGID language : Languages) {
        if (FAILED(result)) break;
        result = profiles->AddLanguageProfile(ServiceId, language, ProfileId, Name, ARRAYSIZE(Name) - 1, dll, length, 0);
    }
    if (SUCCEEDED(result))
        result = categories->RegisterCategory(ServiceId, GUID_TFCAT_TIP_KEYBOARD, ServiceId);
    for (LANGID language : Languages) {
        if (FAILED(result)) break;
        result = profiles->EnableLanguageProfileByDefault(ServiceId, language, ProfileId, TRUE);
        if (SUCCEEDED(result))
            result = profiles->EnableLanguageProfile(ServiceId, language, ProfileId, TRUE);
    }
    return result;
}
} // namespace

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) module = instance;
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID id, REFIID iid, void** out)
{
    if (!out) return E_POINTER;
    *out = nullptr;
    if (id != ServiceId) return CLASS_E_CLASSNOTAVAILABLE;
    auto* factory = new (std::nothrow) Factory;
    if (!factory) return E_OUTOFMEMORY;
    const HRESULT result = factory->QueryInterface(iid, out);
    factory->Release();
    return result;
}

STDAPI DllCanUnloadNow()
{
    return InterlockedCompareExchange(&objects, 0, 0) == 0 ? S_OK : S_FALSE;
}

STDAPI DllRegisterServer()
{
    wchar_t dll[32768];
    DWORD length = GetModuleFileNameW(module, dll, ARRAYSIZE(dll));
    if (!length || length == ARRAYSIZE(dll)) return E_FAIL;
    HRESULT com = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (FAILED(com)) return com;
    HRESULT result = RegisterCom(dll);
    if (SUCCEEDED(result)) {
        result = RegisterTsf(true, dll, length);
        if (FAILED(result)) RegisterTsf(false, nullptr, 0);
    }
    if (FAILED(result)) RegDeleteTreeW(HKEY_LOCAL_MACHINE, RegistryPath);
    CoUninitialize();
    return result;
}

STDAPI DllUnregisterServer()
{
    HRESULT com = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (FAILED(com)) return com;
    HRESULT result = RegisterTsf(false, nullptr, 0);
    const LONG removal = RegDeleteTreeW(HKEY_LOCAL_MACHINE, RegistryPath);
    CoUninitialize();
    if (removal != ERROR_SUCCESS && removal != ERROR_FILE_NOT_FOUND) return HRESULT_FROM_WIN32(removal);
    return result;
}
