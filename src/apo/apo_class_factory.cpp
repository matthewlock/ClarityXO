/**
 * ClarityXO -- COM class factory implementation
 */

#include <windows.h>
#include <new>          // std::nothrow
#include <wchar.h>

#include "apo_class_factory.h"
#include "clarityxo_apo.h"

// ======================================================================== //
//  ClarityXOAPOClassFactory — IUnknown                                       //
// ======================================================================== //

STDMETHODIMP ClarityXOAPOClassFactory::QueryInterface(REFIID riid, void** ppv)
{
    if (ppv == nullptr)
        return E_POINTER;

    if (riid == IID_IUnknown || riid == IID_IClassFactory)
    {
        *ppv = static_cast<IClassFactory*>(this);
        AddRef();
        return S_OK;
    }

    *ppv = nullptr;
    return E_NOINTERFACE;
}

STDMETHODIMP_(ULONG) ClarityXOAPOClassFactory::AddRef()
{
    return m_refCount.fetch_add(1) + 1;
}

STDMETHODIMP_(ULONG) ClarityXOAPOClassFactory::Release()
{
    ULONG count = m_refCount.fetch_sub(1) - 1;
    if (count == 0)
        delete this;
    return count;
}

// ======================================================================== //
//  ClarityXOAPOClassFactory — IClassFactory                                  //
// ======================================================================== //

STDMETHODIMP ClarityXOAPOClassFactory::CreateInstance(
    IUnknown* pUnkOuter,
    REFIID    riid,
    void**    ppv)
{
    if (ppv == nullptr)
        return E_POINTER;

    *ppv = nullptr;

    // AudioDG aggregates APOs — pUnkOuter will be non-null. We don't implement
    // the full COM aggregation delegation pattern but we must not reject it.
    // Our ref-counting is self-contained; AudioDG manages APO lifetime directly.
    (void)pUnkOuter;

    auto* apo = new (std::nothrow) ClarityXOAPO();
    if (!apo)
        return E_OUTOFMEMORY;

    HRESULT hr = apo->QueryInterface(riid, ppv);
    apo->Release();
    return hr;
}

STDMETHODIMP ClarityXOAPOClassFactory::LockServer(BOOL fLock)
{
    if (fLock)
        InterlockedIncrement(reinterpret_cast<volatile LONG*>(&g_dllRefCount));
    else
        InterlockedDecrement(reinterpret_cast<volatile LONG*>(&g_dllRefCount));
    return S_OK;
}
