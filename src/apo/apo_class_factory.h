/**
 * ClarityXO -- COM class factory for ClarityXOAPO
 *
 * IClassFactory implementation. AudioDG calls DllGetClassObject to obtain
 * this factory, then calls CreateInstance to instantiate ClarityXOAPO.
 *
 * The factory itself is reference-counted but is typically short-lived —
 * AudioDG creates and releases it during APO instantiation.
 */

#pragma once

#include <windows.h>
#include <unknwn.h>
#include <atomic>

class ClarityXOAPOClassFactory : public IClassFactory
{
public:
    // IUnknown
    STDMETHODIMP         QueryInterface(REFIID riid, void** ppv)  override;
    STDMETHODIMP_(ULONG) AddRef()                                 override;
    STDMETHODIMP_(ULONG) Release()                                override;

    // IClassFactory
    STDMETHODIMP CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppv) override;
    STDMETHODIMP LockServer(BOOL fLock)                                       override;

private:
    std::atomic<ULONG> m_refCount{1};
};
