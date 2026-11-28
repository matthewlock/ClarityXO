# ClarityXO — APO Engineering Spike Technical Specification

*Internal engineering document. Not a product spec.*
*2026-04-28 — Revised for fixed-gain model, soft-knee limiter, FtzGuard, and per-ear enable removal.*

---

## 1. Executive summary

ClarityXO is a Windows application that applies per-ear, audiogram-based hearing compensation to system audio. The product architecture depends on inserting a Mode Effect Audio Processing Object (MFX APO) into the Windows audio pipeline — a technique that intercepts the post-mix stereo buffer on each audio endpoint before it reaches the hardware driver, allowing independent left/right channel processing with sub-5ms latency.

This spike exists to answer one question: **is the MFX APO approach viable for ClarityXO?** The answer determines whether the team builds the product as designed or falls back to a virtual audio device — a fundamentally different architecture with higher complexity, worse user experience, and WHQL kernel-driver signing requirements. All MVP implementation work is blocked until this spike completes with a clear go/no-go decision.

The spike builds a minimal but functionally complete prototype: an APO DLL that processes stereo audio with 10-band fixed-gain peaking EQ and a soft-knee limiter, a tray app that communicates correction parameters via shared memory, and enough registration/repair tooling to validate install, uninstall, device switching, and fail-safe behavior on real hardware. The prototype is not production-quality UI or a shippable product. It is an engineering proof-of-concept with enough fidelity to make the architecture decision with confidence.

---

## 2. Spike goals

Each goal maps directly to a validation item from PRD Section 6.1. The spike must produce a clear pass/fail result for every item.

| ID | Question | PRD ref |
|---|---|---|
| G1 | Can an MFX APO be reliably registered and unregistered on Windows 10 21H2 and Windows 11 without breaking audio? | 6.1(a) |
| G2 | Can the APO process left and right channels independently on the post-mix stereo buffer? | 6.1(b) |
| G3 | Does the APO add less than 5ms of end-to-end processing latency? | 6.1(c) |
| G4 | Does audio continue correctly when the user switches default output devices? | 6.1(d) |
| G5 | Does the APO coexist with other APOs (Equalizer APO, OEM APOs) without breaking audio? What is the chain behavior? | 6.1(e) |
| G6 | Can an MFX APO be registered on Bluetooth A2DP and HFP/HSP endpoints? | 6.1(f) |
| G7 | Can the APO be registered on all render endpoints simultaneously, with graceful skipping of unsupported endpoints? | 6.1(f2) |
| G8 | Can 10-band fixed-gain peaking EQ processing with soft-knee limiter execute within the <5ms latency budget? | 6.1(g) |
| G9 | Can a named memory-mapped file be opened by a standard-user tray app from a mapping created by AudioDG (LOCAL SERVICE), on both Win 10 21H2 and Win 11? | 6.1(h) |
| G10 | Does a shared-memory read in the APO processing callback add measurable latency? | 6.1(i) |
| G11 | Does the heartbeat stale-detection mechanism correctly force passthrough when the tray app crashes (not just on clean exit)? | 6.1(j) |

**Additionally, the spike must answer these derived questions not individually listed in the PRD but required for a confident architecture decision:**

| ID | Question |
|---|---|
| G12 | Does the APO correctly detect and passthrough mono (1-channel) endpoints? |
| G13 | Does the APO correctly detect and refuse to process multi-channel (>2 channel) endpoints? |
| G14 | Can the repair helper (`ClarityXO-repair.exe`) re-register the APO on all endpoints after a simulated registration loss? |
| G15 | Does unregistration leave every endpoint's audio fully functional? |
| G16 | What is the CPU cost of 10-band fixed-gain peaking EQ + soft-knee limiter at 48 kHz stereo? At 96 kHz? At 192 kHz? |
| G17 | Are there audible artifacts (clicks, dropouts, soft-knee saturation) during sustained playback with correction active? |
| G18 | Is AudioDG.exe running as Protected Process Light (PPL) on the target machines? If so, can a test-signed APO DLL be loaded? |

---

## 3. Explicit non-goals

The spike must not attempt to solve or deliver:

- **Production UI.** The tray app UI is functional, not polished. No visual design, no premium feel, no accessibility pass. Enough to set sliders and toggle states.
- **Audiogram image upload or parsing.** Not in MVP, not in spike.
- **In-app hearing test.** Not in MVP.
- **Analytics implementation.** No event instrumentation, no vendor integration, no consent flow.
- **Auto-update.** Not in MVP.
- **Per-device profiles.** Not in MVP.
- **macOS, mobile, or ARM64.** Windows x64 only.
- **EV code signing.** The spike runs on developer machines with test-signing enabled (if AudioDG PPL allows it — see Phase 0). EV signing is a procurement task that runs in parallel with the spike but does not gate it.
- **Production installer.** The spike uses a PowerShell registration script or minimal MSI — enough to validate registration/unregistration behavior. Not a shippable installer.
- **Multi-user or shared-machine testing.** Explicitly out of scope per PRD non-goal #9.
- **Medically validated fitting formulas.** The audiogram-to-gain ratio (1/6) is empirically calibrated, not clinically validated. Tuning of the ratio and the soft-knee threshold happens during MVP development.

---

## 4. Prototype scope

### 4.1 What the spike builds

| Component | Description |
|---|---|
| **APO DLL** (`clarityxo-apo.dll`) | C++ COM DLL implementing `IAudioProcessingObject`, `IAudioProcessingObjectRT`, `IAudioProcessingObjectConfiguration`, and `IAudioSystemEffects2` (marker interface required by Windows 10+ audio engine). Processes stereo float32 buffers with 10-band fixed-gain peaking EQ biquads and a soft-knee limiter. Sets FTZ/DAZ MXCSR bits (FtzGuard) at the start of every APOProcess call. Reads parameters from shared memory. Falls to passthrough on any error or missing/stale IPC. |
| **Tray app** (`ClarityXO.exe`) | C# / WPF system-tray application. Window with: 20 audiogram sliders (10 per ear), global on/off toggle, balance slider. No per-ear on/off toggles. Writes settings to shared memory and to local JSON. Runs heartbeat thread. |
| **Repair helper** (`ClarityXO-repair.exe`) | C++ or C# console app with `requireAdministrator` manifest. Enumerates all render endpoints. Registers the APO on each supported endpoint using REG_SZ. Exits with code 0/1. |
| **Registration scripts** | PowerShell scripts for install (register on all endpoints), uninstall (unregister from all endpoints), and health-check (read registry, report status). These substitute for a production installer during the spike. |
| **Test audio file** | A 30–60 second WAV or FLAC clip with both quiet speech and loud passages. Used for subjective listening tests and A/B comparison. |

### 4.2 Supported configurations

- Windows 10 version 21H2 (build 19044) and later
- Windows 11 (any current build)
- x64 only
- Stereo output only (mono = passthrough, multichannel = passthrough + log)
- Test-signed DLL (subject to AudioDG PPL check — see Phase 0 in Section 13)

### 4.3 What can be stubbed or simplified

| Area | Simplification |
|---|---|
| UI layout | Functional controls in a single window. No visual design. |
| Quick presets | Not implemented. Per-ear toggles are sufficient. |
| Strength slider | Implemented. Range −100% to +100% (maps to 0.0–2.0 multiplier on the audiogram-to-gain conversion), centre = Standard (1.0). |
| Settings persistence | Write JSON on Save. Atomic write (temp + rename) should be implemented since it's trivial. No schema_version migration. |
| Tray icon states | Use simple colored icons (green/gray/red). No custom ear icon art. |
| Device change notification | Log to console/file. Toast notification optional. |
| About/Help screen | Not implemented. |
| Startup with Windows | Not implemented. |
| Error messages to user | Log file and console output. No polished notification UI. |

---

## 5. Architecture recommendation

### 5.1 Component diagram

```
┌─────────────────────────────────────┐
│  ClarityXO.exe (tray app)           │
│  C# / WPF / .NET 8                 │
│                                     │
│  - UI: sliders, toggles            │
│  - Settings JSON read/write         │
│  - Shared memory writer             │
│  - Heartbeat thread (100ms tick)    │
│  - Health check (registry read)     │
│  - Device change listener           │
│                                     │
│  Runs as: logged-in user            │
└──────────────┬──────────────────────┘
               │ Named memory-mapped file
               │ "Global\ClarityXOSharedMem"
               │ APO creates (LOCAL SERVICE); tray opens (user)
               ▼
┌─────────────────────────────────────┐
│  AudioDG.exe (Windows audio engine) │
│  Runs as: LOCAL SERVICE             │
│                                     │
│  ┌───────────────────────────────┐  │
│  │ clarityxo-apo.dll (MFX APO)  │  │
│  │ C++ / COM                     │  │
│  │                               │  │
│  │ Implements:                   │  │
│  │ - IAudioProcessingObject      │  │
│  │ - IAudioProcessingObjectRT    │  │
│  │ - IAudioProcessingObjectConfig│  │
│  │ - IAudioSystemEffects2        │  │
│  │                               │  │
│  │ - Creates shared memory       │  │
│  │ - 10-band fixed-gain peaking EQ│  │
│  │ - Per-channel L/R             │  │
│  │ - Soft-knee limiter           │  │
│  │ - FtzGuard (FTZ/DAZ per call) │  │
│  │ - Passthrough on any failure  │  │
│  └───────────────────────────────┘  │
└─────────────────────────────────────┘

┌─────────────────────────────────────┐
│  ClarityXO-repair.exe               │
│  C++ or C# / requireAdministrator   │
│                                     │
│  - Enumerate all render endpoints   │
│  - Register APO on each (REG_SZ)    │
│  - Skip unsupported, continue       │
│  - Update install-state.json        │
│  - Exit code 0 (success) / 1 (fail)│
└─────────────────────────────────────┘
```

**Shared memory ownership:** The APO (running as LOCAL SERVICE inside AudioDG) creates `Global\ClarityXOSharedMem` with a DACL granting write access to interactive users. The tray app opens the mapping with `OpenFileMapping` (FILE_MAP_WRITE). This means the tray app cannot write until the APO has started — it retries periodically until successful.

### 5.2 Technology choices

| Decision | Choice | Justification |
|---|---|---|
| **APO DLL language** | C++ (no runtime dependency) | APOs are COM objects loaded into AudioDG.exe. They must be native DLLs. No .NET, no Rust FFI complexity. The Windows audio engine expects a standard COM DLL. C++ is the only practical choice. |
| **APO build system** | CMake + MSVC (Visual Studio 2022 Build Tools) | Standard for Windows native COM development. The Windows SDK headers for APO interfaces ship with MSVC. CMake is cross-IDE and CI-friendly. |
| **APO COM interfaces** | `IAudioProcessingObject`, `IAudioProcessingObjectRT`, `IAudioProcessingObjectConfiguration`, `IAudioSystemEffects2` | The first three are the processing interfaces. `IAudioSystemEffects2` is a required marker interface — the Windows 10+ audio engine queries for it to confirm the DLL is a valid system audio effect. Without it, the engine may silently discard the APO after instantiation. `IAudioSystemEffects2` has no methods beyond `IUnknown`; implementing it is trivial. |
| **Tray app language** | C# / .NET 8 | Fast development. WPF gives native Windows integration, system-tray support via `NotifyIcon`, and slider controls without third-party dependencies. .NET 8 is LTS, supports self-contained single-file publish. |
| **Tray app UI framework** | WPF (.NET 8) | Mature, well-documented, supports DPI scaling. |
| **Repair helper** | C# / .NET 8 console app | Shares registration logic with the tray app. requireAdministrator manifest is trivial in .NET. Small, fast, no UI. |
| **Shared memory** | Win32 `CreateFileMapping` / `MapViewOfFile` via P/Invoke from C#, native calls from C++ | Standard Windows API. Well-documented. Both C++ and C# can access the same named mapping. |
| **Settings file** | JSON in `%APPDATA%\ClarityXO\settings.json` | Simple, human-readable, debuggable. `System.Text.Json` in .NET 8, no dependencies. |
| **Logging (tray app)** | `Serilog` with file sink | Minimal config, structured logging, file rotation built-in. NuGet package. |
| **Logging (APO DLL)** | `OutputDebugString` (debug builds only) + simple file append for lifecycle events | The APO runs in AudioDG.exe. Heavyweight logging frameworks are inappropriate in a real-time audio callback. Never log from inside the per-buffer processing callback in production. Non-error `OutputDebugString` calls are excluded from release builds to keep DebugView clean. |
| **Registration tooling (spike)** | PowerShell scripts wrapping registry writes (REG_SZ) | APO registration is fundamentally registry writes. PowerShell is the fastest way to iterate during the spike. **Critical:** values must be written as `REG_SZ` (String), not `REG_MULTI_SZ` (MultiString) — AudioDG silently ignores MULTI_SZ entries. |
| **Test harness** | Manual test protocol + PowerShell verification scripts | The spike is primarily a hardware/OS integration test. Automated unit tests for the DSP math (gain curves, limiter) should be written in C++ (Google Test or Catch2). |
| **DSP math testing** | Google Test (C++) | Catch2 is also fine. Google Test integrates well with CMake/MSVC. Used for unit-testing gain computation, soft-knee limiter, FtzGuard, and biquad filters in isolation. |

### 5.3 Repository structure

```
ClarityXO/
├── src/
│   ├── apo/                    # C++ APO DLL
│   │   ├── CMakeLists.txt
│   │   ├── clarityxo_apo.h
│   │   ├── clarityxo_apo.cpp   # IAudioProcessingObject + RT + Config impl
│   │   ├── apo_effects.h       # IAudioSystemEffects2 marker impl
│   │   ├── apo_class_factory.cpp # COM class factory
│   │   ├── apo_log.h           # ApoLog declaration (file-based, safe from VEH)
│   │   ├── apo_log.cpp         # ApoLog implementation (WriteFile to ProgramData)
│   │   ├── shared_structs.h    # Shared memory struct definitions (C canonical)
│   │   ├── dsp/
│   │   │   ├── hearing_correction.h
│   │   │   ├── hearing_correction.cpp   # 10-band fixed-gain peaking EQ + soft-knee limiter
│   │   │   ├── biquad.h                 # Direct Form II Transposed biquad
│   │   │   └── limiter.h
│   │   └── clarityxo_apo.def   # DLL exports
│   │
│   ├── ClarityXO.Tray/         # C# tray app
│   │   ├── ClarityXO.Tray.csproj
│   │   ├── Program.cs
│   │   ├── MainWindow.xaml        # Inline ear panels (no separate profile dialog)
│   │   ├── MainWindow.xaml.cs
│   │   ├── Interop/
│   │   │   ├── SharedStructs.cs     # C# mirror of shared_structs.h
│   │   │   └── NativeMethods.cs
│   │   ├── Services/
│   │   │   ├── SharedMemoryWriter.cs
│   │   │   ├── SettingsManager.cs
│   │   │   ├── CorrectionController.cs
│   │   │   ├── HealthCheckService.cs
│   │   │   ├── DeviceWatcher.cs
│   │   │   └── HeartbeatService.cs
│   │   └── Models/
│   │       ├── AppSettings.cs
│   │       └── AudiogramProfile.cs
│   │
│   └── ClarityXO.Repair/       # C# repair helper
│       ├── ClarityXO.Repair.csproj
│       ├── Program.cs
│       └── app.manifest        # requireAdministrator
│
├── tests/
│   ├── dsp_tests/              # C++ unit tests (Google Test)
│   │   ├── CMakeLists.txt
│   │   ├── biquad_test.cpp
│   │   ├── hearing_correction_test.cpp
│   │   ├── ftz_guard_test.cpp
│   │   └── limiter_test.cpp
│   └── integration/            # PowerShell integration scripts
│       ├── register_all.ps1
│       ├── unregister_all.ps1
│       ├── health_check.ps1
│       └── verify_audio.ps1
│
├── scripts/
│   ├── register_apo.ps1        # Register APO on all endpoints (REG_SZ)
│   ├── unregister_apo.ps1      # Unregister APO from all endpoints
│   ├── check_ppl.ps1           # Phase 0: check AudioDG PPL status
│   └── enable_test_signing.ps1 # One-time dev machine setup
│
├── CMakeLists.txt              # Top-level CMake (APO + tests)
├── ClarityXO.sln               # Visual Studio solution (tray + repair)
└── README.md                   # Build and run instructions
```

---

## 6. Audio processing design

### 6.1 Overview

The APO processes interleaved stereo float32 samples. Each audio buffer delivered by the Windows audio engine contains `N` frames, where each frame is two floats (left, right). The APO applies headroom compensation (pre-gain = −maxBandGain), then independent 10-band fixed-gain peaking EQ to each channel, then balance gain, then a soft-knee limiter, then writes the result back.

At the start of every APOProcess call, `FtzGuard` sets the MXCSR flush-to-zero (FTZ) and denormals-are-zero (DAZ) bits; these are restored on scope exit. This prevents IIR biquad state from decaying into subnormal floats during silence or quiet passages, which would cause intermittent CPU spikes and audible crackle.

The processing chain per channel:

```
APOProcess entry: FtzGuard sets FTZ + DAZ
    │
Input samples
    │
    ├── Copy to output (in-place processing supported)
    │
    ▼
Pre-gain compensation: attenuate by −maxBandGain dB (headroom reservation)
    │
    ▼
10 peaking EQ biquads in series (fixed gains from audiogram × 1/10 × strength)
    ├── Band 1 (250 Hz)
    ├── Band 2 (500 Hz)
    ├── Band 3 (750 Hz)
    ├── Band 4 (1000 Hz)
    ├── Band 5 (1500 Hz)
    ├── Band 6 (2000 Hz)
    ├── Band 7 (3000 Hz)
    ├── Band 8 (4000 Hz)
    ├── Band 9 (6000 Hz)
    └── Band 10 (8000 Hz)
    │
    ▼
Balance gain (per-channel, applied to full signal)
    │
    ▼
Soft-knee limiter (linear below kSoftKnee = 0.707, tanh saturation above, → ±1.0)
    │
    ▼
Output samples
    │
APOProcess exit: FtzGuard restores MXCSR
```

**Architecture note:** This architecture applies a peaking EQ filter at each band center frequency in series directly to the full signal. Each band's gain is fixed for the duration of a block (computed once from the audiogram value and smoothed toward the target). There are no bandpass detection filters, no per-band envelope followers, and no level-dependent gain modulation.

### 6.2 Peaking EQ biquad (per-band correction filter)

Each of the 10 bands uses a peaking EQ biquad operating on the full output signal. The filter boost at the center frequency is set by the fixed gain computed from the audiogram value (Section 6.4) and smoothed toward its target each block.

**Center frequencies:**
250, 500, 750, 1000, 1500, 2000, 3000, 4000, 6000, 8000 Hz.

**Peaking EQ biquad coefficients (Direct Form II Transposed):**

```
Given: fc = center frequency, fs = sample rate, dB_gain = current gain in dB, Q = 1.41

A     = pow(10, dB_gain / 40)     // sqrt of linear gain
w0    = 2 * pi * fc / fs
alpha = sin(w0) / (2 * Q)

b0 =  1 + alpha * A
b1 = -2 * cos(w0)
b2 =  1 - alpha * A
a0 =  1 + alpha / A
a1 = -2 * cos(w0)
a2 =  1 - alpha / A

// Normalize by a0:
b0 /= a0;  b1 /= a0;  b2 /= a0;
a1 /= a0;  a2 /= a0;
```

**Per-sample biquad update (Direct Form II Transposed — numerically stable for float32):**

```cpp
float process(float x) {
    float y = b0 * x + z1;
    z1 = b1 * x - a1 * y + z2;
    z2 = b2 * x - a2 * y;
    return y;
}
```

Each biquad needs 2 floats of state (`z1`, `z2`). Total state for correction filters: 10 bands × 2 channels × 2 floats = 40 floats.

**Filter coefficients must be computed at runtime** based on the actual endpoint sample rate, received from `LockForProcess`. They are recomputed when the sample rate changes and when the gain applied to a band changes.

**Gain smoothing:** To prevent zipper noise and abrupt transient bursts when parameters change, the applied gain for each band is not snapped directly to the new target. Instead, a first-order IIR smoother interpolates the current gain toward the target each processing block:

```cpp
// Once per block (not per sample) — approximately every 10ms at 48kHz/480-frame buffer:
m_smoothGain[ch][b] += 0.05f * (target_gain_dB - m_smoothGain[ch][b]);
m_eqCoeffs[ch][b] = MakePeakingEQ(cos_w0, alpha, m_smoothGain[ch][b]);
```

The coefficient 0.05 per block (~10ms buffer) gives a time constant of approximately 200ms — enough to make transitions from one profile to another sound smooth and natural rather than abrupt.

### 6.3 Denormal flush — FtzGuard

Subnormal (denormal) floating-point values occur when IIR biquad state variables decay toward zero during silence or very quiet passages. On x86/x64, denormal arithmetic is handled in microcode and can be 10–100× slower than normal-range arithmetic, causing intermittent CPU spikes and audible crackle in the audio output.

`FtzGuard` is a RAII struct that sets the MXCSR flush-to-zero (FTZ) and denormals-are-zero (DAZ) bits at the start of every `APOProcess` call and restores the original MXCSR value on scope exit. With FTZ + DAZ active, any result or input that would be a subnormal is flushed to zero instead.

```cpp
struct FtzGuard {
    unsigned int saved_mxcsr;
    FtzGuard() {
        saved_mxcsr = _mm_getcsr();
        _mm_setcsr(saved_mxcsr | 0x8040);  // FTZ (bit 15) + DAZ (bit 6)
    }
    ~FtzGuard() {
        _mm_setcsr(saved_mxcsr);
    }
};

// Usage:
void ClarityXOAPO::APOProcess(...) {
    FtzGuard ftz;
    // ... all processing below runs with FTZ + DAZ active
}
```

This is the standard mitigation for denormal-related CPU spikes in real-time audio DSP code. No functional change to audio output under normal signal conditions.

### 6.4 Fixed gain computation (audiogram-to-gain conversion)

The target gain for each band is computed once per block from the audiogram value. There is no level detection and no dynamic gain modulation.

**Formula:**
```cpp
static constexpr float kAudiogramGainRatio = 1.0f / 6.0f;

// Per band, per channel — computed once per block:
float gain_dB = loss_dB_HL * kAudiogramGainRatio * params.strength;
gain_dB = std::clamp(gain_dB, 0.0f, CLARITYXO_MAX_GAIN_DB);  // MAX_GAIN_DB = 15.0f
```

The gain for any band is one-sixth of the clinical dB HL audiogram value, scaled by the strength parameter, clamped to [0, +15 dB]. `params.strength` ranges from 0.0 (no correction) to 2.0 (double strength), with 1.0 as the standard prescription. Audiogram values of 0 dBHL produce 0 dB gain — no correction — naturally.

The 1/6 ratio is empirically calibrated: 60 dB HL on a clinical audiogram should produce ~10 dB of correction gain. The textbook hearing-aid half-gain rule (×0.5) is too aggressive when applied to system audio at typical listening levels.

Worked examples at strength 1.0:
- 30 dB HL audiogram → 5 dB gain
- 60 dB HL audiogram → 10 dB gain (calibration anchor)
- 90 dB HL audiogram → 15 dB gain (cap)
- 110 dB HL audiogram → 15 dB gain (cap)

**Why WDRC was removed:**
Level-dependent gain requires measuring the signal level in dBFS as a proxy for perceived loudness. This is unreliable because the user's volume knob sits between the APO and their ears — the same dBFS value may be whisper-quiet or comfortably loud depending on system volume. Without knowledge of actual acoustic output level, level-dependent decisions cannot be made correctly. Fixed gain is honest about what the DSP can know; the soft-knee limiter (Section 6.5) handles peak safety.

The target gain value feeds the gain smoother (Section 6.2) each block. The peaking EQ biquad is then recomputed with the smoothed gain.

### 6.5 Balance control

Applied as a per-channel attenuation to the final mixed signal, before the limiter. Balance is computed once per buffer (it changes only on settings update, not per sample).

```
balance_db ranges from -12.0 (shift toward left) to +12.0 (shift toward right)

left_gain_linear  = powf(10.0f, fminf(0.0f, -balance_db) / 20.0f)
right_gain_linear = powf(10.0f, fminf(0.0f,  balance_db) / 20.0f)
```

At `balance_db = 0`: both gains are 1.0 (unity). At `balance_db = +6`: right is 1.0, left is attenuated by 6 dB. This is an attenuation-only model — it never boosts beyond unity, which avoids adding gain that the limiter must catch.

### 6.6 Soft-knee limiter

Applied as the final stage per channel after all processing. Replaces the previous brick-wall hard clipper.

```cpp
// kSoftKnee = 0.707f  (-3 dBFS, powf(10.0f, -3.0f / 20.0f))
static constexpr float kSoftKnee = 0.707f;

inline float SoftLimit(float x) {
    float ax = std::abs(x);
    if (ax <= kSoftKnee) {
        return x;                          // linear region: unity gain
    }
    // tanh saturation region: smooth, asymptotically approaches ±1.0
    float sign = (x >= 0.0f) ? 1.0f : -1.0f;
    float t = (ax - kSoftKnee) / (1.0f - kSoftKnee);  // normalize to [0, ∞)
    return sign * (kSoftKnee + (1.0f - kSoftKnee) * tanhf(t));
}
```

Below kSoftKnee (−3 dBFS), the signal passes through at unity gain. Above the knee, tanh saturation smoothly compresses the signal, asymptotically approaching ±1.0. This eliminates the flat-topping distortion artifacts of hard clipping while ensuring the output never exceeds full scale. Headroom compensation (pre-gain = −maxBandGain, applied before the EQ) means the limiter is rarely engaged during normal playback — it handles only true intersample peaks.

### 6.7 Bypass behavior

The APO must produce passthrough (no processing, input copied to output) in these conditions:

1. Shared memory mapping cannot be opened (APO not yet started or crashed)
2. `valid` flag is 0 (false)
3. Heartbeat has not incremented in >500ms (wall-clock via QPC)
4. `correction_on` is false
5. Audio format is mono (1 channel)
6. Audio format is multichannel (>2 channels)
7. An unhandled exception occurs during processing

**Filter state reset on passthrough → processing transitions:** When the APO transitions from passthrough to active processing, all biquad filter states (z1, z2 for every peaking EQ biquad) must be zeroed. Stale filter state causes a transient click or thump as the filters settle. Reset is triggered by detecting a transition from `was_passthrough = true` to processing active. Gain smoothers are also reset to 0 so the first buffer fades in from silence rather than snapping to the target gain.

### 6.8 Sample rate handling

The APO must not hardcode any sample-rate-dependent values. The following are recomputed when `LockForProcess` provides the audio format:

- All peaking EQ biquad `cos_w0` and `alpha` values (pre-computed from fc and fs)

The spike must be tested at 44.1 kHz, 48 kHz, and 96 kHz minimum.

### 6.9 Runtime parameter updates

When the user saves a profile, the tray app writes new values to shared memory. The APO reads shared memory at the start of each buffer callback.

**What changes on next buffer:**
- `correction_on` — toggle takes effect on the next buffer
- `balance_db` — new attenuation computed on the next buffer
- `left_bands[10]`, `right_bands[10]` — new audiogram values used for fixed gain computation on the next buffer

**What prevents clicks or discontinuities:**
The gain smoother (Section 6.2) interpolates from the current smooth gain toward the new target at coefficient 0.05 per block (~200ms time constant). Parameter changes therefore fade in gradually without zipper noise or transient bursts.

**What does NOT need recomputation on parameter change:**
The `cos_w0` and `alpha` values for each band depend only on center frequency and sample rate — not on audiogram values. Only `dB_gain` (the smoothed gain applied to the peaking EQ formula) changes on parameter update.

### 6.10 Computational cost estimate

Per sample, per channel:
- 10 peaking EQ biquads (correction): 10 × 5 FLOPs = 50 FLOPs
- Gain smoother (per block): ~2 FLOPs (amortized)
- EQ coefficient update (per block, infrequent): negligible amortized
- Balance: 1 multiply
- Soft-knee limiter: ~5 FLOPs (abs + compare + branch + tanhf, amortized — tanhf is rarely needed for signals within the knee)

**Total per sample per channel: ~58 FLOPs.**
**Per stereo frame: ~116 FLOPs.**
**At 48 kHz: ~5.6 MFLOPS.** At 192 kHz: ~22.3 MFLOPS.

A modern x64 core at 2.4 GHz executes ~4.8 GFLOPS (single-precision, scalar). This workload is ~0.1% of one core at 48 kHz. Well within the <1% CPU target. The removal of per-band bandpass biquads and envelope followers roughly halves the per-sample cost compared to the previous WDRC design.

**Latency contribution:** Processing is sample-by-sample with no lookahead. The only latency added is the time to process one buffer (~0.03ms at 48 kHz on a modern core). **Effectively zero added latency.**

---

## 7. Shared memory IPC design

### 7.1 Memory layout

The shared memory region contains two identical parameter buffers plus a generation index for lock-free swapping. The tray app writes to the inactive buffer and atomically flips the index. The APO reads from the active buffer.

```c
// shared_structs.h — canonical C definition
// C# mirror: ClarityXO.Tray/Interop/SharedStructs.cs

#pragma pack(1)

// CLARITYXO_NUM_BANDS = 10
// Frequencies: 250, 500, 750, 1000, 1500, 2000, 3000, 4000, 6000, 8000 Hz

struct ClarityXOParams {
    uint8_t  correction_on;       // offset 0:  0 or 1
    uint8_t  _pad1[3];            // offset 1:  alignment pad (was left_enabled, right_enabled + 1 pad — fields removed; both ears always enabled)
    float    balance_db;          // offset 4:  -12.0 to +12.0
    float    strength;            // offset 8:  0.0 to 2.0 (1.0 = standard)
    float    left_bands[10];      // offset 12: clinical dB HL 0–110 in 5 dB increments, 250–8000 Hz (40 bytes)
    float    right_bands[10];     // offset 52: clinical dB HL 0–110 in 5 dB increments, 250–8000 Hz (40 bytes)
};
// sizeof(ClarityXOParams) = 92 bytes — unchanged; removed left_enabled/right_enabled absorbed into _pad1
static_assert(sizeof(ClarityXOParams) == 92, "ClarityXOParams size mismatch");

struct ClarityXOSharedMemory {
    volatile uint32_t generation;  // offset 0:  active buffer index (0 or 1)
    volatile uint32_t heartbeat;   // offset 4:  incremented by tray app every 100ms
    volatile uint8_t  valid;       // offset 8:  1 = tray running, 0 = shutdown
    uint8_t  _pad[3];              // offset 9:  alignment pad
    ClarityXOParams Buffer0;       // offset 12: first parameter buffer
    ClarityXOParams Buffer1;       // offset 104: second parameter buffer
};
// sizeof(ClarityXOSharedMemory) = 196 bytes
static_assert(sizeof(ClarityXOSharedMemory) == 196, "ClarityXOSharedMemory size mismatch");

#pragma pack()
```

**C# mirror (`SharedStructs.cs`):**

```csharp
[StructLayout(LayoutKind.Explicit, Size = 92, Pack = 1)]
public struct ClarityXOParams
{
    [FieldOffset(0)]  public byte  CorrectionOn;
    // offsets 1-3: padding (LeftEnabled/RightEnabled removed — both ears always enabled)
    [FieldOffset(4)]  public float BalanceDb;
    [FieldOffset(8)]  public float Strength;    // 0.0–2.0, default 1.0
    // Left ear bands (offsets 12–48): 10 × float
    [FieldOffset(12)] public float LeftBand0;   // 250 Hz
    [FieldOffset(16)] public float LeftBand1;   // 500 Hz
    [FieldOffset(20)] public float LeftBand2;   // 750 Hz
    [FieldOffset(24)] public float LeftBand3;   // 1000 Hz
    [FieldOffset(28)] public float LeftBand4;   // 1500 Hz
    [FieldOffset(32)] public float LeftBand5;   // 2000 Hz
    [FieldOffset(36)] public float LeftBand6;   // 3000 Hz
    [FieldOffset(40)] public float LeftBand7;   // 4000 Hz
    [FieldOffset(44)] public float LeftBand8;   // 6000 Hz
    [FieldOffset(48)] public float LeftBand9;   // 8000 Hz
    // Right ear bands (offsets 52–88): 10 × float
    [FieldOffset(52)] public float RightBand0;
    // ... (RightBand1 at 56 through RightBand9 at 88)
    [FieldOffset(88)] public float RightBand9;
}

[StructLayout(LayoutKind.Explicit, Size = 196, Pack = 1)]
public struct ClarityXOSharedMemory
{
    [FieldOffset(0)]   public uint Generation;
    [FieldOffset(4)]   public uint Heartbeat;
    [FieldOffset(8)]   public byte Valid;
    // offsets 9-11: padding
    [FieldOffset(12)]  public ClarityXOParams Buffer0;
    [FieldOffset(104)] public ClarityXOParams Buffer1;
}
```

### 7.2 Naming and global namespace

**Mapping name:** `Global\ClarityXOSharedMem`

The `Global\` prefix is required so the mapping is visible across sessions. The APO (LOCAL SERVICE, session 0) creates the mapping. The tray app (interactive user session) opens it with `OpenFileMapping`.

**Note on SeCreateGlobalPrivilege:** Creating objects in the `Global\` namespace requires `SeCreateGlobalPrivilege`. LOCAL SERVICE has this privilege by default. The tray app only *opens* (not creates) the mapping, so it does not require this privilege.

### 7.3 Security descriptor (DACL)

The APO creates the mapping with a DACL granting:

- `FILE_MAP_WRITE` to `S-1-5-32-545` (BUILTIN\Users) — covers all interactive users
- `FILE_MAP_WRITE` (implicit with all access) to `S-1-5-19` (LOCAL SERVICE) — the APO itself

The tray app opens the existing mapping with `OpenFileMapping(FILE_MAP_WRITE, ...)`. It never creates the mapping.

**C# implementation outline (tray app):**

```csharp
// TryOpen() attempts to open the existing mapping.
// Returns false if the APO has not yet created it (safe to retry).
var handle = NativeMethods.OpenFileMapping(
    NativeMethods.FILE_MAP_WRITE,
    false,
    SharedConstants.SharedMemName);  // "Global\ClarityXOSharedMem"

if (handle == 0) {
    // APO not running yet — retry later
    return false;
}
```

**C++ reader in APO:**

```cpp
// APO creates the mapping:
SECURITY_ATTRIBUTES sa = BuildWriteableDacl();  // grants BUILTIN\Users + LOCAL SERVICE
m_hMapping = CreateFileMappingW(
    INVALID_HANDLE_VALUE, &sa, PAGE_READWRITE,
    0, sizeof(ClarityXOSharedMemory),
    L"Global\\ClarityXOSharedMem");
```

### 7.4 Writer protocol (tray app)

```
1. Read current generation index G (0 or 1).
2. Write new parameters to inactive buffer (Buffer[1-G]).
3. Memory fence (Thread.MemoryBarrier() / _mm_sfence).
4. Atomically write (1-G) to the generation field (Volatile.Write).
```

The writer never modifies the buffer the APO is currently reading. Because there is exactly one writer (the tray app) and one reader (the APO in AudioDG), no CAS or mutex is needed. The generation index swap is a single aligned 32-bit write, which is atomic on x86/x64.

### 7.5 Reader protocol (APO)

```
1. Read generation index G (Volatile.Read / volatile read).
2. Read all fields from Buffer[G] into a local copy.
3. Use the local copy for the entire buffer processing — do not re-read mid-buffer.
```

The APO makes a local copy of `ClarityXOParams` at the start of each buffer callback and uses the copy for all processing. This guarantees consistent parameters within a single buffer even if the writer updates mid-callback.

### 7.6 Heartbeat mechanism

**Writer (tray app):** A dedicated thread increments `heartbeat` every 100ms using `Interlocked.Increment`.

**Reader (APO):** Uses `QueryPerformanceCounter` for wall-clock timing:

```cpp
uint32_t current_heartbeat = Volatile.Read(shared->heartbeat);
if (current_heartbeat != m_lastHeartbeat) {
    m_lastHeartbeat = current_heartbeat;
    QueryPerformanceCounter(&m_lastHeartbeatQpc);
}

LARGE_INTEGER now;
QueryPerformanceCounter(&now);
double elapsed_ms = (now.QuadPart - m_lastHeartbeatQpc.QuadPart) * 1000.0 / m_qpcFreq.QuadPart;
bool heartbeat_stale = (elapsed_ms > 500.0);
```

**Fail-safe:** If `valid` is false OR the heartbeat is stale, the APO enters passthrough. It does not exit passthrough until both conditions clear.

### 7.7 Error conditions

| Condition | APO behavior |
|---|---|
| Mapping does not exist (`OpenFileMapping` returns NULL) | Passthrough. Retry opening on next buffer callback. |
| Mapping exists but `valid` is 0 | Passthrough. |
| Heartbeat stale (>500ms since last change) | Passthrough. |
| Generation index is not 0 or 1 | Treat as corrupt. Passthrough. |
| Parameter values out of range (e.g., bands > 30) | Clamp to valid range. Apply clamped values. |

### 7.8 Shared memory lifecycle

**Startup sequence:** The APO creates the mapping when it initializes (`LockForProcess`). The tray app retries `TryOpen()` periodically — once per second — until it succeeds. When it does, it writes initial parameters and sets `valid = 1`. The APO picks them up on the next buffer callback.

**Tray app crash and restart:** The kernel keeps the mapping alive as long as AudioDG holds a handle. When the tray app relaunches, `OpenFileMapping` succeeds (the same mapping object). The tray app resumes writing to the same shared memory the APO is already reading. Heartbeat resumes; the APO detects a fresh heartbeat and exits passthrough.

---

## 8. Endpoint handling and registration design

### 8.1 APO registration fundamentals

An MFX APO is registered in two places in the Windows registry:

**1. APO CLSID registration** (one-time, global):

```
HKLM\SOFTWARE\Classes\CLSID\{ClarityXO-APO-CLSID}\InprocServer32
    (Default) = "C:\ProgramData\ClarityXO\clarityxo-apo.dll"
    ThreadingModel = "Both"

HKLM\SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\{ClarityXO-APO-CLSID}
    FriendlyName = "ClarityXO Audio Processor"
    ...
```

**2. Per-endpoint registration** (one per render endpoint):

```
HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{endpoint-GUID}\FxProperties
    {d04e05a6-594b-4fb6-a80d-01af5eed7d1d},6 = {ClarityXO-APO-CLSID}   [REG_SZ]
```

**CRITICAL: The value type must be REG_SZ (String).** AudioDG reads FxProperties CLSID slots but only CoCreateInstances APOs whose value type is `REG_SZ`. When the value is `REG_MULTI_SZ`, AudioDG reads the registry entry successfully but makes no HKCR\CLSID lookup — the DLL is never loaded. This was confirmed via Process Monitor (procmon) by observing registry access patterns in audiodg.exe. All registration scripts must use `-Type String` (not `-Type MultiString`) in PowerShell.

**Property index 6 = PKEY_FX_ModeEffectClsid (MFX slot).** This is the correct slot for an APO that processes the post-mix stereo buffer. Use the symbolic constant from the Windows SDK header `audioengineextensionapo.h`. The property GUID `{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}` with index 6 is `PKEY_FX_ModeEffectClsid`.

**CLSID:** The permanent production CLSID is `{20C37218-53A3-4001-A7B4-2D6CDBCAAA5A}`.

### 8.2 MFX slot coexistence

**The MFX property (`PKEY_FX_ModeEffectClsid`) holds a single CLSID (REG_SZ), not a list.** Writing ClarityXO's CLSID to this property replaces any existing value. If another APO (Equalizer APO, Dolby, Nahimic, Waves MaxxAudio) occupies the MFX slot, ClarityXO's registration displaces it.

**Spike registration strategy:**

1. Read the endpoint's `FxProperties` key.
2. Check for an existing `PKEY_FX_ModeEffectClsid` (index 6) value.
3. **If the slot is empty:** Write the ClarityXO CLSID as REG_SZ. Record `registered` in install-state.json.
4. **If the slot contains a different CLSID:**
   a. Record the existing CLSID as `previous_mfx_clsid` in install-state.json.
   b. Write ClarityXO's CLSID to the slot (displacing the existing APO). Record `registered_displaced_existing`. Log a prominent warning.
5. **On unregistration:** If `previous_mfx_clsid` is recorded, restore it.

### 8.3 All-endpoint registration

The registration script (and repair helper) must:

1. Enumerate all active audio render endpoints using `IMMDeviceEnumerator::EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE)`.
2. For each endpoint, apply the registration strategy from Section 8.2.
3. If the write fails: log the error. Record `registration_skipped`. Continue to next endpoint.
4. Write results to `install-state.json`.
5. Restart the Windows audio service (`AudioSrv`) — required for APO registration changes to take effect. This briefly interrupts all audio (~1–2 seconds). The production installer should warn the user.

### 8.4 Endpoint format detection

The APO receives the audio format via `IAudioProcessingObjectConfiguration::LockForProcess`. Format (sample rate, channels, bit depth) is stored as member state.

- **Mono (1 channel):** Set an internal flag. Skip all processing. Passthrough every buffer.
- **Stereo (2 channels):** Normal processing.
- **Multichannel (>2 channels):** Set an internal flag. Passthrough every buffer. Log the channel count.

### 8.5 Bluetooth endpoints

The spike must test:
1. Can the APO register on an A2DP endpoint? (Expected: yes.)
2. Can the APO register on an HFP/HSP endpoint? (Expected: may fail — some Bluetooth drivers reject third-party APO registration.)
3. Does switching between A2DP and HFP cause issues?

**If A2DP works but HFP doesn't:** Acceptable. Music and media corrected; calls uncorrected.

### 8.6 Health check

The tray app performs a health check by reading the registry:

```csharp
string fxPropsPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{endpointGuid}\FxProperties";
using var key = Registry.LocalMachine.OpenSubKey(fxPropsPath);
var mfxClsid = key?.GetValue("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},6") as string;
bool healthy = mfxClsid == SharedConstants.ApoClsid
    && key.GetValueKind("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},6") == RegistryValueKind.String;
```

The value kind check ensures the registration uses REG_SZ, not MULTI_SZ. A MULTI_SZ registration will fail silently (APO not loaded) even though the CLSID value appears correct.

### 8.7 Unregistration

Reverse of registration:
1. For each endpoint in `install-state.json`:
   a. Read the MFX CLSID slot. If it contains the ClarityXO CLSID: remove it or restore previous.
2. Remove the APO CLSID registration from `HKLM\SOFTWARE\Classes\...`.
3. Restart AudioSrv.
4. Verify: play audio on the default endpoint.

---

## 9. Safety and fail-safe behavior

### 9.1 Passthrough conditions (exhaustive list)

The APO enters passthrough (copies input to output with zero modification) when ANY of the following is true:

| # | Condition | Detection point |
|---|---|---|
| 1 | Shared memory mapping cannot be opened | Start of each buffer callback |
| 2 | `valid` flag is 0 (false) | Start of each buffer callback |
| 3 | Heartbeat has not incremented in >500ms (wall-clock via QPC) | Start of each buffer callback |
| 4 | `correction_on` is false | Start of each buffer callback |
| 5 | Audio format is mono (1 channel) | `LockForProcess` / format detection |
| 6 | Audio format is multichannel (>2 channels) | `LockForProcess` / format detection |
| 7 | An unhandled exception occurs during processing | try/catch around processing block |
| 8 | All audiogram values are 0 dBHL for both ears (optional optimization — produces silence-equivalent correction naturally) | Start of each buffer callback |

### 9.2 Tray app clean exit

1. Tray app sets `valid = 0` in shared memory (via `Volatile.Write`).
2. Tray app closes the memory-mapped file handle.
3. APO detects `valid == 0` on the next buffer callback → passthrough.
4. Transition time: ≤ one buffer period (~10ms at 48 kHz).

### 9.3 Tray app crash

1. Tray app process terminates unexpectedly. Shared memory remains in kernel (handles held by AudioDG keep it alive).
2. `heartbeat` stops incrementing. `valid` remains 1 (never cleared).
3. APO detects stale heartbeat via QPC check within 500ms → passthrough.
4. Transition time: ≤ 500ms.

### 9.4 APO processing exception

```cpp
void ClarityXOAPO::APOProcess(/* APO_CONNECTION_PROPERTY args */) {
    try {
        if (ShouldPassthrough()) {
            CopyInputToOutput();
            return;
        }
        ProcessFixedGainEQ();
    } catch (...) {
        CopyInputToOutput();
        // Log error (outside callback hot path via flag)
        m_forcePassthrough = true;  // Latch — reset when generation index changes
    }
}
```

The `m_forcePassthrough` latch resets when the tray app writes new parameters (generation index changes).

### 9.5 Guarantee the spike must prove

**No scenario in which the APO causes silent audio, corrupted audio, or an audio service crash.** The only acceptable failure modes are:

- Passthrough (audio plays normally, uncorrected)
- Audio service restart required (brief interruption during registration changes — documented and expected)

---

## 10. Logging and diagnostics

### 10.1 Tray app log

**Path:** `%APPDATA%\ClarityXO\logs\ClarityXO.log`
**Library:** Serilog with rolling file sink, 5 MB limit, 1 backup.
**Format:** `[2026-04-19T14:30:00.123Z] [INFO] message`

**Events to log:**

| Event | Level | Content |
|---|---|---|
| App startup | INFO | Version, OS build, PID |
| App shutdown | INFO | Clean exit vs. requested by system |
| Shared memory opened | INFO | Mapping name, view address |
| Shared memory open failed | VERBOSE | Win32 error (APO not running?) — Verbose to avoid log spam during retry |
| Heartbeat started | INFO | Thread ID, interval |
| Settings loaded | INFO | File path, schema version |
| Settings saved | INFO | File path |
| Settings load failure | ERROR | File path, exception message |
| Device enumerated | INFO | Endpoint ID, friendly name, type |
| Default device changed | INFO | Old endpoint, new endpoint |
| Health check passed | DEBUG | Endpoint, CLSID found, value kind = REG_SZ |
| Health check failed | WARN | Endpoint, expected CLSID, actual value / kind |
| Repair triggered | WARN | Source (startup / device-change) |
| Repair completed | INFO | Result (success / failure), endpoints registered |
| Exception caught | ERROR | Exception type, message (no file paths containing usernames) |

### 10.2 APO DLL log

**Path:** `C:\ProgramData\ClarityXO\logs\ClarityXO-apo.log`

The APO runs inside AudioDG.exe as LOCAL SERVICE. Use a well-known shared path under `C:\ProgramData\ClarityXO\` — the LOCAL SERVICE profile AppData path is not user-accessible.

**Implementation:** Logging is handled by `ApoLog()`, declared in `apo_log.h` and implemented in `apo_log.cpp`. It opens the log file once via `ApoLogOpenFile()` (called from `DLL_PROCESS_ATTACH`), writes using `WideCharToMultiByte` + `WriteFile` (both safe from within a Vectored Exception Handler context), and closes via `ApoLogCloseFile()` (called from `DLL_PROCESS_DETACH`). Only used for lifecycle events — NEVER in the per-buffer processing callback.

**Events to log:**

| Event | Level | Content |
|---|---|---|
| DLL loaded | INFO | Version, PID (AudioDG), thread |
| `LockForProcess` called | INFO | Sample rate, channels, bit depth |
| Shared memory created | INFO | Mapping name, size |
| Passthrough activated | WARN | Reason, QPC timestamp |
| Passthrough deactivated | INFO | Parameters now valid, QPC timestamp |
| Filter state reset | INFO | Transition from passthrough to processing |
| Processing exception | ERROR | Exception type (no stack trace, no file paths) |
| DLL unloaded | INFO | |

**DebugView (development only):**

```cpp
#ifdef _DEBUG
    OutputDebugStringW(L"[ClarityXOAPO] LockForProcess: 48000 Hz, 2ch, float32\n");
#endif
```

All `OutputDebugString` calls that are not error conditions are wrapped in `#ifdef _DEBUG`. Release builds produce no DebugView output during normal operation — all release logging goes through `ApoLog()` to the file sink. This keeps DebugView clean and avoids performance impact in production.

### 10.3 Log level guidance

| Event | Level |
|---|---|
| App lifecycle (start/stop) | INFO |
| Device changes | INFO |
| APO health check pass | DEBUG |
| APO health check fail | WARN |
| OpenFileMapping failed (APO not running yet) | VERBOSE |
| Shared memory opened successfully | INFO |
| Any exception | ERROR |
| Heartbeat stale detection | WARN |

---

## 11. Test plan

### 11.1 Registration and unregistration

| Test | Procedure | Pass criteria |
|---|---|---|
| **T1: Register on all endpoints** | Run install script on a machine with 2+ render endpoints. | Script completes. install-state.json lists all endpoints. All registered values are REG_SZ. |
| **T2: Register with unsupported endpoint** | If a Bluetooth HFP endpoint is present, attempt registration. | Registration on that endpoint fails gracefully. Other endpoints unaffected. |
| **T3: Unregister all** | Run uninstall script after T1. | All ClarityXO CLSID entries removed. Audio plays normally. |
| **T4: Register on Win 10 21H2** | Run install script on Win 10 21H2. | Same pass criteria as T1. |
| **T5: Register on Win 11** | Run install script on Win 11. | Same pass criteria as T1. |
| **T6: Re-register (repair)** | After T1, delete the ClarityXO CLSID from one endpoint's FxProperties. Run repair helper. | Repair helper detects missing registration and re-registers as REG_SZ. Health check passes. |
| **T7: Uninstall leaves audio functional** | After T1, play audio. Run uninstall. Play audio again. | Audio plays before and after. No glitches. |
| **T8: REG_MULTI_SZ detection** | Manually write the CLSID as MULTI_SZ to an endpoint. Run health check. | Health check detects wrong value kind and reports registration as broken (not healthy). |

### 11.2 Stereo channel validation

| Test | Procedure | Pass criteria |
|---|---|---|
| **T9: Left-only processing** | Set left audiogram to 60 dB HL across all bands. Set right to 0. Enable left only. Play audio. | Left channel shows ~10 dB max gain (1/6 ratio). Right channel is unmodified. |
| **T10: Right-only processing** | Reverse of T9. | Right channel shows gain. Left channel is unmodified. |
| **T11: Both ears, asymmetric** | Left = 30 dBHL, Right = 15 dBHL. Both enabled. Play audio. | Both channels boosted, left more than right. Difference audible. |
| **T12: Balance control** | Set balance to +6 dB. Play centered audio. | Left channel attenuated relative to right. |

### 11.3 Latency measurement

| Test | Procedure | Pass criteria |
|---|---|---|
| **T13: Processing latency** | Instrument APO `APOProcess` with QPC before/after. Run 10,000+ buffers. | Average < 1ms. P99 < 2ms. Maximum < 5ms at 48 kHz. |
| **T14: Latency at different sample rates** | Repeat T13 at 44.1, 48, 96, and 192 kHz. | Same thresholds. Record exact values. |

### 11.4 CPU usage measurement

| Test | Procedure | Pass criteria |
|---|---|---|
| **T15: CPU at 48 kHz, idle UI** | Enable correction with realistic audiogram. Play audio 5 min. Monitor AudioDG.exe via perfmon. | CPU usage < 1% on quad-core ≥2.4 GHz. |
| **T16: CPU at 96 kHz** | Same as T15 at 96 kHz. | CPU usage < 2%. |
| **T17: CPU with profile save** | Enable correction. Save a new profile. | CPU usage < 3% combined. No audible glitch. |

### 11.5 Device switching

| Test | Procedure | Pass criteria |
|---|---|---|
| **T18: Switch default to registered device** | Start with Device A (registered). Change default to Device B (also registered). | Audio continues on Device B. Correction applies. |
| **T19: Switch to unregistered device** | Start with correction active. Switch to brand-new device. | Health check fires. Tray detects unregistered endpoint. |
| **T20: Plug/unplug USB** | Unplug USB headphones while correction active. Re-plug. | No crash, no stuck audio. Correction resumes after re-plug. |

### 11.6 Bluetooth

| Test | Procedure | Pass criteria |
|---|---|---|
| **T21: Register on Bluetooth A2DP** | Pair Bluetooth headphones (A2DP capable). Run install. | APO registered on A2DP endpoint as REG_SZ. |
| **T22: Audio on Bluetooth A2DP** | Play audio through registered Bluetooth A2DP. | Correction applied. No excessive latency or dropout. |
| **T23: Register on Bluetooth HFP** | If HFP endpoint present, attempt registration. | Document result. |
| **T24: A2DP → HFP switch** | Start on A2DP. Join a call (triggers HFP switch). | Audio continues. If HFP unsupported: passthrough. No crash. |

### 11.7 APO coexistence

| Test | Procedure | Pass criteria |
|---|---|---|
| **T25: Install with existing MFX APO** | On machine with Equalizer APO, run install. | Registration completes. Previous CLSID recorded in install-state.json. |
| **T26: Uninstall restores previous APO** | Run uninstall after T25. | Previous CLSID restored. Equalizer APO functions again. |

### 11.8 Heartbeat and crash recovery

| Test | Procedure | Pass criteria |
|---|---|---|
| **T27: Clean exit passthrough** | Enable correction. Close tray app normally. | Audio switches to passthrough within 1 buffer period (~10ms). |
| **T28: Crash passthrough** | Enable correction. Kill tray app with `taskkill /F`. | Audio switches to passthrough within 500ms. |
| **T29: Crash timing** | Repeat T28 10 times. APO logs QPC timestamp of passthrough. Test script logs kill timestamp. | Mean delta < 300ms. Max delta < 500ms. |
| **T30: Restart after crash** | After T28, relaunch tray app. | Tray reconnects. Correction resumes. No click on transition. |

### 11.9 Mono and multichannel endpoints

| Test | Procedure | Pass criteria |
|---|---|---|
| **T31: Mono endpoint** | If mono device available (or simulated): enable correction. | APO enters passthrough. Audio plays normally. Log shows mono detected. |
| **T32: Multichannel endpoint** | Configure output as 5.1 in Windows Sound settings. Enable correction. | APO enters passthrough. Audio plays normally. |

### 11.10 Sleep/wake

| Test | Procedure | Pass criteria |
|---|---|---|
| **T33: Sleep/wake recovery** | Enable correction. Sleep machine. Wake. | Correction resumes within 1 second. No stuck state. |

### 11.11 Subjective listening tests

| Test | Procedure | Pass criteria |
|---|---|---|
| **T34: Fixed-gain on speech** | Set one ear to 30 dBHL at 2 kHz and 4 kHz. Play speech recording 5 min. | Speech noticeably clearer. No artifacts or distortion. |
| **T35: Fixed-gain on music** | Same audiogram. Play music. | Target bands audibly boosted. Soft-knee limiter does not introduce audible saturation at normal listening levels. |
| **T36: A/B comparison** | Toggle correction on/off during speech playback. | Difference clearly audible. No click on transition (gain smoothing verified). |
| **T37: Maximum gain stress test** | Set one ear to 110 dB HL across all bands (saturating the +15 dB cap). Play audio at various levels. | Audio boosted but does not clip. Soft-knee limiter engages gracefully — no flat-topping. |
| **T38: Sustained playback** | Enable correction with moderate audiogram. Play audio 30 minutes. | No clicks, pops, dropouts, or gradual degradation. No CPU spikes (FtzGuard validates no denormal buildup). |
| **T39: Profile save smoothness** | Enable correction. Save a profile with significantly different band values. | Gain transition is smooth (~200ms fade). No audible transient burst or click. |

---

## 12. Success criteria / exit criteria

The spike produces a **go / no-go decision**. Each criterion has a clear pass/fail threshold.

### 12.1 Must-pass (any failure = APO approach is non-viable)

| ID | Criterion | Threshold |
|---|---|---|
| **S1** | APO registers and unregisters cleanly on Win 10 21H2 and Win 11 as REG_SZ | 0 failures across both OS versions |
| **S2** | Per-channel stereo processing works (L/R independently) | L-only and R-only tests produce correct asymmetry |
| **S3** | Processing latency added | Per-buffer processing time < 5ms P99 at 48 kHz |
| **S4** | APO never causes silence, distortion, or AudioSrv crash | 0 occurrences across all tests |
| **S5** | Passthrough on tray crash | Activates within 500ms, 10/10 trials |
| **S6** | Passthrough on clean tray exit | Activates within 50ms |
| **S7** | Unregistration leaves audio functional | 100% — audio plays normally after unregister |
| **S8** | 10-band fixed-gain peaking EQ + soft-knee limiter runs within latency budget | Per-buffer processing time < 2ms average at 48 kHz |
| **S9** | Shared memory IPC works across user / LOCAL SERVICE boundary | Tray app writes visible to APO in AudioDG on both Win 10 21H2 and Win 11 |
| **S10** | All-endpoint registration with graceful skip | Completes on supported endpoints, skips unsupported without aborting |
| **S11** | Gain smoothing prevents audible transients | Profile save produces no audible click, pop, or burst on 10/10 trials |

### 12.2 Should-pass (failure is a risk but not a blocker)

| ID | Criterion | Threshold |
|---|---|---|
| **S12** | Bluetooth A2DP registration works | Registration succeeds on at least one A2DP headphone |
| **S13** | CPU usage at 48 kHz | < 1% of one core |
| **S14** | No audible DSP artifacts during 30 min playback | No clicks, dropouts, or CPU spike–related crackle; soft-knee limiter does not produce audible flat-topping |
| **S15** | Coexistence with existing MFX APO | ClarityXO functions. Uninstall restores previous APO. |
| **S16** | Device switching does not interrupt audio for >500ms | Tested with USB and Bluetooth switch scenarios |
| **S17** | Repair helper successfully re-registers after simulated loss | 100% success rate in 5 trials, REG_SZ verified after repair |
| **S18** | Sleep/wake recovery | Correction resumes within 1 second of wake |

### 12.3 Informational (document findings, no pass/fail)

| ID | Finding |
|---|---|
| **S19** | Bluetooth HFP/HSP registration: supported or not? |
| **S20** | Processing time at 96 kHz and 192 kHz |
| **S21** | OEM audio driver behavior (if OEM hardware available) |
| **S22** | AudioSrv restart alternatives (can APO reload be triggered without full service restart?) |
| **S23** | AudioDG PPL status on target machines |

### 12.4 Decision framework

**GO:** All must-pass criteria (S1–S11) pass. Should-pass failures are documented as risks with mitigations.

**CONDITIONAL GO:** All must-pass criteria pass. One or more should-pass criteria fail. Team reviews failures and assesses whether they can be mitigated during MVP.

**NO-GO:** Any must-pass criterion fails. Team pivots to virtual audio device fallback.

---

## 13. Implementation plan

### Phase 0: Environment validation (Day 0 — first hour)

**Objective:** Confirm the development machine can host a test-signed APO DLL before writing any code.

**Tasks:**
1. Check AudioDG.exe protection level via Process Explorer. If PPL-protected, investigate workaround.
2. Enable test-signing (`bcdedit /set testsigning on`, reboot).
3. Build a minimal "hello world" COM DLL, register it as MFX APO as REG_SZ, confirm AudioDG.exe loads it (DebugView shows `DLL_PROCESS_ATTACH`).

**Deliverables:** Confirmation that test-signed APO DLLs load in AudioDG. If REG_MULTI_SZ was previously used, verify changing to REG_SZ causes the DLL to load.

### Phase 1: Bare APO skeleton (Days 1–2)

**Objective:** COM DLL that loads into AudioDG.exe and passes audio through.

**Tasks:**
1. Implement COM interfaces: `IAudioProcessingObject`, `IAudioProcessingObjectRT`, `IAudioProcessingObjectConfiguration`, `IAudioSystemEffects2`.
2. Implement passthrough in `APOProcess`.
3. Implement COM class factory and DLL exports.
4. Write PowerShell registration script — use `-Type String` (REG_SZ) for FxProperties entry.
5. Register on the default endpoint. Verify audio plays. DebugView confirms DLL loaded.
6. Create `C:\ProgramData\ClarityXO\logs\` with LOCAL SERVICE write permission.

### Phase 2: Shared memory IPC (Days 2–3)

**Objective:** Tray app writes parameters to shared memory. APO reads them.

**Tasks:**
1. Define `ClarityXOSharedMemory` struct in `shared_structs.h` with static_asserts.
2. Mirror in `SharedStructs.cs` using `StructLayout(Explicit)` with matching field offsets.
3. APO creates the mapping with DACL (BUILTIN\Users + LOCAL SERVICE write access).
4. Implement heartbeat thread in C# (100ms tick via `Interlocked.Increment`).
5. Implement double-buffer write protocol in C#, read protocol in C++.
6. Implement heartbeat stale detection via QPC in the APO.
7. Test G9: Verify mapping visible to AudioDG on Win 10 21H2 and Win 11.
8. Test G11: Kill tray app, measure passthrough activation time.

### Phase 3: DSP implementation (Days 3–5)

**Objective:** Implement 10-band fixed-gain peaking EQ with soft-knee limiter, FtzGuard, and gain smoothing.

**Tasks:**
1. Implement peaking EQ biquad (Direct Form II Transposed). Pre-compute `cos_w0` and `alpha` per band per sample rate.
2. Implement fixed gain computation: `gain_dB = loss_dB_HL × kAudiogramGainRatio × strength`, clamped to [0, MAX_GAIN_DB].
3. Implement gain smoother (coefficient 0.05 per block → ~200ms time constant).
4. Implement per-block coefficient update: `m_smoothGain += 0.05f * (target - m_smoothGain); recompute EQ coeffs`.
5. Implement `FtzGuard` RAII struct (sets FTZ + DAZ MXCSR bits on construction, restores on destruction). Place at the top of `APOProcess`.
6. Implement `SoftLimit(float x)` soft-knee limiter: unity gain below kSoftKnee = 0.707, tanh saturation above, asymptotic to ±1.0.
7. Implement filter state reset on passthrough → processing transition (biquad z1/z2 states only).
8. Write unit tests (Google Test) for:
   - Peaking EQ frequency response at center frequency with known gain input
   - Audiogram-to-gain: 60 dB HL at strength 1.0 → 10 dB (calibration anchor); 90 dB HL → 15 dB (cap); 30 dB HL → 5 dB; 0 dB HL → 0 dB
   - Gain smoothing: verify gain ramps smoothly over ~200ms, no step change
   - SoftLimit: signal at kSoftKnee → unity output; signal at 2.0 → output < 1.0; output strictly < 1.0 for any input
   - FtzGuard: MXCSR FTZ + DAZ bits set during guard scope, restored on exit
9. Measure processing time via QPC. Verify < 2ms average at 48 kHz.

### Phase 4: Tray app with minimal UI (Days 4–6)

**Objective:** Functional tray app with sliders, toggles, and real-time parameter updates via Save.

**Tasks:**
1. C# / WPF / .NET 8 project with tray icon.
2. Main window: global on/off toggle, per-ear status labels, balance slider, "Edit hearing profile" button.
3. Inline audiogram chart panels (left/right side-by-side): 10 vertical sliders per ear (0–110 dB HL, 5 dB increments, 0 at top). No per-ear enable checkboxes. Live save (no dialog).
4. On Save: write all parameters to shared memory via double-buffer protocol.
5. Settings persistence: atomic JSON save on every Save click.
6. Device watcher and health check.
7. Serilog logging with file sink (Verbose level for retry loop).

### Phase 5: All-endpoint registration and repair (Days 5–7)

**Objective:** Validate registration on all render endpoints and the repair flow.

**Tasks:**
1. Write PowerShell install script with REG_SZ enforcement and coexistence strategy.
2. Write PowerShell uninstall script with previous CLSID restoration.
3. Implement `ClarityXO-repair.exe` (requireAdministrator, REG_SZ, install-state.json).
4. Test registration on Win 10 21H2 and Win 11.
5. Test all-endpoint registration with 3+ endpoints.
6. Test repair flow (simulate missing registration, run repair, verify REG_SZ result).
7. Test device switching, Bluetooth, and APO coexistence.

### Phase 6: Full test pass and decision (Days 7–8)

**Objective:** Execute complete test plan. Produce go/no-go decision.

**Tasks:**
1. Execute all tests T1–T39 systematically. Record results.
2. Evaluate all success criteria S1–S23.
3. Conduct 30-minute sustained playback test with at least two listeners.
4. Write spike report: summary (go/conditional go/no-go), all criterion results, findings on Bluetooth, coexistence, OEM drivers, PPL, REG_SZ requirement.

### Phase summary

| Phase | Days | Key deliverable |
|---|---|---|
| 0. Environment validation | 0 (first hour) | AudioDG loads test-signed DLL via REG_SZ registration |
| 1. Bare APO skeleton | 1–2 | APO DLL loads, passthrough working |
| 2. Shared memory IPC | 2–3 | Tray ↔ APO communication verified |
| 3. DSP implementation | 3–5 | 10-band fixed-gain peaking EQ + FtzGuard + soft-knee limiter + gain smoothing, unit tests, latency measured |
| 4. Tray app with UI | 4–6 | Functional sliders + Save controlling real-time audio |
| 5. Registration and repair | 5–7 | All-endpoint REG_SZ registration, repair helper, Bluetooth tested |
| 6. Test pass and decision | 7–8 | Full test results, spike report, go/no-go |

---

## 14. Open questions and decision gates

### 14.1 Unresolved questions

| Question | How the spike resolves it |
|---|---|
| Is AudioDG.exe PPL-protected on Win 10 21H2 and/or Win 11? | Phase 0 check. If yes, document the workaround used. |
| Does AudioSrv need a full restart for APO changes to take effect? | Test during Phase 5. If a lighter-weight reload exists, document it. |
| What happens when ClarityXO displaces an OEM APO (Dolby, Nahimic, Waves)? Does restoring the CLSID on uninstall fully recover the OEM APO? | Test if OEM hardware is available. Document as risk otherwise. |
| Can the APO DLL be replaced without a full AudioSrv restart (for in-place upgrade)? | Test during Phase 5. If not, upgrade sequence must restart AudioSrv. |
| Is there a Windows API to detect newly-paired Bluetooth devices in real time? | Investigate `IMMNotificationClient::OnDeviceAdded`. |

### 14.2 Evidence for GO

All of the following:
- APO registers and unregisters without audio loss on both target OS versions (REG_SZ confirmed).
- Per-channel stereo 10-band fixed-gain peaking EQ with soft-knee limiter runs within the latency budget.
- Shared memory IPC works across the LOCAL SERVICE boundary.
- Heartbeat fail-safe activates within 500ms on crash.
- Gain smoothing prevents audible transients on profile changes.
- No scenario produces silence, distortion, or AudioSrv crash.
- All-endpoint registration works with graceful skip.
- At least one Bluetooth headphone (A2DP) is supported, OR Bluetooth non-support is deemed acceptable for MVP.

### 14.3 Evidence for NO-GO (triggers virtual audio device fallback)

Any of the following:
- APO registration causes audio loss, silence, or distortion that cannot be resolved.
- AudioDG crashes when loading the APO DLL on either target OS version.
- AudioDG PPL blocks DLL loading and no acceptable workaround exists.
- The LOCAL SERVICE boundary prevents shared memory IPC.
- Processing latency exceeds 5ms and cannot be reduced.
- Unregistration leaves endpoints in a broken state.
- The APO approach requires a system reboot for registration changes.

---

*Document version: 2.3 — 2026-04-28*
*Supersedes: ClarityXO APO Engineering Spike Technical Specification v2.2 (2026-04-24)*
*Key changes from v2.2: WDRC (Wide Dynamic Range Compression) removed — §6.4 replaced with fixed-gain computation (`gain_dB = loss_dB_HL × kAudiogramGainRatio × strength`, clamped to [0, +15 dB]); per-band bandpass biquads and RMS envelope follower removed — §6.3 replaced with FtzGuard (RAII struct setting FTZ + DAZ MXCSR bits at APOProcess entry); soft-knee limiter replaces brick-wall hard clipper in §6.6 (unity gain below kSoftKnee = 0.707, tanh saturation above, asymptotic to ±1.0); `left_enabled`/`right_enabled` fields removed from ClarityXOParams (both ears always enabled; struct binary layout unchanged at 92 bytes; removed bytes absorbed into `_pad1[3]`); C# mirror updated accordingly; §6.7 passthrough condition list updated (removed left/right enable condition); §6.10 CPU estimate revised downward (~150→~58 FLOPs/sample/channel); slider snap noted as 5 dB increments in struct comments; Phase 3/4 task lists updated; repo structure updated (envelope_test.cpp → ftz_guard_test.cpp); subjective test labels updated (T34–T37); success criteria S8 and S14 updated.*
*Previous (v2.2): audiogram entry redesigned around true clinical-audiogram semantics — input range expanded from 0–30 dBHL to 0–110 dB HL (full clinical range, 10 dB increments); audiogram-to-gain conversion in §6.4 changed from half-gain rule (`× 0.5`) to a 1/6 ratio constant (`kAudiogramGainRatio = 1.0f / 6.0f`) empirically calibrated against the previous app version (60 dB HL audiogram → ~10 dB max gain); +15 dB hard cap retained; shared-struct band comments updated to "clinical dB HL 0–110"; UI layout described as side-by-side audiogram chart panels with vertical sliders (0 at top, 110 at bottom); test cases T9 and T37 retargeted to 60 dB HL and 110 dB HL respectively; Phase 3/4 task descriptions and unit-test bullets updated.*
