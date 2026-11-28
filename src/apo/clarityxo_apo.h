/**
 * ClarityXO -- APO COM class declaration
 *
 * ClarityXOAPO implements the COM interfaces required by AudioDG:
 *
 *   IAudioProcessingObject          -- lifecycle: Initialize, format negotiation
 *   IAudioProcessingObjectRT        -- hot path: APOProcess (runs on RT thread)
 *   IAudioProcessingObjectConfiguration -- LockForProcess / UnlockForProcess
 *   IAudioSystemEffects3            -- required by AudioDG on Windows 11
 *   IAudioProcessingObjectNotifications2 -- required by AudioDG build 26200+
 *
 * Audio path: 10-band WDRC peaking EQ with per-band bandpass envelope
 * detection, half-gain rule, gain smoothing, attenuation-only balance,
 * and a brick-wall limiter at -1 dBFS.
 */

#pragma once

#include <windows.h>
#include <unknwn.h>
#include <atomic>
#include <audioenginebaseapo.h>
#include <AudioAPOTypes.h>
#include <audioengineextensionapo.h>  // IAudioSystemEffects3 (Windows 11+)

#include "shared_structs.h"
#include "ipc/shared_memory_reader.h"
#include "dsp/hearing_correction.h"

// CLSID_ClarityXOAPO — {20C37218-53A3-4001-A7B4-2D6CDBCAAA5A}
// When INITGUID is defined (in this TU only) this expands to a
// variable definition. In all other TUs it expands to an extern declaration.
DEFINE_GUID(CLSID_ClarityXOAPO,
    0x20c37218, 0x53a3, 0x4001,
    0xa7, 0xb4, 0x2d, 0x6c, 0xdb, 0xca, 0xaa, 0x5a);

// DLL-wide ref count. DllCanUnloadNow returns S_OK when this reaches 0.
extern std::atomic<LONG> g_dllRefCount;

class ClarityXOAPO :
    public IAudioProcessingObject,
    public IAudioProcessingObjectRT,
    public IAudioProcessingObjectConfiguration,
    public IAudioSystemEffects3,                   // inherits IAudioSystemEffects2 and IAudioSystemEffects
    public IAudioProcessingObjectNotifications2    // inherits IAudioProcessingObjectNotifications
{
public:
    ClarityXOAPO();
    ~ClarityXOAPO();

    // ------------------------------------------------------------------ //
    //  IUnknown                                                           //
    // ------------------------------------------------------------------ //
    STDMETHODIMP         QueryInterface(REFIID riid, void** ppv)  override;
    STDMETHODIMP_(ULONG) AddRef()                                 override;
    STDMETHODIMP_(ULONG) Release()                                override;

    // ------------------------------------------------------------------ //
    //  IAudioProcessingObject                                             //
    // ------------------------------------------------------------------ //

    // Reset DSP state (called when stream transitions out of passthrough).
    STDMETHODIMP Reset() override;

    // Return 0 — passthrough adds no latency.
    STDMETHODIMP GetLatency(HNSTIME* pTime) override;

    // Return registration properties (flags, friendly name, IID list).
    // Allocated with CoTaskMemAlloc; caller must CoTaskMemFree.
    STDMETHODIMP GetRegistrationProperties(APO_REG_PROPERTIES** ppRegProps) override;

    // Called once after COM instantiation with optional init data.
    STDMETHODIMP Initialize(UINT32 cbDataSize, BYTE* pbyData) override;

    // Format negotiation. For Slice 1 we accept any non-null format.
    STDMETHODIMP IsInputFormatSupported(
        IAudioMediaType*  pOppositeFormat,
        IAudioMediaType*  pRequestedInputFormat,
        IAudioMediaType** ppSupportedInputFormat) override;

    STDMETHODIMP IsOutputFormatSupported(
        IAudioMediaType*  pOppositeFormat,
        IAudioMediaType*  pRequestedOutputFormat,
        IAudioMediaType** ppSupportedOutputFormat) override;

    // Return 0 — unconstrained channel count (negotiated by format methods).
    STDMETHODIMP GetInputChannelCount(UINT32* pu32ChannelCount) override;

    // ------------------------------------------------------------------ //
    //  IAudioProcessingObjectRT  (hot path — runs on AudioDG RT thread)  //
    // ------------------------------------------------------------------ //

    // Passthrough: propagates buffer flags and frame count, no data copy.
    // Shared memory is opened in LockForProcess (non-RT thread); APOProcess
    // is fully RT-safe — no syscalls, no allocations.
    STDMETHODIMP_(void) APOProcess(
        UINT32                    u32NumInputConnections,
        APO_CONNECTION_PROPERTY** ppInputConnections,
        UINT32                    u32NumOutputConnections,
        APO_CONNECTION_PROPERTY** ppOutputConnections) override;

    // 1:1 passthrough — output frame count == input frame count.
    STDMETHODIMP_(UINT32) CalcInputFrames(UINT32 u32OutputFrameCount)  override;
    STDMETHODIMP_(UINT32) CalcOutputFrames(UINT32 u32InputFrameCount)  override;

    // ------------------------------------------------------------------ //
    //  IAudioProcessingObjectConfiguration                               //
    // ------------------------------------------------------------------ //

    // Called by AudioDG before starting the stream. Validates connection
    // topology (1 input, 1 output) and stores the frame count.
    STDMETHODIMP LockForProcess(
        UINT32                    u32NumInputConnections,
        APO_CONNECTION_DESCRIPTOR** ppInputConnections,
        UINT32                    u32NumOutputConnections,
        APO_CONNECTION_DESCRIPTOR** ppOutputConnections) override;

    // Called when the stream stops. Releases locked state.
    STDMETHODIMP UnlockForProcess() override;

    // ------------------------------------------------------------------ //
    //  IAudioSystemEffects2  (GetEffectsList — return empty list)        //
    // ------------------------------------------------------------------ //
    STDMETHODIMP GetEffectsList(
        LPGUID* ppEffectsIds,
        UINT*   pcEffects,
        HANDLE  Event) override;

    // ------------------------------------------------------------------ //
    //  IAudioSystemEffects3  (Windows 11+ — required by AudioDG 26200+)  //
    // ------------------------------------------------------------------ //
    STDMETHODIMP GetControllableSystemEffectsList(
        AUDIO_SYSTEMEFFECT** ppEffects,
        UINT*                pcEffects,
        HANDLE               Event) override;

    STDMETHODIMP SetAudioSystemEffectState(
        GUID                    effectId,
        AUDIO_SYSTEMEFFECT_STATE state) override;

    // ------------------------------------------------------------------ //
    //  IAudioProcessingObjectNotifications2  (Windows 11+ — build 26200) //
    // ------------------------------------------------------------------ //
    STDMETHODIMP GetApoNotificationRegistrationInfo(
        APO_NOTIFICATION_DESCRIPTOR** ppApoNotifications,
        DWORD*                        pCount) override;

    STDMETHODIMP_(void) HandleNotification(
        APO_NOTIFICATION* pApoNotification) override;

    STDMETHODIMP GetApoNotificationRegistrationInfo2(
        APO_NOTIFICATION_TYPE         maxApoNotificationTypeSupported,
        APO_NOTIFICATION_DESCRIPTOR** ppApoNotifications,
        DWORD*                        pCount) override;

private:
    std::atomic<ULONG>  m_refCount{1};
    SharedMemoryReader  m_sharedMemory;
    HearingCorrection   m_dsp;

    // Written by LockForProcess/UnlockForProcess (non-RT), read by APOProcess (RT thread).
    std::atomic<bool>   m_locked{false};
    std::atomic<UINT32> m_frameCount{0};
    bool                m_loggedOnce{false};
};
