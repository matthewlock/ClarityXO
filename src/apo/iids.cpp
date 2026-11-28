/**
 * ClarityXO -- APO COM interface IID definitions
 *
 * The Windows SDK declares APO interface IIDs as `EXTERN_C const IID` in
 * audioenginebaseapo.h — they are NOT defined via DEFINE_GUID and are NOT
 * in any import lib. We must define them ourselves from the IDL uuid values.
 *
 * UUID values are sourced from:
 *   Windows Kits/10/Include/10.0.26100.0/um/audioenginebaseapo.idl
 *
 * Do NOT define INITGUID here — this file must NOT use INITGUID.
 */

#include <windows.h>
#include <initguid.h>   // defines DEFINE_GUID to emit variable definitions

// IAudioProcessingObjectRT  {9E1D6A6D-DDBC-4E95-A4C7-AD64BA37846C}
DEFINE_GUID(IID_IAudioProcessingObjectRT,
    0x9E1D6A6D, 0xDDBC, 0x4E95,
    0xA4, 0xC7, 0xAD, 0x64, 0xBA, 0x37, 0x84, 0x6C);

// IAudioProcessingObjectConfiguration  {0E5ED805-ABA6-49C3-8F9A-2B8C889C4FA8}
DEFINE_GUID(IID_IAudioProcessingObjectConfiguration,
    0x0E5ED805, 0xABA6, 0x49C3,
    0x8F, 0x9A, 0x2B, 0x8C, 0x88, 0x9C, 0x4F, 0xA8);

// IAudioProcessingObject  {FD7F2B29-24D0-4B5C-B177-592C39F9CA10}
DEFINE_GUID(IID_IAudioProcessingObject,
    0xFD7F2B29, 0x24D0, 0x4B5C,
    0xB1, 0x77, 0x59, 0x2C, 0x39, 0xF9, 0xCA, 0x10);

// IAudioSystemEffects  {5FA00F27-ADD6-499A-8A9D-6B98521FA75B}
DEFINE_GUID(IID_IAudioSystemEffects,
    0x5FA00F27, 0xADD6, 0x499A,
    0x8A, 0x9D, 0x6B, 0x98, 0x52, 0x1F, 0xA7, 0x5B);

// IAudioSystemEffects2  {BAFE99D2-7436-44CE-9E0E-4D89AFBFFF56}
DEFINE_GUID(IID_IAudioSystemEffects2,
    0xBAFE99D2, 0x7436, 0x44CE,
    0x9E, 0x0E, 0x4D, 0x89, 0xAF, 0xBF, 0xFF, 0x56);

// IAudioSystemEffects3  {C58B31CD-FC6A-4255-BC1F-AD29BB0A4A17}
// Required by AudioDG on Windows 11 (observed in build 26200).
DEFINE_GUID(IID_IAudioSystemEffects3,
    0xC58B31CD, 0xFC6A, 0x4255,
    0xBC, 0x1F, 0xAD, 0x29, 0xBB, 0x0A, 0x4A, 0x17);

// IAudioProcessingObjectNotifications  {56B0C76F-02FD-4B21-A52E-9F8219FC86E4}
// Required by AudioDG on Windows 11 build 26200+ to proceed past Initialize.
DEFINE_GUID(IID_IAudioProcessingObjectNotifications,
    0x56B0C76F, 0x02FD, 0x4B21,
    0xA5, 0x2E, 0x9F, 0x82, 0x19, 0xFC, 0x86, 0xE4);

// IAudioProcessingObjectNotifications2  {CA2CFBDE-A9D6-4EB0-BC95-C4D026B380F0}
DEFINE_GUID(IID_IAudioProcessingObjectNotifications2,
    0xCA2CFBDE, 0xA9D6, 0x4EB0,
    0xBC, 0x95, 0xC4, 0xD0, 0x26, 0xB3, 0x80, 0xF0);
