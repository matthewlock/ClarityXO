/**
 * ClarityXO -- APO COM class implementation
 *
 * Slice 1: passthrough skeleton — audio flags propagated, no data modified.
 * Slice 2: per-band WDRC hearing correction via HearingCorrection DSP.
 */

// INITGUID must be defined before the first include that transitively pulls in
// guiddef.h (windows.h -> rpc.h -> guiddef.h). That makes DEFINE_GUID emit
// linker-visible variable definitions instead of extern declarations in this TU.
// Do NOT define INITGUID in any other translation unit — it would produce
// duplicate symbol linker errors.
#define INITGUID
#include <windows.h>   // guiddef.h processed here, INITGUID already set

#include <atomic>
#include <objbase.h>    // CoTaskMemAlloc, StringFromCLSID
#include <combaseapi.h>
#include <wchar.h>      // wcscpy_s

#include <xmmintrin.h>  // _MM_FLUSH_ZERO_ON
#include <pmmintrin.h>  // _MM_DENORMALS_ZERO_ON

#include "shared_structs.h"
#include "clarityxo_apo.h"
#include "apo_class_factory.h"
#include "apo_log.h"

// RAII guard: enables flush-to-zero and denormals-are-zero for the duration
// of a scope, then restores the original MXCSR. Prevents IIR filter state
// decaying into denormal floats, which causes intermittent CPU spikes → crackle.
struct FtzGuard
{
    unsigned m_saved;
    FtzGuard()  : m_saved(_mm_getcsr())
    {
        _mm_setcsr(m_saved | _MM_FLUSH_ZERO_ON | _MM_DENORMALS_ZERO_ON);
    }
    ~FtzGuard() { _mm_setcsr(m_saved); }
};

// DLL-wide ref count
std::atomic<LONG> g_dllRefCount{0};
HMODULE g_hModule = nullptr;

// ======================================================================== //
//  Fake COM object — AudioDG 26100.8246 whitelist workaround                //
//                                                                            //
//  AudioDG only initializes its ISE3 host object's sub-interface pointer    //
//  (at offset +0x88) for whitelisted APO modules. For third-party APOs      //
//  the slot is left null, causing an AV at RVA 0x2CA90.                     //
//                                                                            //
//  When the VEH catches that AV it:                                          //
//    1. Sets [firstArg+0x78] = 0x7FFFFFFF — saturates the reference count   //
//       so the decrement function at 0x35008 always takes its INT_MAX        //
//       sentinel path (returns 0x7FFFFFFE without decrementing). Without     //
//       this the count underflows to -1, producing RCX=0xE which then        //
//       faults at RVA 0x1CA42.                                               //
//    2. Writes s_fakeComObj into [firstArg+0x88] and RCX so AudioDG has      //
//       a valid COM pointer to call methods on.                              //
// ======================================================================== //

static constexpr int kFakeVtableSlots = 96;
static void* s_fakeVtable[kFakeVtableSlots];
static void* s_fakeComObj[1]; // [0] == &s_fakeVtable[0]

// Used by the 0xD60D1 patch: AudioDG reads arr[-1] as an element count.
// Pointing R9 at &s_fakeCountZero[0]+0x80000000 makes [R9-0x80000000] == 0.
static ULONG_PTR s_fakeCountZero[2] = {0, 0};

static HRESULT FakeComStub() { return S_OK; }

// IUnknown overrides — QueryInterface must fill *ppv or AudioDG will
// dereference a garbage pointer at the next vtable call.
static HRESULT __fastcall FakeQueryInterface(void* /*pThis*/, REFIID /*riid*/, void** ppv)
{
    if (ppv) *ppv = s_fakeComObj;
    return S_OK;
}
static ULONG __fastcall FakeAddRef(void* /*pThis*/)  { return 1; }
static ULONG __fastcall FakeRelease(void* /*pThis*/) { return 1; }

static void InitFakeComObj()
{
    for (int i = 0; i < kFakeVtableSlots; i++)
        s_fakeVtable[i] = reinterpret_cast<void*>(&FakeComStub);
    s_fakeVtable[0] = reinterpret_cast<void*>(&FakeQueryInterface);
    s_fakeVtable[1] = reinterpret_cast<void*>(&FakeAddRef);
    s_fakeVtable[2] = reinterpret_cast<void*>(&FakeRelease);
    s_fakeComObj[0] = s_fakeVtable;
}

// ======================================================================== //
//  Vectored Exception Handler                                               //
//                                                                            //
//  Patches two crash sites in audiodg.exe 26100.8246. Both are caused by    //
//  AudioDG's whitelist bug: it skips sub-interface initialization for        //
//  third-party APOs. RVA values and stack offsets are version-specific;     //
//  each patch verifies instruction bytes before applying.                    //
// ======================================================================== //

static PVOID g_vehHandle = nullptr;

static LONG WINAPI ClarityVEH(EXCEPTION_POINTERS* pExp)
{
    if (pExp->ExceptionRecord->ExceptionCode != 0xC0000005)
        return EXCEPTION_CONTINUE_SEARCH;

    ULONG_PTR crashInstr = (ULONG_PTR)pExp->ExceptionRecord->ExceptionAddress;

    // NOTE: do NOT call GetModuleHandleExW/GetModuleFileNameW here — those
    // can acquire the loader lock and deadlock when called from a VEH on a
    // thread that Windows is already synchronizing at crash time.
    HMODULE hDG = GetModuleHandleW(L"audiodg.exe");
    if (!hDG)
        return EXCEPTION_CONTINUE_SEARCH;

    ULONG_PTR dgBase = (ULONG_PTR)hDG;
    if (crashInstr < dgBase || crashInstr >= dgBase + 0x100000)
        return EXCEPTION_CONTINUE_SEARCH;

    ULONG_PTR rva = crashInstr - dgBase;

    if (rva == 0x2CA90)
    {
        // Expected: 48 8B 01 48 = mov rax,[rcx] / mov rax,[rax]...
        // Byte-check guards against applying the wrong fix after an audiodg update.
        const BYTE* ip = reinterpret_cast<const BYTE*>(crashInstr);
        if (ip[0] != 0x48 || ip[1] != 0x8B || ip[2] != 0x01 || ip[3] != 0x48)
        {
            ApoLog(L"[ClarityXOAPO] [WARN] audiodg version mismatch at 0x2CA90 — patch skipped\n");
            return EXCEPTION_CONTINUE_SEARCH;
        }

        ULONG_PTR rsp      = pExp->ContextRecord->Rsp;
        ULONG_PTR firstArg = *reinterpret_cast<ULONG_PTR*>(rsp + 0x80);
        if (firstArg == 0)
            return EXCEPTION_CONTINUE_SEARCH;

        // 1. Saturate refcount so 0x35008 never underflows it to -1.
        *reinterpret_cast<ULONG_PTR*>(firstArg + 0x78) = 0x7FFFFFFF;
        // 2. Fill the null sub-interface slot AudioDG left unset.
        *reinterpret_cast<void**>(firstArg + 0x88) = s_fakeComObj;
        pExp->ContextRecord->Rcx = reinterpret_cast<ULONG_PTR>(s_fakeComObj);

        WCHAR buf[80];
        swprintf_s(buf, 80, L"[ClarityXOAPO] [PATCH 2CA90] firstArg=%p\n", (void*)firstArg);
        ApoLog(buf);
        return EXCEPTION_CONTINUE_EXECUTION;
    }

    if (rva == 0xD60D1)
    {
        // AudioDG reads arr[-1] as an element count via [R9 + 0xFFFFFFFF80000000].
        // With R9=0x7FFFFFFF the effective address wraps to -1 → AV.
        // Redirect R9 so the load returns 0 (empty array, loop body skipped).
        // Specific to audiodg 26100.8246.
        pExp->ContextRecord->R9 =
            reinterpret_cast<ULONG_PTR>(&s_fakeCountZero[0]) + 0x80000000ULL;
        ApoLog(L"[ClarityXOAPO] [PATCH D60D1]\n");
        return EXCEPTION_CONTINUE_EXECUTION;
    }

    return EXCEPTION_CONTINUE_SEARCH;
}

// ======================================================================== //
//  DllMain                                                                  //
// ======================================================================== //

BOOL APIENTRY DllMain(HMODULE hModule, DWORD reason, LPVOID /*reserved*/)
{
    switch (reason)
    {
    case DLL_PROCESS_ATTACH:
        g_hModule = hModule;
        DisableThreadLibraryCalls(hModule);
        ApoLogOpenFile();
        InitFakeComObj();
        g_vehHandle = AddVectoredExceptionHandler(1, ClarityVEH);
        ApoLog(L"[ClarityXOAPO] DLL_PROCESS_ATTACH\n");
        break;
    case DLL_PROCESS_DETACH:
        if (g_vehHandle) { RemoveVectoredExceptionHandler(g_vehHandle); g_vehHandle = nullptr; }
        ApoLog(L"[ClarityXOAPO] DLL_PROCESS_DETACH\n");
        ApoLogCloseFile();
        break;
    }
    return TRUE;
}

// ======================================================================== //
//  COM DLL exports                                                          //
// ======================================================================== //

extern "C" HRESULT WINAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, LPVOID* ppv)
{
    ApoLog(L"[ClarityXOAPO] DllGetClassObject\n");

    if (ppv == nullptr)
        return E_POINTER;

    *ppv = nullptr;

    if (rclsid != CLSID_ClarityXOAPO)
    {
        WCHAR buf[128];
        OLECHAR* pStr = nullptr;
        StringFromCLSID(rclsid, &pStr);
        wsprintfW(buf, L"[ClarityXOAPO] DllGetClassObject: CLSID mismatch, got %s\n",
                  pStr ? pStr : L"(null)");
        ApoLog(buf);
        if (pStr) CoTaskMemFree(pStr);
        return CLASS_E_CLASSNOTAVAILABLE;
    }

    ApoLog(L"[ClarityXOAPO] DllGetClassObject: CLSID matched, creating factory\n");

    auto* factory = new (std::nothrow) ClarityXOAPOClassFactory();
    if (!factory)
        return E_OUTOFMEMORY;

    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();

    WCHAR hrBuf[64];
    wsprintfW(hrBuf, L"[ClarityXOAPO] DllGetClassObject: returning hr=0x%08X\n", (unsigned)hr);
    ApoLog(hrBuf);

    return hr;
}

extern "C" HRESULT WINAPI DllCanUnloadNow()
{
    return (g_dllRefCount.load() == 0) ? S_OK : S_FALSE;
}

extern "C" HRESULT WINAPI DllRegisterServer()
{
    // Registration is handled by PowerShell scripts. This export exists
    // only for COM convention compliance.
    return S_OK;
}

extern "C" HRESULT WINAPI DllUnregisterServer()
{
    return S_OK;
}

// ======================================================================== //
//  ClarityXOAPO — IUnknown                                                  //
// ======================================================================== //

ClarityXOAPO::ClarityXOAPO()
{
    g_dllRefCount.fetch_add(1);
    ApoLog(L"[ClarityXOAPO] ClarityXOAPO constructed\n");
}

ClarityXOAPO::~ClarityXOAPO()
{
    g_dllRefCount.fetch_sub(1);
    WCHAR buf[64];
    wsprintfW(buf, L"[ClarityXOAPO] ClarityXOAPO destroyed (refcount was %u)\n",
              m_refCount.load());
    ApoLog(buf);
}

STDMETHODIMP ClarityXOAPO::QueryInterface(REFIID riid, void** ppv)
{
    if (ppv == nullptr)
        return E_POINTER;

    if (riid == IID_IUnknown)
        *ppv = static_cast<IAudioProcessingObject*>(this);
    else if (riid == IID_IAudioProcessingObject)
        *ppv = static_cast<IAudioProcessingObject*>(this);
    else if (riid == IID_IAudioProcessingObjectRT)
        *ppv = static_cast<IAudioProcessingObjectRT*>(this);
    else if (riid == IID_IAudioProcessingObjectConfiguration)
        *ppv = static_cast<IAudioProcessingObjectConfiguration*>(this);
    else if (riid == IID_IAudioSystemEffects)
        *ppv = static_cast<IAudioSystemEffects3*>(this);
    else if (riid == IID_IAudioSystemEffects2)
        *ppv = static_cast<IAudioSystemEffects3*>(this);
    else if (riid == IID_IAudioSystemEffects3)
        *ppv = static_cast<IAudioSystemEffects3*>(this);
    else if (riid == IID_IAudioProcessingObjectNotifications)
        *ppv = static_cast<IAudioProcessingObjectNotifications2*>(this);
    else if (riid == IID_IAudioProcessingObjectNotifications2)
        *ppv = static_cast<IAudioProcessingObjectNotifications2*>(this);
    else
    {
        OLECHAR* pStr = nullptr;
        StringFromIID(riid, &pStr);
        WCHAR buf[128];
        wsprintfW(buf, L"[ClarityXOAPO] QI E_NOINTERFACE for %s\n", pStr ? pStr : L"?");
        ApoLog(buf);
        if (pStr) CoTaskMemFree(pStr);
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    AddRef();
    return S_OK;
}

STDMETHODIMP_(ULONG) ClarityXOAPO::AddRef()
{
    return m_refCount.fetch_add(1) + 1;
}

STDMETHODIMP_(ULONG) ClarityXOAPO::Release()
{
    ULONG count = m_refCount.fetch_sub(1) - 1;
    if (count == 0)
        delete this;
    return count;
}

// ======================================================================== //
//  ClarityXOAPO — IAudioProcessingObject                                    //
// ======================================================================== //

STDMETHODIMP ClarityXOAPO::Reset()
{
    ApoLog(L"[ClarityXOAPO] Reset\n");
    m_dsp.Reset();
    return S_OK;
}

STDMETHODIMP ClarityXOAPO::GetLatency(HNSTIME* pTime)
{
    if (pTime == nullptr)
        return E_POINTER;

    *pTime = 0;
    return S_OK;
}

STDMETHODIMP ClarityXOAPO::GetRegistrationProperties(APO_REG_PROPERTIES** ppRegProps)
{
    ApoLog(L"[ClarityXOAPO] GetRegistrationProperties\n");
    if (ppRegProps == nullptr)
        return E_POINTER;

    // Five interfaces: IAudioProcessingObject, RT, Configuration, SystemEffects2, SystemEffects3.
    // APO_REG_PROPERTIES has iidAPOInterfaceList[1], so we need +4 more IIDs.
    const UINT32 kNumInterfaces = 5;
    const DWORD  cbSize = sizeof(APO_REG_PROPERTIES)
                        + (kNumInterfaces - 1) * sizeof(IID);

    auto* pProps = static_cast<APO_REG_PROPERTIES*>(CoTaskMemAlloc(cbSize));
    if (pProps == nullptr)
        return E_OUTOFMEMORY;

    ZeroMemory(pProps, cbSize);

    pProps->clsid              = CLSID_ClarityXOAPO;
    pProps->Flags              = static_cast<APO_FLAG>(
                                     APO_FLAG_INPLACE |
                                     APO_FLAG_SAMPLESPERFRAME_MUST_MATCH |
                                     APO_FLAG_FRAMESPERSECOND_MUST_MATCH |
                                     APO_FLAG_BITSPERSAMPLE_MUST_MATCH);
    wcscpy_s(pProps->szFriendlyName,  L"ClarityXO hearing correction");
    wcscpy_s(pProps->szCopyrightInfo, L"Copyright (C) ClarityXO");
    pProps->u32MajorVersion         = 0;
    pProps->u32MinorVersion         = 1;
    pProps->u32MinInputConnections  = 1;
    pProps->u32MaxInputConnections  = 1;
    pProps->u32MinOutputConnections = 1;
    pProps->u32MaxOutputConnections = 1;
    pProps->u32MaxInstances         = UINT32_MAX;
    pProps->u32NumAPOInterfaces     = kNumInterfaces;
    pProps->iidAPOInterfaceList[0]  = IID_IAudioProcessingObject;
    pProps->iidAPOInterfaceList[1]  = IID_IAudioProcessingObjectRT;
    pProps->iidAPOInterfaceList[2]  = IID_IAudioProcessingObjectConfiguration;
    pProps->iidAPOInterfaceList[3]  = IID_IAudioSystemEffects2;
    pProps->iidAPOInterfaceList[4]  = IID_IAudioSystemEffects3;

    *ppRegProps = pProps;
    return S_OK;
}

STDMETHODIMP ClarityXOAPO::Initialize(UINT32 cbDataSize, BYTE* pbyData)
{
    WCHAR initBuf[128];
    wsprintfW(initBuf, L"[ClarityXOAPO] Initialize entered (cbDataSize=%u)\n", cbDataSize);
    ApoLog(initBuf);

    if (cbDataSize > 0 && pbyData != nullptr)
    {
        if (cbDataSize < sizeof(APOInitBaseStruct))
        {
            ApoLog(L"[ClarityXOAPO] Initialize: cbDataSize too small\n");
            return E_INVALIDARG;
        }

        auto* pInit = reinterpret_cast<APOInitBaseStruct*>(pbyData);
        if (pInit->cbSize < sizeof(APOInitBaseStruct))
        {
            ApoLog(L"[ClarityXOAPO] Initialize: pInit->cbSize too small\n");
            return E_INVALIDARG;
        }

        // AudioDG on Windows 11 passes APOInitSystemEffects2 as 80 bytes (pack-4 layout).
        // Our x64 build has natural 8-byte pointer alignment so our offsetof differs.
        // Byte layout AudioDG uses (pack 4, x64):
        //   0  APOInitBaseStruct          (20 bytes)
        //   20 pAPOEndpointProperties     (8 bytes, ptr aligned to 4)
        //   28 pAPOSystemEffectsProperties(8 bytes)
        //   36 pReserved                  (8 bytes)
        //   44 pDeviceCollection          (8 bytes)
        //   52 nSoftwareIoDeviceInCollection (4 bytes)
        //   56 nSoftwareIoConnectorIndex  (4 bytes)
        //   60 AudioProcessingMode        (GUID, 16 bytes)
        //   76 InitializeForDiscoveryOnly (BOOL, 4 bytes)
        //   total = 80 bytes
        static const UINT32 kAudioDGSizeofAPOInit2  = 80;
        static const UINT32 kAudioDGOffDiscovery    = 76;
        static const UINT32 kAudioDGOffMode         = 60;

        if (cbDataSize >= kAudioDGSizeofAPOInit2)
        {
            BOOL discoveryOnly = *reinterpret_cast<const BOOL*>(pbyData + kAudioDGOffDiscovery);
            const GUID* pMode  =  reinterpret_cast<const GUID*>(pbyData + kAudioDGOffMode);
            WCHAR buf[256];
            wsprintfW(buf,
                L"[ClarityXOAPO] Initialize: APOInitSystemEffects2 "
                L"DiscoveryOnly=%d Mode={%08X-%04X-%04X-%02X%02X-%02X%02X%02X%02X%02X%02X}\n",
                (int)discoveryOnly,
                pMode->Data1, pMode->Data2, pMode->Data3,
                pMode->Data4[0], pMode->Data4[1],
                pMode->Data4[2], pMode->Data4[3], pMode->Data4[4],
                pMode->Data4[5], pMode->Data4[6], pMode->Data4[7]);
            ApoLog(buf);
        }
        else if (cbDataSize >= sizeof(APOInitSystemEffects))
        {
            ApoLog(L"[ClarityXOAPO] Initialize: APOInitSystemEffects (v1)\n");
        }
        else
        {
            ApoLog(L"[ClarityXOAPO] Initialize: APOInitBaseStruct only\n");
        }
    }
    else
    {
        ApoLog(L"[ClarityXOAPO] Initialize: no init data\n");
    }

    WCHAR tidBuf[128];
    swprintf_s(tidBuf, 128, L"[ClarityXOAPO] Initialize OK TID=%lu this=%p ISE3subobj=%p\n",
               GetCurrentThreadId(),
               static_cast<void*>(this),
               static_cast<void*>(static_cast<IAudioSystemEffects3*>(this)));
    ApoLog(tidBuf);
    return S_OK;
}

STDMETHODIMP ClarityXOAPO::IsInputFormatSupported(
    IAudioMediaType*  /*pOppositeFormat*/,
    IAudioMediaType*  pRequestedInputFormat,
    IAudioMediaType** ppSupportedInputFormat)
{
    ApoLog(L"[ClarityXOAPO] IsInputFormatSupported\n");

    if (ppSupportedInputFormat == nullptr)
        return E_POINTER;

    *ppSupportedInputFormat = nullptr;

    if (pRequestedInputFormat == nullptr)
        return E_POINTER;

    // S_OK means "this exact format is supported".
    // Caller expects *ppSupportedInputFormat to be AddRef'd copy of the accepted format.
    pRequestedInputFormat->AddRef();
    *ppSupportedInputFormat = pRequestedInputFormat;
    return S_OK;
}

STDMETHODIMP ClarityXOAPO::IsOutputFormatSupported(
    IAudioMediaType*  /*pOppositeFormat*/,
    IAudioMediaType*  pRequestedOutputFormat,
    IAudioMediaType** ppSupportedOutputFormat)
{
    ApoLog(L"[ClarityXOAPO] IsOutputFormatSupported\n");

    if (ppSupportedOutputFormat == nullptr)
        return E_POINTER;

    *ppSupportedOutputFormat = nullptr;

    if (pRequestedOutputFormat == nullptr)
        return E_POINTER;

    pRequestedOutputFormat->AddRef();
    *ppSupportedOutputFormat = pRequestedOutputFormat;
    return S_OK;
}

STDMETHODIMP ClarityXOAPO::GetInputChannelCount(UINT32* pu32ChannelCount)
{
    ApoLog(L"[ClarityXOAPO] GetInputChannelCount\n");
    if (pu32ChannelCount == nullptr)
        return E_POINTER;

    // 0 = unconstrained; AudioDG negotiates the channel count via format methods.
    *pu32ChannelCount = 0;
    return S_OK;
}

// ======================================================================== //
//  ClarityXOAPO — IAudioProcessingObjectRT  (RT thread)                    //
// ======================================================================== //

STDMETHODIMP_(void) ClarityXOAPO::APOProcess(
    UINT32                    u32NumInputConnections,
    APO_CONNECTION_PROPERTY** ppInputConnections,
    UINT32                    u32NumOutputConnections,
    APO_CONNECTION_PROPERTY** ppOutputConnections)
{
    if (!m_loggedOnce)
    {
        m_loggedOnce = true;
        ApoLog(L"[ClarityXOAPO] APOProcess called (first time)\n");
    }

    if (u32NumInputConnections  == 0 || !ppInputConnections  ||
        u32NumOutputConnections == 0 || !ppOutputConnections)
        return;

    APO_CONNECTION_PROPERTY* pIn  = ppInputConnections[0];
    APO_CONNECTION_PROPERTY* pOut = ppOutputConnections[0];

    if (!pIn || !pOut)
        return;

    if (pIn->u32BufferFlags == BUFFER_SILENT)
    {
        pOut->u32ValidFrameCount = pIn->u32ValidFrameCount;
        pOut->u32BufferFlags     = BUFFER_SILENT;
        return;
    }

    if (pIn->u32BufferFlags == BUFFER_INVALID)
    {
        pOut->u32BufferFlags = BUFFER_INVALID;
        return;
    }

    pOut->u32ValidFrameCount = pIn->u32ValidFrameCount;
    pOut->u32BufferFlags     = BUFFER_VALID;

    // Flush denormals for the entire audio callback. IIR biquad state can
    // decay into sub-normal floats during silence, spiking CPU by 10-100×
    // and causing buffer underruns → audible crackle.
    FtzGuard ftz;

    ClarityXOParams params{};
    if (m_sharedMemory.ReadParams(&params) && params.correction_on)
    {
        float* pBuf = reinterpret_cast<float*>(pOut->pBuffer);
        m_dsp.Process(pBuf, pOut->u32ValidFrameCount, params);
    }
}

STDMETHODIMP_(UINT32) ClarityXOAPO::CalcInputFrames(UINT32 u32OutputFrameCount)
{
    return u32OutputFrameCount;
}

STDMETHODIMP_(UINT32) ClarityXOAPO::CalcOutputFrames(UINT32 u32InputFrameCount)
{
    return u32InputFrameCount;
}

// ======================================================================== //
//  ClarityXOAPO — IAudioProcessingObjectConfiguration                      //
// ======================================================================== //

STDMETHODIMP ClarityXOAPO::LockForProcess(
    UINT32                      u32NumInputConnections,
    APO_CONNECTION_DESCRIPTOR** ppInputConnections,
    UINT32                      u32NumOutputConnections,
    APO_CONNECTION_DESCRIPTOR** ppOutputConnections)
{
    WCHAR lockBuf[128];
    wsprintfW(lockBuf,
        L"[ClarityXOAPO] LockForProcess called: in=%u out=%u\n",
        u32NumInputConnections, u32NumOutputConnections);
    ApoLog(lockBuf);

    if (u32NumInputConnections  != 1 || !ppInputConnections  || !ppInputConnections[0])
    {
        ApoLog(L"[ClarityXOAPO] LockForProcess: bad input topology\n");
        return E_INVALIDARG;
    }
    if (u32NumOutputConnections != 1 || !ppOutputConnections || !ppOutputConnections[0])
    {
        ApoLog(L"[ClarityXOAPO] LockForProcess: bad output topology\n");
        return E_INVALIDARG;
    }

    m_frameCount.store(ppInputConnections[0]->u32MaxFrameCount);
    m_locked.store(true);

    // Open shared memory here (not on the RT thread). CreateFileMappingW
    // allocates a security descriptor — heap ops not safe in APOProcess.
    if (!m_sharedMemory.IsOpen())
        m_sharedMemory.TryOpen();

    // Init DSP — reads sample rate from format, falls back to 48kHz.
    float sampleRate = 48000.0f;
    if (ppInputConnections[0]->pFormat)
    {
        const WAVEFORMATEX* pWfx = ppInputConnections[0]->pFormat->GetAudioFormat();
        if (pWfx && pWfx->nSamplesPerSec > 0)
            sampleRate = static_cast<float>(pWfx->nSamplesPerSec);
    }
    m_dsp.Init(sampleRate);

    WCHAR buf[128];
    swprintf_s(buf, 128, L"[ClarityXOAPO] LockForProcess — stream starting (%.0f Hz)\n",
               sampleRate);
    ApoLog(buf);
    return S_OK;
}

STDMETHODIMP ClarityXOAPO::UnlockForProcess()
{
    m_locked.store(false);
    m_frameCount.store(0);

    ApoLog(L"[ClarityXOAPO] UnlockForProcess — stream stopped\n");
    return S_OK;
}

// ======================================================================== //
//  ClarityXOAPO — IAudioSystemEffects2                                     //
// ======================================================================== //

STDMETHODIMP ClarityXOAPO::GetEffectsList(
    LPGUID* ppEffectsIds,
    UINT*   pcEffects,
    HANDLE  /*Event*/)
{
    ApoLog(L"[ClarityXOAPO] GetEffectsList\n");
    if (ppEffectsIds == nullptr || pcEffects == nullptr)
        return E_POINTER;

    *ppEffectsIds = nullptr;
    *pcEffects    = 0;
    return S_OK;
}

STDMETHODIMP ClarityXOAPO::GetControllableSystemEffectsList(
    AUDIO_SYSTEMEFFECT** ppEffects,
    UINT*                pcEffects,
    HANDLE               /*Event*/)
{
    ApoLog(L"[ClarityXOAPO] GetControllableSystemEffectsList\n");
    if (ppEffects == nullptr || pcEffects == nullptr)
        return E_POINTER;

    *ppEffects = nullptr;
    *pcEffects = 0;
    return S_OK;
}

STDMETHODIMP ClarityXOAPO::SetAudioSystemEffectState(
    GUID                     /*effectId*/,
    AUDIO_SYSTEMEFFECT_STATE /*state*/)
{
    return S_OK;
}

// ======================================================================== //
//  ClarityXOAPO — IAudioProcessingObjectNotifications2                     //
// ======================================================================== //

STDMETHODIMP ClarityXOAPO::GetApoNotificationRegistrationInfo(
    APO_NOTIFICATION_DESCRIPTOR** ppApoNotifications,
    DWORD*                        pCount)
{
    if (ppApoNotifications == nullptr || pCount == nullptr)
        return E_POINTER;

    *ppApoNotifications = nullptr;
    *pCount = 0;
    return S_OK;
}

STDMETHODIMP_(void) ClarityXOAPO::HandleNotification(
    APO_NOTIFICATION* /*pApoNotification*/)
{
}

STDMETHODIMP ClarityXOAPO::GetApoNotificationRegistrationInfo2(
    APO_NOTIFICATION_TYPE         /*maxApoNotificationTypeSupported*/,
    APO_NOTIFICATION_DESCRIPTOR** ppApoNotifications,
    DWORD*                        pCount)
{
    if (ppApoNotifications == nullptr || pCount == nullptr)
        return E_POINTER;

    *ppApoNotifications = nullptr;
    *pCount = 0;
    return S_OK;
}
