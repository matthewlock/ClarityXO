/**
 * ClarityXO -- Shared memory structure definitions
 *
 * CANONICAL DEFINITION. The C# mirror in SharedStructs.cs must match
 * this layout byte-for-byte. Any change here must be reflected there.
 *
 * This header is included by both the APO DLL (C++) and referenced
 * by the tray app (C# via StructLayout).
 *
 * sizeof(ClarityXOParams) = 92, sizeof(ClarityXOSharedMemory) = 196.
 */

#pragma once

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/* ------------------------------------------------------------------ */
/*  Constants                                                          */
/* ------------------------------------------------------------------ */

// Shared memory mapping name. Global\ prefix required so the mapping
// is visible across sessions (tray = interactive, AudioDG = session 0).
#define CLARITYXO_SHARED_MEM_NAME  L"Global\\ClarityXOSharedMem"
#define CLARITYXO_SHARED_MEM_SIZE  4096   // one page

#define CLARITYXO_NUM_BANDS         10    // 250, 500, 750, 1k, 1.5k, 2k, 3k, 4k, 6k, 8k Hz
#define CLARITYXO_MAX_GAIN_DB      15.0f  // hard cap on per-band gain regardless of audiogram value
#define CLARITYXO_HEARTBEAT_STALE_MS   500
#define CLARITYXO_HEARTBEAT_INTERVAL_MS 100

/* ------------------------------------------------------------------ */
/*  ClarityXOParams — correction parameters (double-buffered)          */
/* ------------------------------------------------------------------ */

/*  Layout (pack=1):
 *    offset  0: correction_on   (uint8)
 *    offset  1: left_enabled    (uint8)
 *    offset  2: right_enabled   (uint8)
 *    offset  3: _pad1           (uint8)
 *    offset  4: balance_db      (float, 4 bytes)
 *    offset  8: strength        (float, 4 bytes)  0.0 = off, 1.0 = full
 *    offset 12: left_bands[10]  (10 * float = 40 bytes)
 *    offset 52: right_bands[10] (10 * float = 40 bytes)
 *    total:  92 bytes
 */
#pragma pack(push, 1)
typedef struct ClarityXOParams {
    uint8_t  correction_on;                        /* 0 or 1 */
    uint8_t  left_enabled;                         /* 0 or 1 */
    uint8_t  right_enabled;                        /* 0 or 1 */
    uint8_t  _pad1;

    float    balance_db;                           /* -12.0 to +12.0 */
    float    strength;                             /* 0.0 to 1.0 */

    float    left_bands[CLARITYXO_NUM_BANDS];    /* clinical dB HL (0..110), 250 Hz .. 8 kHz */
    float    right_bands[CLARITYXO_NUM_BANDS];   /* clinical dB HL (0..110), 250 Hz .. 8 kHz */
} ClarityXOParams;
#pragma pack(pop)

/* ------------------------------------------------------------------ */
/*  ClarityXOSharedMemory — top-level shared memory layout             */
/* ------------------------------------------------------------------ */

/*  Layout (pack=1):
 *    offset  0: generation   (uint32)
 *    offset  4: heartbeat    (uint32)
 *    offset  8: valid        (uint8)
 *    offset  9: _pad[3]      (3 bytes)
 *    offset 12: buffers[0]   (92 bytes)
 *    offset 104: buffers[1]  (92 bytes)
 *    total: 196 bytes
 *
 *  Writer protocol (tray app):
 *    1. Read current generation G (0 or 1).
 *    2. Write new params to buffers[1 - G].
 *    3. Memory fence (MemoryBarrier / _mm_sfence).
 *    4. Atomically write (1 - G) to generation.
 *
 *  Reader protocol (APO):
 *    1. Read generation G.
 *    2. memcpy buffers[G] to a local ClarityXOParams.
 *    3. Use local copy for entire buffer. Never re-read mid-callback.
 */
#pragma pack(push, 1)
typedef struct ClarityXOSharedMemory {
    volatile uint32_t generation;   /* 0 or 1 — active buffer index */
    volatile uint32_t heartbeat;    /* incremented by tray app */
    volatile uint8_t  valid;        /* 1 = tray app running */
    uint8_t  _pad[3];

    ClarityXOParams buffers[2];
} ClarityXOSharedMemory;
#pragma pack(pop)

/* Compile-time size assertions */
#ifdef __cplusplus
static_assert(sizeof(ClarityXOParams) == 92,
    "ClarityXOParams size mismatch -- C# mirror will break");
static_assert(sizeof(ClarityXOSharedMemory) == 196,
    "ClarityXOSharedMemory size mismatch -- C# mirror will break");
#endif

/* ------------------------------------------------------------------ */
/*  APO registration constants                                         */
/* ------------------------------------------------------------------ */

/* APO CLSID — generate a permanent GUID before MVP. */
/* {7B3E8F1A-4C2D-4E9F-B5A6-8D7C1E2F3A4B} */
#define CLARITYXO_APO_CLSID_STRING  L"{20C37218-53A3-4001-A7B4-2D6CDBCAAA5A}"

/*
 * PKEY_FX_ModeEffectClsid — property index 6, NOT 5.
 * Index 5 is PKEY_FX_StreamEffectClsid (SFX) = WRONG processing level.
 * Verify against: audioengineextensionapo.h in the Windows SDK.
 */
#define PKEY_FX_ModeEffectClsid_Index  6

/* FX property key GUID: {d04e05a6-594b-4fb6-a80d-01af5eed7d1d} */
#define PKEY_FX_PROPERTY_GUID  L"{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}"

/* APO_FLAG: INPLACE | SAMPLESPERFRAME | FRAMESPERSECOND | BITSPERSAMPLE */
#define CLARITYXO_APO_FLAGS  0x0000000Fu

#ifdef __cplusplus
} /* extern "C" */
#endif
