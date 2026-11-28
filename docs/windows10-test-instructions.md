# ClarityXO -- Windows 10 Test Instructions

Thanks for helping test ClarityXO! This is an audio processing add-on for Windows
that applies hearing correction to system audio. We need to verify it works on
Windows 10.

---

## What's in this package

| File | Purpose |
|------|---------|
| `clarityxo-apo.dll` | The audio processing plugin (loaded by Windows audio engine) |
| `clarityxo.exe` | Tray app for adjusting settings (self-contained, no install needed) |
| `scripts\register_apo.ps1` | Installs the plugin into Windows audio |
| `scripts\unregister_apo.ps1` | Removes the plugin cleanly |
| `RECOVERY.md` | Emergency removal steps if something goes wrong |
| `README.txt` | Short install and uninstall steps |
| `LICENSE`, `THIRD-PARTY-NOTICES.txt` | Licenses |

Download the package from the
[Releases page](https://github.com/matthewlock/ClarityXO/releases).

---

## Before you start

1. **Create a System Restore Point**
   - Settings > System > About > System Protection > Create
   - Name it "Before ClarityXO test"

2. **Download Sysinternals DebugView** (free, no install)
   - https://learn.microsoft.com/en-us/sysinternals/downloads/debugview
   - Extract the zip somewhere convenient

3. **Record your system info** -- please send these back:
   - Press Win+R, type `winver`, screenshot the dialog
   - Right-click `C:\Windows\System32\audiodg.exe` > Properties > Details tab, screenshot the version

---

## Test 1: Register the APO

1. Open **PowerShell as Administrator** (right-click Start > Windows PowerShell (Admin))
2. Start a transcript to capture output:
   ```powershell
   Start-Transcript -Path "$HOME\Desktop\clarityxo-register.txt"
   ```
3. Navigate to where you extracted this package:
   ```powershell
   cd "C:\path\to\ClarityXO-Win10-Test"
   ```
4. Run registration:
   ```powershell
   .\scripts\register_apo.ps1 -DllPath ".\clarityxo-apo.dll"
   ```
5. Stop the transcript:
   ```powershell
   Stop-Transcript
   ```

**Expected:** Script completes without red errors. Audio service restarts (brief silence is normal).

**Send back:** The file `clarityxo-register.txt` from your Desktop.

---

## Test 2: Does the APO load? (most important test)

1. Run **DebugView as Administrator**
2. In DebugView: Capture menu > check **Capture Global Win32** and **Capture Kernel**
3. Clear the display (Edit > Clear Display)
4. Play audio (Spotify, YouTube, anything)
5. Within 10 seconds, look in DebugView for lines starting with `[ClarityXOAPO]`

**Expected:** You should see lines like:
```
[ClarityXOAPO] DllMain DLL_PROCESS_ATTACH
[ClarityXOAPO] DllGetClassObject: CLSID matched, creating factory
[ClarityXOAPO] Initialize called
```

**Send back:** Screenshot of DebugView output (even if no ClarityXO lines appear -- that's also useful info).

---

## Test 3: Audio playback

1. Play music or a video for 30 seconds
2. Does audio come through the speakers/headphones?
3. Does it sound normal? Any crackling, distortion, or silence?

**Send back:** Quick note on audio quality -- "sounds fine" or description of any issues.

---

## Test 4: Tray app

1. Double-click `clarityxo.exe` (no admin needed)
2. The ClarityXO window should open with audiogram sliders
3. Check:
   - Does the window open without errors?
   - Do the sliders move?
   - Does the spectrum analyzer at the bottom show activity during audio playback?
   - Does a system tray icon appear?

**Send back:** Screenshot of the tray app running.

---

## Test 5: Soak test (if everything above works)

1. Leave audio playing for 10+ minutes (Spotify playlist, YouTube video, etc.)
2. Check Event Viewer for crashes:
   - Press Win+R, type `eventvwr.msc`
   - Navigate to Windows Logs > Application
   - Look for any Error entries mentioning `audiodg.exe`

**Send back:** "No issues after X minutes" or screenshot of any audiodg errors.

---

## Test 6: Clean uninstall

1. Close `clarityxo.exe` if running
2. Open **PowerShell as Administrator**
3. Run:
   ```powershell
   Start-Transcript -Path "$HOME\Desktop\clarityxo-unregister.txt"
   cd "C:\path\to\ClarityXO-Win10-Test"
   .\scripts\unregister_apo.ps1
   Stop-Transcript
   ```
4. Play audio -- does it still work normally?

**Send back:** The `clarityxo-unregister.txt` file and confirmation audio works after.

---

## If something goes wrong

### Audio stopped working
Don't panic. See `RECOVERY.md` for step-by-step emergency removal. The quickest fix:

1. Admin PowerShell:
   ```powershell
   .\scripts\unregister_apo.ps1
   ```
2. If that doesn't work, reboot.
3. If reboot doesn't work, restore from the System Restore Point you created.

### DebugView shows nothing
- Make sure you ran it as Administrator
- Make sure "Capture Global Win32" is checked in the Capture menu
- Try stopping and restarting audio playback

---

## Summary of what to send back

1. `winver` screenshot (OS build number)
2. `audiodg.exe` version screenshot
3. `clarityxo-register.txt` (registration transcript)
4. DebugView screenshot after playing audio
5. Audio quality notes
6. Tray app screenshot
7. Soak test results (any Event Viewer errors?)
8. `clarityxo-unregister.txt` (unregistration transcript)
9. Confirmation audio works after uninstall
