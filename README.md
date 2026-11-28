# ClarityXO

Audiogram-based, per-ear hearing compensation for Windows system audio.

ClarityXO applies a 10-band equalizer derived from your audiogram to everything
your PC plays: browsers, Spotify, video players, calls. Left and right ears are
corrected independently, so it suits single-sided or asymmetric hearing loss.

<p align="center">
  <img src="docs/images/clarityxo-window.png" width="560"
       alt="ClarityXO window: correction toggle, left-ear (blue X) and right-ear (red O) audiogram sliders for 250 Hz–8 kHz, plus Strength and Balance controls">
  <br>
  <sub>The tray app with an example audiogram: a sloping high-frequency loss in the left ear and near-normal hearing in the right.</sub>
</p>

> [!WARNING]
> **Experimental.** ClarityXO loads a DLL into the Windows audio engine
> (`audiodg.exe`). A bug there can silence or crash system audio. Read
> [RECOVERY.md](RECOVERY.md) **before** you install, and create a System Restore
> point first.

> [!IMPORTANT]
> **Not a medical device.** ClarityXO does not test, diagnose or treat hearing
> loss. It only applies the values you enter. Keep the volume at a safe level.

## How it works

```
 apps ──► Windows audio engine (audiodg.exe)
              │
              ▼
        ClarityXO APO  ◄── shared memory ◄── ClarityXO tray app
     (10-band EQ per ear,                  (audiogram sliders,
      soft-knee limiter)                    spectrum analyzer)
              │
              ▼
        speakers / headphones
```

| Component | Path | What it is |
|---|---|---|
| APO DLL | [`src/apo/`](src/apo) | Native C++ Audio Processing Object loaded by `audiodg.exe` as a stream effect (SFX). Runs pre-gain headroom, 10 peaking EQ bands per channel (250 Hz–8 kHz) and a soft-knee limiter. |
| Tray app | [`src/ClarityXO.Tray/`](src/ClarityXO.Tray) | .NET 8 WPF app. You enter your left and right audiogram and it writes parameters to the APO over shared memory (`Global\ClarityXOSharedMem`). Includes a live spectrum analyzer built on WASAPI loopback. |
| Repair helper | [`src/ClarityXO.Repair/`](src/ClarityXO.Repair) | Stub for a future elevated repair tool. |
| Scripts | [`scripts/`](scripts) | Register and unregister the APO, redeploy after a rebuild, plus diagnostics. |
| Tests | [`tests/ClarityXO.Tray.Tests/`](tests/ClarityXO.Tray.Tests) | xUnit tests for the tray app and the shared-memory interop layout. |
| Website | [`site/`](site) | One-page static project site. GitHub Pages deploys it from `main` through [`.github/workflows/pages.yml`](.github/workflows/pages.yml). |

**Gain model:** each band gets `loss_dB_HL × 1/10 × strength`, capped at
+15 dB. Input is attenuated by the largest band gain first, so boosted bands
don't clip, and the limiter is only a safety net. If the tray app stops sending
heartbeats, the APO passes audio through unchanged.

Design background lives in [docs/apo-spike-spec.md](docs/apo-spike-spec.md).

## Compatibility

> [!CAUTION]
> The APO contains workarounds for crash sites in one specific build of
> `audiodg.exe` (**26100.8246**, Windows 11 24H2). It does this with a vectored
> exception handler keyed to fixed addresses in that binary. On other builds the
> handler skips the patch and logs a version mismatch, but the underlying
> AudioDG bug may still crash the audio chain. Windows 10 is untested; see
> [docs/windows10-test-instructions.md](docs/windows10-test-instructions.md).

Known issue: the Windows **Audio Enhancements** APO on the same endpoint can
crash the chain alongside ClarityXO. Turn off enhancements for that device
(Sound settings → device → *Audio enhancements: Off*).

## Test builds

Prebuilt test builds are attached to
[GitHub Releases](https://github.com/matthewlock/ClarityXO/releases). Each zip
holds the APO DLL, the tray app, the register and unregister scripts, and a
`README.txt` with install steps. You don't need Visual Studio or the .NET SDK.
They're the same early preview as a source build, so the warnings above still
apply.

To publish one, push a tag such as `v0.1.0`. The
[release workflow](.github/workflows/release.yml) builds the zip and attaches it
to a new prerelease.

## Building

Requirements:

- Windows 11 x64
- Visual Studio 2022 or VS 2022 Build Tools, with the **Desktop development with C++** workload
- Windows SDK **10.0.26100.0**, preferred by [`src/apo/CMakeLists.txt`](src/apo/CMakeLists.txt). If it's missing, CMake falls back to the toolset's default SDK.
- CMake 3.20+ (included with VS)
- .NET SDK 10.x (pinned in [`global.json`](global.json); the app itself targets .NET 8)

Build the APO DLL:

```powershell
cmake -B build -G "Visual Studio 17 2022" -A x64
cmake --build build --config Release
```

This produces `build\Release\clarityxo-apo.dll`.

Build and test the .NET projects:

```powershell
dotnet build ClarityXO.sln -c Release
dotnet test ClarityXO.sln
```

## Installing (developer setup)

There is no installer yet. Registration needs an **administrator** PowerShell.

```powershell
.\scripts\register_apo.ps1
```

The script:

1. Copies the DLL to `C:\ProgramData\ClarityXO\` so `audiodg.exe`, which runs as LOCAL SERVICE, can read it.
2. Registers the COM class `{20C37218-53A3-4001-A7B4-2D6CDBCAAA5A}`.
3. Takes temporary ownership of each active render endpoint's `FxProperties` key and adds the APO to it.
4. Saves any APO it replaces to `%APPDATA%\ClarityXO\install-state.json` so uninstall can restore it.
5. Restarts the Windows Audio service. Expect a second or two of silence.

It only registers endpoints that are **connected right now**. Plug in other
devices and re-run it, or target one device with
`.\scripts\register_apo.ps1 -DeviceId <endpoint-guid>`.

After that, run the tray app (no admin needed):

```powershell
dotnet run --project src\ClarityXO.Tray -c Release
```

After changing the C++ code, `.\scripts\redeploy.ps1` (admin) rebuilds and re-registers in one step.

### Logs

- APO: `C:\Users\Public\clarityxo_apo.log`, plus `OutputDebugString` lines prefixed `[ClarityXOAPO]`. View those with Sysinternals DebugView, with *Capture Global Win32* enabled.
- Tray app: `%APPDATA%\ClarityXO\logs\`

## Uninstalling

```powershell
.\scripts\unregister_apo.ps1
```

Run it as administrator. If audio is broken and the script doesn't help, follow
[RECOVERY.md](RECOVERY.md).

## Third-party components

| Package | License |
|---|---|
| [NAudio](https://github.com/naudio/NAudio) | MIT |
| [Hardcodet.NotifyIcon.Wpf](https://github.com/hardcodet/wpf-notifyicon) | CPOL 1.02 |
| [Serilog](https://github.com/serilog/serilog), [Serilog.Sinks.File](https://github.com/serilog/serilog-sinks-file) | Apache-2.0 |
| [xUnit.net](https://github.com/xunit/xunit) (tests only) | Apache-2.0 |

The packages come from NuGet at build time and aren't vendored in this repo.
Release builds bundle them, along with the .NET runtime, inside `clarityxo.exe`;
their license texts are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

## License

[MIT](LICENSE)
