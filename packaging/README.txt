ClarityXO @VERSION@ -- early preview test build
================================================

Per-ear, audiogram-based hearing compensation for Windows system audio.
https://github.com/matthewlock/ClarityXO

PLEASE READ FIRST
-----------------
* EXPERIMENTAL. ClarityXO loads a plugin into the Windows audio engine
  (audiodg.exe). A problem there can silence your PC's sound until
  ClarityXO is removed. Read RECOVERY.md and create a System Restore point
  before you install.
* Tested on Windows 11 24H2 (build 26100) only.
* ClarityXO is not a medical device. It does not test, diagnose or treat
  hearing loss. Keep your volume at a safe level.

What's in this zip
------------------
  clarityxo-apo.dll            Audio engine plugin (APO)
  clarityxo.exe                Tray app where you enter your audiogram
  scripts\register_apo.ps1     Installs the plugin into Windows audio
  scripts\unregister_apo.ps1   Removes it again
  RECOVERY.md                  Manual removal steps if audio breaks
  LICENSE                      MIT license
  THIRD-PARTY-NOTICES.txt      Licenses of bundled components

Install
-------
1. Before extracting, right-click the zip > Properties > tick "Unblock" >
   OK. Then extract it to a folder you'll keep, for example C:\ClarityXO.
   You need this folder again to uninstall.
2. Connect every output device you use (headphones, USB headsets, ...).
   Only devices connected now get ClarityXO. Connect a new one later?
   Run step 3 again.
3. Open PowerShell as Administrator, go to that folder and run:

     Set-ExecutionPolicy -Scope Process Bypass
     .\scripts\register_apo.ps1

   Sound stops for a second or two while Windows Audio restarts.
4. Run clarityxo.exe (no admin needed). Click the ClarityXO icon in the
   system tray (it may be hidden under the ^ arrow) to open the window,
   then enter your audiogram.

If the Windows "Audio enhancements" setting is on for your device, turn it
off (Settings > System > Sound > your device > Audio enhancements: Off).
It can conflict with ClarityXO.

Uninstall
---------
1. Right-click the ClarityXO tray icon > Quit.
2. Open PowerShell as Administrator, go to the same folder and run:

     Set-ExecutionPolicy -Scope Process Bypass
     .\scripts\unregister_apo.ps1

If your sound is still broken, follow RECOVERY.md.

Problems and feedback
---------------------
https://github.com/matthewlock/ClarityXO/issues
Please include your Windows build (run "winver") and what happened.
