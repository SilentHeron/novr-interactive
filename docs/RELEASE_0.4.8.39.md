# NOVR Interactive 0.4.8.39 — experimental

Installer, NOMM coexistence, and OpenXR runtime validation hotfix resolving `TypeLoadException` startup failures when updating across secondary Steam libraries, NOMM mod folders, or legacy VR setups.

- **Secondary Steam Library & Active-Exe Discovery (`NOVR.Installer`):** `GameLocator` now parses Steam's `libraryfolders.vdf` across Windows and Linux/SteamOS installations (including external drives and SD cards) and prefers folders containing `NuclearOption.exe` over leftover `NuclearOption_Data/Managed` directories left behind after moving a Steam library.
- **Direct OpenXR Deployment & Duplicate Mod Cleanup (`NOVR.Installer`):** Installing or updating via `NOVR.Installer` now writes the OpenXR runtime payload (`Unity.XR.OpenXR.dll`, `Unity.XR.Management.dll`, `UnityOpenXR.dll`, `openxr_loader.dll`, `UnitySubsystemsManifest.json`) directly into `NuclearOption_Data/` while the game is closed, removes conflicting legacy VR libraries in `NuclearOption_Data/Plugins/`, and cleans up duplicate `NOVR.dll` copies in `BepInEx/plugins/` and `BepInEx/disabledPlugins/` while preserving all other mods and `deltawing.novr.cfg`.
- **Upfront OpenXR Assembly Verification & Restart Guard (`XrPayloadBootstrap`):**
  - Falls back to `BepInEx.Paths` if `Process.MainModule` is unavailable under Proton/FEX.
  - Triggers a one-time restart when updating managed OpenXR DLLs that were already loaded into the `AppDomain`.
  - Verifies upfront via reflection that `Unity.XR.Management` and `Unity.XR.OpenXR` load and expose their expected runtime types—blocking cleanly before `Core.Create()` without per-frame `TypeLoadException` log spam and naming the exact assembly path, missing type, and game folder.
- **Controller Profile Isolation & Setup Diagnostics:** Isolated all OpenXR interaction profile registrations behind `NoInlining` + `TryAddOptional` so an individual profile failure cannot block HMD initialization, and surfaced exact exception type/member details in `VrTogglerManager` and `Player.log` / `LogOutput.log`.
